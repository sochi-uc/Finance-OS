using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Markets;

/// <summary>Reads the market board from one owner's point of view: their names, their headlines.</summary>
public sealed class MarketService(IPortfolioStore portfolios, IMarketStore store, MarketBoard board, IMarketRefresher refresher)
{
    private const int HistoryDays = 60;
    private const int NewsTake = 80;

    private static readonly (Feed Feed, string Key, string Label, string Source, string Url)[] Feeds =
    [
        (Feed.Ngx, "ngx", "NGX prices", "Nigerian Exchange", "https://ngxgroup.com/exchange/data/equities-price-list/"),
        (Feed.Us, "us", "US prices", "CNBC", "https://www.cnbc.com/markets/"),
        (Feed.Index, "index", "NGX All-Share", "Nigerian Exchange", "https://ngxgroup.com/exchange/data/indices/"),
        (Feed.Fx, "fx", "Dollar rate", "ExchangeRate-API", "https://www.exchangerate-api.com"),
        (Feed.News, "news", "News", "Publisher feeds and Google News", "https://news.google.com"),
    ];

    public async Task<MarketDto> GetAsync(string ownerId, CancellationToken ct)
    {
        var p = await portfolios.GetAsync(ownerId, ct);
        if (p is not null && board.State(Feed.Us).CheckedAt is not null)
        {
            // A US name added since the last check gets its price now, not at the next one.
            var missing = TrackingList.From([p], board).UsSymbols.Where(s => board.Find(Market.US, s) is null).ToList();
            if (missing.Count > 0) refresher.NeedUs(missing);
        }

        var quotes = (p?.Holdings.Select(h => board.Find(h.Market, h.Ticker)) ?? [])
            .Concat(p?.Watchlist.Select(w => board.Find(w.Ticker)) ?? [])
            .OfType<Quote>()
            .DistinctBy(q => (q.Market, q.Symbol))
            .ToList();
        var closes = await store.GetClosesAsync(quotes.Select(q => q.Symbol).ToHashSet(), HistoryDays, ct);

        QuoteDto Dto(Quote q) => new(q.Symbol, q.Name, q.Market.ToString(), q.Price, q.Change, q.ChangePct, q.AsOf,
            closes.GetValueOrDefault((q.Market, q.Symbol)) ?? []);

        var moved = board.Ngx.Where(q => q.ChangePct != 0).OrderByDescending(q => q.ChangePct).ThenBy(q => q.Symbol, StringComparer.Ordinal).ToList();
        return new MarketDto(
            p?.AutoPrices ?? true,
            Feeds.Select(f => new FeedDto(f.Key, f.Label, f.Source, f.Url, board.State(f.Feed).CheckedAt, board.State(f.Feed).Ok)).ToList(),
            quotes.Select(Dto).ToList(),
            board.Index,
            board.UsIndex is { } us ? Dto(us) : null,
            moved.Where(q => q.ChangePct > 0).Take(5).Select(Dto).ToList(),
            moved.Where(q => q.ChangePct < 0).Reverse().Take(5).Select(Dto).ToList(),
            board.Fx);
    }

    /// <summary>Everything trading in Lagos, so a form can offer names and fill in the price.</summary>
    public IReadOnlyList<ListedDto> GetListed() =>
        board.Ngx.OrderBy(q => q.Symbol, StringComparer.Ordinal).Select(q => new ListedDto(q.Symbol, q.Price, q.ChangePct)).ToList();

    public async Task<NewsDto> GetNewsAsync(string ownerId, CancellationToken ct)
    {
        var p = await portfolios.GetAsync(ownerId, ct);
        var names = (p?.Holdings.Select(h => new TrackedName(h.Ticker, h.Name)) ?? [])
            .Concat(p?.Watchlist.Select(w => new TrackedName(w.Ticker, w.Name)) ?? [])
            .DistinctBy(n => n.Ticker)
            .ToList();
        var topics = p?.NewsTopics.Select(t => new TrackedName(string.Empty, t)).ToList() ?? [];
        var muted = p?.NewsMuted.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var state = board.State(Feed.News);
        var sources = board.News.GroupBy(n => n.Source).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).ToList();
        return new NewsDto(state.CheckedAt, state.Ok, sources, board.News.Where(n => !muted.Contains(n.Source)).Take(NewsTake).Select(n => new NewsItemDto(
            n.Id, n.Title, n.Url, n.Source, n.PublishedAt, n.Summary, n.Region,
            names.Where(x => NameMatcher.Matches(n.Title, x)).Select(x => x.Ticker).ToList(),
            topics.Where(x => NameMatcher.Matches(n.Title, x)).Select(x => x.Name).ToList())).ToList());
    }
}

/// <summary>What the worker has to fetch, across every owner on this server.</summary>
public sealed record TrackingList(IReadOnlyList<string> AutoPricedOwners, IReadOnlyList<string> UsSymbols, IReadOnlyList<TrackedName> Names)
{
    public static TrackingList From(IReadOnlyList<Portfolio> portfolios, MarketBoard board)
    {
        var us = portfolios.SelectMany(p => p.Holdings).Where(h => h.Market == Market.US).Select(h => h.Ticker)
            .Concat(board.KnowsNgx
                ? portfolios.SelectMany(p => p.Watchlist).Where(w => board.Find(Market.NGX, w.Ticker) is null)
                    .Where(w => !portfolios.SelectMany(p => p.Holdings).Any(h => h.Ticker == w.Ticker && h.Market == Market.NGX))
                    .Select(w => w.Ticker)
                : [])
            .Distinct().Take(100).ToList();
        var names = portfolios.SelectMany(p => p.Watchlist.Select(w => new TrackedName(w.Ticker, w.Name)))
            .Concat(portfolios.SelectMany(p => p.Holdings.Select(h => new TrackedName(h.Ticker, h.Name))))
            .DistinctBy(n => n.Ticker).ToList();
        // Topics first: the number of searches is capped, and these were asked for by name.
        names = portfolios.SelectMany(p => p.NewsTopics).Distinct(StringComparer.OrdinalIgnoreCase).Select(t => new TrackedName(string.Empty, t)).Concat(names).ToList();
        return new TrackingList(portfolios.Where(p => p.AutoPrices).Select(p => p.OwnerId).ToList(), us, names);
    }
}
