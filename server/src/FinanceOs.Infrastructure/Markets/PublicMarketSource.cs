using System.Globalization;
using System.Text.Json;
using FinanceOs.Application.Markets;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Infrastructure.Markets;

internal static class MarketHttp
{
    public const string ClientName = "market";
}

/// <summary>
/// Free public sources, no keys: the Nigerian Exchange's own data service, CNBC's quote service for US names and
/// ExchangeRate-API's open endpoint for the dollar. None of them promises to stay the same, so every reply is
/// parsed defensively and an unexpected shape is a failed refresh, never a wrong price.
/// </summary>
internal sealed class PublicMarketSource(IHttpClientFactory http, TimeProvider clock) : IMarketSource
{
    private const string Ngx = "https://doclib.ngxgroup.com/REST/api/";
    private const string Cnbc = "https://quote.cnbc.com/quote-html-webservice/restQuote/symbolType/symbol";
    private const int IndexPoints = 260; // about a year of sessions

    /// <summary>NGX caps a day's move at 10%, so a bigger gap between its two feeds means one of them is wrong.</summary>
    private const decimal MaxGap = 0.25m;

    public async Task<QuoteBatch> GetNgxAsync(CancellationToken ct)
    {
        // "equities" holds the last official session with its date; "ticker" is fresher but undated.
        var official = GetAsync(Ngx + "statistics/equities/?market=&sector=&orderby=&pageSize=300&pageNo=0", ct);
        var ticker = GetAsync(Ngx + "statistics/ticker?$filter=TickerType%20%20eq%20%27EQUITIES%27", ct);
        await Task.WhenAll(official, ticker);
        return ParseNgx(await official, await ticker, clock.GetUtcNow());
    }

    public async Task<QuoteBatch> GetUsAsync(IReadOnlyCollection<string> symbols, CancellationToken ct)
    {
        var all = symbols.Where(Rules.IsTicker).Append(MarketBoard.UsIndexSymbol);
        var quotes = new List<Quote>();
        var closes = new List<Close>();
        foreach (var chunk in all.Chunk(40))
        {
            var url = $"{Cnbc}?symbols={Uri.EscapeDataString(string.Join('|', chunk))}&requestMethod=itv&noform=1&partnerId=2&fund=1&exthrs=1&output=json";
            var batch = ParseUs(await GetAsync(url, ct));
            quotes.AddRange(batch.Quotes);
            closes.AddRange(batch.Closes);
        }

        return new QuoteBatch(quotes, closes);
    }

    public async Task<IndexSeries> GetIndexAsync(CancellationToken ct) => ParseIndex(await GetAsync(Ngx + "chartdata/ASI", ct));

    public async Task<FxRate> GetFxAsync(CancellationToken ct) => ParseFx(await GetAsync("https://open.er-api.com/v6/latest/USD", ct));

    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        using var client = http.CreateClient(MarketHttp.ClientName);
        return await client.GetStringAsync(new Uri(url), ct);
    }

    // ---------------------------------------------------------------- parsing

    internal static QuoteBatch ParseNgx(string officialJson, string tickerJson, DateTimeOffset now)
    {
        using var official = JsonDocument.Parse(officialJson);
        using var ticker = JsonDocument.Parse(tickerJson);

        var latest = new Dictionary<string, (decimal Price, decimal Change)>(StringComparer.Ordinal);
        foreach (var row in ticker.RootElement.EnumerateArray())
        {
            // Despite its name, PercChange in this feed is the move in naira.
            if (Text(row, "SYMBOL") is { } s && Number(row, "Value") is > 0 and { } v) latest[s] = (v, Number(row, "PercChange") ?? 0);
        }

        var listed = new List<(string Symbol, decimal Close, decimal Previous, DateOnly Day)>();
        foreach (var row in official.RootElement.EnumerateArray())
        {
            if (Text(row, "Symbol") is not { } symbol || !Rules.IsTicker(symbol)) continue;
            if (Number(row, "ClosePrice") is not (> 0 and { } close)) continue;
            if (!DateTime.TryParse(Text(row, "TradeDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var traded)) continue;
            listed.Add((symbol, close, Number(row, "PrevClosingPrice") is > 0 and { } p ? p : close, DateOnly.FromDateTime(traded)));
        }

        // The ticker is a later session when prices on it have moved on from the official list. Then every name takes
        // its move from the ticker, so one screen never mixes two days. One odd row isn't enough to call it.
        bool Usable(string symbol, decimal close, out (decimal Price, decimal Change) live) =>
            latest.TryGetValue(symbol, out live) && Math.Abs(live.Price / close - 1) <= MaxGap;
        var moved = listed.Count(x => Usable(x.Symbol, x.Close, out var live) && live.Price != x.Close);
        var tickerIsNewer = moved > 0 && moved * 50 >= listed.Count;
        var session = LastNgxSession(now);

        var quotes = new List<Quote>();
        foreach (var (symbol, close, prior, day) in listed)
        {
            var (price, previous, asOf) = (close, prior, Closing(day));
            if (tickerIsNewer && Usable(symbol, close, out var live))
            {
                price = live.Price;
                previous = live.Price - live.Change is > 0 and { } before ? before : close;
                if (session > asOf) asOf = session;
            }

            quotes.Add(new Quote(symbol, symbol, Market.NGX, price, previous, price - previous, Percent(price, previous), asOf));
        }

        var closes = listed.Select(x => new Close(x.Symbol, Market.NGX, x.Day, x.Close)).ToList();
        if (quotes.Count == 0) throw new InvalidDataException("The NGX price list came back empty.");
        return new QuoteBatch(quotes, closes);
    }

    /// <summary>14:30 in Lagos, when the exchange closes.</summary>
    private static DateTimeOffset Closing(DateOnly day) => new(day.ToDateTime(new TimeOnly(13, 30)), TimeSpan.Zero);

    /// <summary>
    /// The ticker carries no date, so its prices belong to the latest session that can have started: today from 10:00
    /// in Lagos on a weekday, otherwise the weekday before. Public holidays are caught by the worker, which leaves the
    /// date alone while the prices don't change.
    /// </summary>
    internal static DateTimeOffset LastNgxSession(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        var day = DateOnly.FromDateTime(utc.UtcDateTime);
        if (utc.TimeOfDay < TimeSpan.FromHours(9)) day = day.AddDays(-1);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) day = day.AddDays(-1);
        var close = Closing(day);
        return utc < close ? utc : close;
    }

    internal static QuoteBatch ParseUs(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var quotes = new List<Quote>();
        var closes = new List<Close>();
        var rows = doc.RootElement.GetProperty("FormattedQuoteResult").GetProperty("FormattedQuote");
        foreach (var row in rows.EnumerateArray())
        {
            // code 1 is "unknown symbol". Anything not priced in dollars isn't the US listing we asked for.
            if (Number(row, "code") != 0 || Text(row, "currencyCode") != "USD") continue;
            if (Text(row, "symbol") is not { } symbol || Number(row, "last") is not (> 0 and { } price)) continue;
            if (UsTime(row) is not { } at) continue;
            // Overnight the "previous close" rolls on to the price itself while "change" still holds the session's move.
            var previous = Number(row, "previous_day_closing") is > 0 and { } p ? p : price;
            if (previous == price && Number(row, "change") is { } move && move < price) previous = price - move;
            quotes.Add(new Quote(symbol, Text(row, "name") ?? symbol, Market.US, price, previous, price - previous, Percent(price, previous), at.ToUniversalTime()));
            if (Rules.IsTicker(symbol)) closes.Add(new Close(symbol, Market.US, DateOnly.FromDateTime(at.DateTime), price));
        }

        return new QuoteBatch(quotes, closes);
    }

    /// <summary>
    /// When the price was struck, on New York's clock: "2026-12-23T16:00:00.000-0500" during and after a session, and
    /// only "2026-12-23" once the next day has begun, which means that day's close at 16:00.
    /// </summary>
    private static DateTimeOffset? UsTime(JsonElement row)
    {
        var text = Text(row, "last_time");
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return new DateTimeOffset(day.ToDateTime(new TimeOnly(16, 0)), TimeSpan.FromHours(Text(row, "timeZone") == "EDT" ? -4 : -5));
        return DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
    }

    internal static IndexSeries ParseIndex(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var points = new List<IndexPoint>();
        foreach (var pair in doc.RootElement.GetProperty("IndiciesData").EnumerateArray().TakeLast(IndexPoints))
        {
            var at = DateTimeOffset.FromUnixTimeMilliseconds((long)pair[0].GetDecimal());
            points.Add(new IndexPoint(DateOnly.FromDateTime(at.UtcDateTime), pair[1].GetDecimal()));
        }

        if (points.Count < 2) throw new InvalidDataException("The NGX index history came back empty.");
        return new IndexSeries("NGX All-Share", points[^1].Value, Percent(points[^1].Value, points[^2].Value), points[^1].On, points);
    }

    internal static FxRate ParseFx(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Text(root, "result") != "success") throw new InvalidDataException("The exchange-rate service reported an error.");
        return new FxRate(root.GetProperty("rates").GetProperty("NGN").GetDecimal(),
            DateTimeOffset.FromUnixTimeSeconds(root.GetProperty("time_last_update_unix").GetInt64()));
    }

    private static decimal Percent(decimal now, decimal before) => before == 0 ? 0 : decimal.Round((now - before) / before * 100, 2);

    private static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : null;

    /// <summary>A number, or a formatted one such as "7,378.44".</summary>
    private static decimal? Number(JsonElement row, string name) =>
        !row.TryGetProperty(name, out var v) ? null
        : v.ValueKind == JsonValueKind.Number ? v.GetDecimal()
        : v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d
        : null;
}
