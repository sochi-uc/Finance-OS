using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinanceOs.Application.Markets;
using FinanceOs.Domain.Portfolios;
using FinanceOs.Infrastructure.Markets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceOs.Tests;

/// <summary>Parsers run against trimmed copies of real replies; nothing here touches the network.</summary>
public sealed class MarketParsingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 14, 0, 0, TimeSpan.Zero);

    private const string Official = """
        [{"$id":"1","Symbol":"UCAP","PrevClosingPrice":16.2,"ClosePrice":16.4,"TradeDate":"2026-12-22T00:00:00"},
         {"$id":"2","Symbol":"ARADEL","PrevClosingPrice":1019.5,"ClosePrice":1019.5,"TradeDate":"2026-12-22T00:00:00"},
         {"$id":"3","Symbol":"ODD","PrevClosingPrice":10,"ClosePrice":10,"TradeDate":"2026-12-22T00:00:00"},
         {"$id":"4","Symbol":"BAD NAME!","PrevClosingPrice":1,"ClosePrice":1,"TradeDate":"2026-12-22T00:00:00"},
         {"$id":"5","Symbol":"NOPRICE","PrevClosingPrice":1,"ClosePrice":null,"TradeDate":"2026-12-22T00:00:00"}]
        """;

    private const string Ticker = """
        [{"$id":"1","SYMBOL":"UCAP","Value":16.6,"PercChange":0.2},{"$id":"2","SYMBOL":"ARADEL","Value":1019.5,"PercChange":0},
         {"$id":"3","SYMBOL":"ODD","Value":100,"PercChange":0}]
        """;

    [Fact]
    public void Ngx_uses_the_fresher_ticker_and_records_only_official_closes()
    {
        var batch = PublicMarketSource.ParseNgx(Official, Ticker, Now);
        var ucap = batch.Quotes.Single(q => q.Symbol == "UCAP");
        Assert.Equal(16.6m, ucap.Price);
        Assert.Equal(16.4m, ucap.PreviousClose);
        Assert.Equal(1.22m, ucap.ChangePct);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 13, 30, 0, TimeSpan.Zero), ucap.AsOf);
        Assert.Equal(ucap.AsOf, batch.Quotes.Single(q => q.Symbol == "ARADEL").AsOf); // unchanged, but the same session
        Assert.Equal(16.4m, batch.Closes.Single(c => c.Symbol == "UCAP").Price);
        Assert.Equal(new DateOnly(2026, 12, 22), batch.Closes[0].Day);
    }

    [Fact]
    public void Ngx_keeps_the_official_price_when_the_feeds_disagree_wildly()
    {
        var batch = PublicMarketSource.ParseNgx(Official, Ticker, Now);
        Assert.Equal(10m, batch.Quotes.Single(q => q.Symbol == "ODD").Price);
        Assert.DoesNotContain(batch.Quotes, q => q.Symbol is "BAD NAME!" or "NOPRICE");
    }

    [Theory]
    [InlineData("2026-12-24T00:32:00Z", "2026-12-23T13:30:00Z")] // after midnight it's still yesterday's session
    [InlineData("2026-12-24T10:15:00Z", "2026-12-24T10:15:00Z")] // trading
    [InlineData("2026-12-24T20:00:00Z", "2026-12-24T13:30:00Z")] // closed
    [InlineData("2026-12-27T12:00:00Z", "2026-12-25T13:30:00Z")] // Sunday
    [InlineData("2026-12-28T08:59:00Z", "2026-12-25T13:30:00Z")] // Monday before the open
    public void Undated_ngx_prices_belong_to_the_last_session(string now, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected, null), PublicMarketSource.LastNgxSession(DateTimeOffset.Parse(now, null)));

    [Fact]
    public void Unchanged_prices_keep_their_date_so_a_holiday_is_not_called_today()
    {
        var board = new MarketBoard();
        var wed = PublicMarketSource.ParseNgx(Official, Ticker, Now).Quotes;
        board.Set(Feed.Ngx, wed, Now);
        var thu = PublicMarketSource.ParseNgx(Official, Ticker, Now.AddDays(1)).Quotes;
        Assert.Equal(wed, MarketWorker.KeepDates(thu, board));
        var traded = PublicMarketSource.ParseNgx(Official, Ticker.Replace("16.6", "16.7", StringComparison.Ordinal), Now.AddDays(1)).Quotes;
        Assert.Equal(Now.AddDays(1).Day, MarketWorker.KeepDates(traded, board).Single(q => q.Symbol == "UCAP").AsOf.Day);
    }

    [Fact]
    public void An_empty_ngx_list_is_a_failed_refresh() =>
        Assert.Throws<InvalidDataException>(() => PublicMarketSource.ParseNgx("[]", "[]", Now));

    [Fact]
    public void Us_reads_prices_and_skips_unknown_or_non_dollar_symbols()
    {
        var batch = PublicMarketSource.ParseUs("""
            {"FormattedQuoteResult":{"FormattedQuote":[
              {"code":0,"symbol":"AAPL","name":"Apple Inc.","currencyCode":"USD","last":"342.43","previous_day_closing":"341.54","last_time":"2026-12-23T16:00:00.000-0500"},
              {"code":0,"symbol":".SPX","name":"S&P 500 Index","currencyCode":"USD","last":"7,378.44","previous_day_closing":"7,318.07","last_time":"2026-12-23T16:31:24.000-0500"},
              {"code":0,"symbol":"VOD","name":"Vodafone","currencyCode":"GBP","last":"90.1","last_time":"2026-12-23T16:00:00.000-0500"},
              {"code":1,"symbol":"NOPE"}]}}
            """);
        Assert.Equal(["AAPL", ".SPX"], batch.Quotes.Select(q => q.Symbol));
        Assert.Equal(0.26m, batch.Quotes[0].ChangePct);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 21, 0, 0, TimeSpan.Zero), batch.Quotes[0].AsOf);
        Assert.Equal(7378.44m, batch.Quotes[1].Price);
        Assert.Equal(new DateOnly(2026, 12, 23), Assert.Single(batch.Closes).Day);
    }

    [Fact]
    public void Us_prices_after_midnight_carry_only_a_date_and_keep_the_sessions_move()
    {
        var batch = PublicMarketSource.ParseUs("""
            {"FormattedQuoteResult":{"FormattedQuote":[
              {"code":0,"symbol":"VOO","currencyCode":"USD","last":"675.39","change":"+5.45","previous_day_closing":"675.39","last_time":"2026-12-23","timeZone":"EST"},
              {"code":0,"symbol":"KO","currencyCode":"USD","last":"93.59","change":"-0.41","previous_day_closing":"93.59","last_time":"2026-07-23","timeZone":"EDT"},
              {"code":0,"symbol":"FLAT","currencyCode":"USD","last":"10.00","change":"UNCH","previous_day_closing":"10.00","last_time":"2026-12-23","timeZone":"EST"},
              {"code":0,"symbol":"ODD","currencyCode":"USD","last":"5.00","last_time":"yesterday"}]}}
            """);
        Assert.Equal(["VOO", "KO", "FLAT"], batch.Quotes.Select(q => q.Symbol));
        Assert.Equal([0.81m, -0.44m, 0m], batch.Quotes.Select(q => q.ChangePct));
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 21, 0, 0, TimeSpan.Zero), batch.Quotes[0].AsOf);
        Assert.Equal(new DateTimeOffset(2026, 7, 23, 20, 0, 0, TimeSpan.Zero), batch.Quotes[1].AsOf);
        Assert.Equal(new DateOnly(2026, 12, 23), batch.Closes[0].Day);
    }

    [Fact]
    public void Index_and_exchange_rate_parse()
    {
        var index = PublicMarketSource.ParseIndex("""{"IndiciesData":[[1797811200000.0,226299.47],[1797897600000.0,226605.70]]}""");
        Assert.Equal(new DateOnly(2026, 12, 22), index.AsOf);
        Assert.Equal(0.14m, index.ChangePct);
        Assert.Equal(1398.91711m, PublicMarketSource.ParseFx("""{"result":"success","time_last_update_unix":1798070551,"rates":{"NGN":1398.91711}}""").NgnPerUsd);
        Assert.Throws<InvalidDataException>(() => PublicMarketSource.ParseFx("""{"result":"error"}"""));
    }

    [Fact]
    public void News_becomes_plain_text_with_safe_links_only()
    {
        var items = RssNewsSource.Parse("""
            <rss><channel>
              <item><title>Stocks &amp;amp; bonds &lt;b&gt;rise&lt;/b&gt;</title><link>https://example.com/a</link><pubDate>Wed, 23 Dec 2026 12:00:00 +0000</pubDate>
                <description><![CDATA[<p>Up <script>x</script> today.</p><p>The post Stocks appeared first on Site.</p>]]></description></item>
              <item><title>Aradel climbs - Business News</title><link>https://news.google.com/x</link><pubDate>Wed, 23 Dec 2026 11:00:00 GMT</pubDate><source url="https://b.example">Business News</source></item>
              <item><title>Script link</title><link>javascript:alert(1)</link><pubDate>Wed, 23 Dec 2026 11:00:00 GMT</pubDate></item>
              <item><title>Plain http</title><link>http://example.com/b</link><pubDate>Wed, 23 Dec 2026 11:00:00 GMT</pubDate></item>
              <item><title>Too old</title><link>https://example.com/c</link><pubDate>Sun, 01 Nov 2026 11:00:00 GMT</pubDate></item>
              <item><title>From the future</title><link>https://example.com/d</link><pubDate>Thu, 24 Dec 2026 11:00:00 GMT</pubDate></item>
            </channel></rss>
            """, "Site", "ng", Now);
        Assert.Equal(["Stocks & bonds rise", "Aradel climbs", "From the future"], items.Select(i => i.Title));
        Assert.Equal("Up x today.", items[0].Summary);
        Assert.Equal("Business News", items[1].Source);
        Assert.Equal(Now, items[2].PublishedAt);
    }

    [Fact]
    public void News_refuses_document_type_declarations() =>
        Assert.Throws<System.Xml.XmlException>(() => RssNewsSource.Parse("""<!DOCTYPE rss [<!ENTITY a "b">]><rss/>""", "Site", "ng", Now));

    [Theory]
    [InlineData("Aradel offered at half its peak", "ARADEL", "Aradel Holdings Plc", true)]
    [InlineData("TRANSCORP gains on power demand", "TRANSCORP", "Transnational Corp Plc", true)]
    [InlineData("Julius Berger wins new contract", "JBERGER", "Julius Berger Nigeria Plc", true)]
    [InlineData("A useful tip for new investors", "TIP", "The Initiates Plc", false)]
    [InlineData("Prescott speaks on trade", "PRESCO", "Presco Plc", false)]
    public void Headlines_match_whole_company_names(string title, string ticker, string name, bool expected) =>
        Assert.Equal(expected, NameMatcher.Matches(title, new TrackedName(ticker, name)));

    [Fact]
    public void Refresh_is_frequent_only_while_a_market_trades()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), MarketWorker.Interval(Feed.Ngx, new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero)));
        Assert.Equal(TimeSpan.FromHours(2), MarketWorker.Interval(Feed.Ngx, new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero))); // Saturday
        Assert.Equal(TimeSpan.FromMinutes(5), MarketWorker.Interval(Feed.Us, new(2026, 12, 23, 15, 0, 0, TimeSpan.Zero)));
    }
}

/// <summary>The whole loop with fake sources: fetch, write to portfolios, survive a failure.</summary>
public sealed class MarketApiTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private sealed class FakeSource : IMarketSource
    {
        public bool Broken { get; set; }
        public decimal Ucap { get; set; } = 20m;
        public int UsCalls { get; private set; }

        public Task<QuoteBatch> GetNgxAsync(CancellationToken ct) => Broken
            ? throw new HttpRequestException("down")
            : Task.FromResult(new QuoteBatch(
                [new Quote("UCAP", "UCAP", Market.NGX, Ucap, 16m, Ucap - 16m, 25m, DateTimeOffset.UnixEpoch), new Quote("SEPLAT", "SEPLAT", Market.NGX, 15_918.6m, 15_918.6m, 0, 0, DateTimeOffset.UnixEpoch)],
                [new Close("UCAP", Market.NGX, new(2026, 12, 21), 15m), new Close("UCAP", Market.NGX, new(2026, 12, 22), 16m)]));

        public Task<QuoteBatch> GetUsAsync(IReadOnlyCollection<string> symbols, CancellationToken ct)
        {
            UsCalls++;
            return Task.FromResult(new QuoteBatch(
                symbols.Where(s => s == "VOO").Select(s => new Quote(s, s, Market.US, 600m, 590m, 10m, 1.69m, DateTimeOffset.UnixEpoch)).ToList(), []));
        }

        public Task<IndexSeries> GetIndexAsync(CancellationToken ct) =>
            Task.FromResult(new IndexSeries("NGX All-Share", 2, 1, new(2026, 12, 22), [new(new(2026, 12, 21), 1), new(new(2026, 12, 22), 2)]));
        public Task<FxRate> GetFxAsync(CancellationToken ct) => Task.FromResult(new FxRate(1398.917m, DateTimeOffset.UnixEpoch));
    }

    private sealed class FakeNews : INewsSource
    {
        public Task<IReadOnlyList<NewsItem>> GetAsync(IReadOnlyCollection<TrackedName> tracked, CancellationToken ct) => Task.FromResult<IReadOnlyList<NewsItem>>(
            [new NewsItem("1", "United Capital declares dividend", "https://example.com/1", "Site", DateTimeOffset.UnixEpoch, "", "ng"),
             new NewsItem("2", "Oil slips", "https://example.com/2", "Site", DateTimeOffset.UnixEpoch, "", "world")]);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage res)
    {
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private (WebApplicationFactory<Program> App, FakeSource Source) WithFakes()
    {
        var fake = new FakeSource();
        var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton<IMarketSource>(fake);
            s.AddSingleton<INewsSource, FakeNews>();
        }));
        return (app, fake);
    }

    [Fact]
    public async Task Hidden_sources_stay_listed_and_topics_are_marked()
    {
        var (app, _) = WithFakes();
        var client = await SignInAsync(app);
        await RunAsync(app);
        await Json(await client.PutAsJsonAsync("/api/settings", new { newsTopics = new[] { "Dividend" } }));
        var news = await Json(await client.GetAsync("/api/news"));
        Assert.Equal("Dividend", news.GetProperty("items")[0].GetProperty("topics")[0].GetString());
        await Json(await client.PutAsJsonAsync("/api/settings", new { newsMuted = new[] { "Site" } }));
        news = await Json(await client.GetAsync("/api/news"));
        Assert.Equal(0, news.GetProperty("items").GetArrayLength());
        Assert.Equal("Site", news.GetProperty("sources")[0].GetString()); // so it can be shown again
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Finance-Client", "web");
        (await client.PostAsJsonAsync("/api/auth/register", new { email = $"m-{Guid.NewGuid():N}@example.test", password = "correct horse battery staple", displayName = "Ada" })).EnsureSuccessStatusCode();
        return client;
    }

    private static Task RunAsync(WebApplicationFactory<Program> app) =>
        app.Services.GetRequiredService<MarketWorker>().RunDueAsync(CancellationToken.None, force: true);

    [Fact]
    public async Task Prices_and_the_rate_follow_the_feeds_without_filling_the_activity_log()
    {
        var (app, _) = WithFakes();
        var client = await SignInAsync(app);
        await Json(await client.PutAsJsonAsync("/api/holdings/UCAP", new { name = "United Capital", market = "NGX", units = 100, avgCost = 10, price = 10 }));
        await Json(await client.PutAsJsonAsync("/api/holdings/NOTE1", new { name = "Private note", market = "NGX", units = 1, avgCost = 500, price = 500 }));
        var before = await Json(await client.PutAsJsonAsync("/api/watchlist/SEPLAT", new { name = "Seplat Energy", price = 5350 }));

        await RunAsync(app);

        var dash = await Json(await client.GetAsync("/api/portfolio"));
        JsonElement Holding(string t) => dash.GetProperty("holdings").EnumerateArray().Single(h => h.GetProperty("ticker").GetString() == t);
        Assert.Equal(20m, Holding("UCAP").GetProperty("price").GetDecimal());
        Assert.Equal(500m, Holding("NOTE1").GetProperty("price").GetDecimal()); // unlisted: keeps the typed price
        Assert.Equal(15_918.6m, dash.GetProperty("watchlist")[0].GetProperty("price").GetDecimal());
        Assert.Equal(1398.92m, dash.GetProperty("settings").GetProperty("fxRate").GetDecimal());
        Assert.Equal(before.GetProperty("activity").GetArrayLength(), dash.GetProperty("activity").GetArrayLength());
        Assert.Equal(before.GetProperty("version").GetInt32() + 1, dash.GetProperty("version").GetInt32());

        var market = await Json(await client.GetAsync("/api/market"));
        var quote = market.GetProperty("quotes").EnumerateArray().Single(q => q.GetProperty("ticker").GetString() == "UCAP");
        Assert.Equal([15m, 16m], quote.GetProperty("history").EnumerateArray().Select(x => x.GetDecimal()));
        Assert.All(market.GetProperty("feeds").EnumerateArray(), f => Assert.True(f.GetProperty("ok").GetBoolean()));

        var listed = await Json(await client.GetAsync("/api/market/listed"));
        Assert.Equal(["SEPLAT", "UCAP"], listed.EnumerateArray().Select(x => x.GetProperty("ticker").GetString()));

        var news = await Json(await client.GetAsync("/api/news"));
        Assert.Equal("UCAP", news.GetProperty("items")[0].GetProperty("tickers")[0].GetString());
        Assert.Equal(0, news.GetProperty("items")[1].GetProperty("tickers").GetArrayLength());
    }

    [Fact]
    public async Task Turning_automatic_prices_off_leaves_typed_prices_alone()
    {
        var (app, _) = WithFakes();
        var client = await SignInAsync(app);
        await Json(await client.PutAsJsonAsync("/api/holdings/UCAP", new { market = "NGX", units = 100, avgCost = 10, price = 10 }));
        var off = await Json(await client.PutAsJsonAsync("/api/settings", new { autoPrices = false }));
        Assert.False(off.GetProperty("settings").GetProperty("autoPrices").GetBoolean());

        await RunAsync(app);

        var dash = await Json(await client.GetAsync("/api/portfolio"));
        Assert.Equal(10m, dash.GetProperty("holdings")[0].GetProperty("price").GetDecimal());
        Assert.Equal(1500m, dash.GetProperty("settings").GetProperty("fxRate").GetDecimal());
    }

    [Fact]
    public async Task A_new_us_name_is_priced_without_waiting_for_the_next_round()
    {
        var (app, source) = WithFakes();
        var client = await SignInAsync(app);
        var worker = app.Services.GetRequiredService<MarketWorker>();
        await RunAsync(app);
        await Json(await client.PutAsJsonAsync("/api/holdings/VOO", new { market = "US", units = 1, avgCost = 500, price = 500 }));
        await Json(await client.PutAsJsonAsync("/api/holdings/NOPE", new { market = "US", units = 1, avgCost = 5, price = 5 }));
        var calls = source.UsCalls;

        for (var i = 0; i < 3; i++) // the unknown name must not trigger a request each time
        {
            await Json(await client.GetAsync("/api/market"));
            await worker.RunDueAsync(CancellationToken.None);
        }

        Assert.Equal(calls + 1, source.UsCalls);
        var market = await Json(await client.GetAsync("/api/market"));
        Assert.Equal(600m, market.GetProperty("quotes").EnumerateArray().Single(q => q.GetProperty("ticker").GetString() == "VOO").GetProperty("price").GetDecimal());
    }

    [Fact]
    public async Task A_listed_name_takes_the_market_price_as_soon_as_it_is_saved()
    {
        var (app, _) = WithFakes();
        var client = await SignInAsync(app);
        await RunAsync(app);

        static decimal Price(JsonElement d) => d.GetProperty("holdings")[0].GetProperty("price").GetDecimal();
        Assert.Equal(20m, Price(await Json(await client.PutAsJsonAsync("/api/holdings/UCAP", new { market = "NGX", units = 100, avgCost = 10, price = 10 }))));
        Assert.Equal(11m, Price(await Json(await client.PostAsJsonAsync("/api/prices", new { prices = new { UCAP = 11 } })))); // typed on purpose: stands until the next round
        await Json(await client.PutAsJsonAsync("/api/settings", new { autoPrices = false }));
        await Json(await client.PostAsJsonAsync("/api/prices", new { prices = new { UCAP = 12 } }));
        Assert.Equal(20m, Price(await Json(await client.PutAsJsonAsync("/api/settings", new { autoPrices = true }))));
    }

    [Fact]
    public async Task News_searches_run_hourly_and_a_failed_feed_keeps_its_headlines()
    {
        var clock = new StepClock(new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var web = new FakeWeb();
        var source = new RssNewsSource(web, clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<RssNewsSource>.Instance);
        TrackedName[] names = [new("UCAP", "United Capital")];

        var first = await source.GetAsync(names, CancellationToken.None);
        clock.Now += TimeSpan.FromMinutes(15);
        web.Broken = true;
        var second = await source.GetAsync(names, CancellationToken.None);
        Assert.Equal(1, web.Searches);
        Assert.Equal(first.Select(n => n.Title), second.Select(n => n.Title));
        clock.Now += TimeSpan.FromHours(1);
        await source.GetAsync(names, CancellationToken.None);
        Assert.Equal(2, web.Searches);
    }

    private sealed class StepClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeWeb : HttpMessageHandler, IHttpClientFactory
    {
        public bool Broken { get; set; }
        public int Searches { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var search = request.RequestUri!.Host == "news.google.com";
            if (search) Searches++;
            if (Broken) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            var title = search ? "United Capital raises payout" : "Headline from " + request.RequestUri.Host + request.RequestUri.AbsolutePath;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"<rss><channel><item><title>{title}</title><link>https://example.com/markets/{title.Length}</link><pubDate>Wed, 23 Dec 2026 10:00:00 GMT</pubDate></item></channel></rss>"),
            });
        }
    }

    [Fact]
    public async Task A_dead_feed_keeps_the_last_prices_and_says_so()
    {
        var (app, source) = WithFakes();
        var client = await SignInAsync(app);
        await Json(await client.PutAsJsonAsync("/api/watchlist/UCAP", new { name = "United Capital", price = 1 }));
        var worker = app.Services.GetRequiredService<MarketWorker>();
        await RunAsync(app);
        source.Broken = true;
        await worker.RunDueAsync(CancellationToken.None, force: true);

        var market = await Json(await client.GetAsync("/api/market"));
        var ngx = market.GetProperty("feeds")[0];
        Assert.False(ngx.GetProperty("ok").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, ngx.GetProperty("checkedAt").ValueKind);
        Assert.Equal(20m, market.GetProperty("quotes")[0].GetProperty("price").GetDecimal());
    }

    [Fact]
    public async Task Market_needs_a_session_and_refresh_needs_write_access()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Browser().GetAsync("/api/market")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Browser().GetAsync("/api/news")).StatusCode);
        var reader = await factory.KeyClientAsync(await factory.SignedInAsync(), readOnly: true);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/market")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync("/api/market/refresh", null)).StatusCode);
    }

    [Fact]
    public async Task Manual_refresh_is_limited_to_once_a_minute()
    {
        var (app, _) = WithFakes();
        var client = await SignInAsync(app);
        Assert.True((await Json(await client.PostAsync("/api/market/refresh", null))).GetProperty("started").GetBoolean());
        Assert.False((await Json(await client.PostAsync("/api/market/refresh", null))).GetProperty("started").GetBoolean());
    }
}
