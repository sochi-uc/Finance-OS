using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Markets;

/// <summary>One listed price. <paramref name="Change"/> is against the previous close, in the listing currency.</summary>
public sealed record Quote(
    string Symbol, string Name, Market Market, decimal Price, decimal PreviousClose, decimal Change,
    decimal ChangePct, DateTimeOffset AsOf);

/// <summary>An official end-of-day price, kept so charts are built from real closes only.</summary>
public sealed record Close(string Symbol, Market Market, DateOnly Day, decimal Price);

public sealed record QuoteBatch(IReadOnlyList<Quote> Quotes, IReadOnlyList<Close> Closes);

public sealed record IndexPoint(DateOnly On, decimal Value);

public sealed record IndexSeries(string Name, decimal Value, decimal ChangePct, DateOnly AsOf, IReadOnlyList<IndexPoint> Points);

public sealed record FxRate(decimal NgnPerUsd, DateTimeOffset AsOf);

/// <param name="Region">"ng" for Nigerian business desks, "world" for international ones.</param>
public sealed record NewsItem(string Id, string Title, string Url, string Source, DateTimeOffset PublishedAt, string Summary, string Region);

/// <summary>A company the owner holds or watches; its name and ticker decide which headlines are about it.</summary>
public sealed record TrackedName(string Ticker, string Name);

/// <summary>The feeds the app keeps fresh by itself. Each one fails, retries and reports on its own.</summary>
public enum Feed
{
    Ngx = 0,
    Us = 1,
    Index = 2,
    Fx = 3,
    News = 4,
}

/// <param name="CheckedAt">Last successful check, null until the first one lands.</param>
public sealed record FeedState(DateTimeOffset? CheckedAt, bool Ok);

// ---------------------------------------------------------------- ports

/// <summary>Outside sources. Every call throws on failure; the caller keeps the last good copy.</summary>
public interface IMarketSource
{
    Task<QuoteBatch> GetNgxAsync(CancellationToken ct);
    Task<QuoteBatch> GetUsAsync(IReadOnlyCollection<string> symbols, CancellationToken ct);
    Task<IndexSeries> GetIndexAsync(CancellationToken ct);
    Task<FxRate> GetFxAsync(CancellationToken ct);
}

public interface INewsSource
{
    Task<IReadOnlyList<NewsItem>> GetAsync(IReadOnlyCollection<TrackedName> tracked, CancellationToken ct);
}

/// <summary>Last good copy of each feed plus the history of official closes, so a restart never shows a blank screen.</summary>
public interface IMarketStore
{
    Task<IReadOnlyDictionary<Feed, (string Json, DateTimeOffset At)>> LoadAsync(CancellationToken ct);
    Task SaveAsync(Feed feed, string json, DateTimeOffset at, CancellationToken ct);
    Task SaveClosesAsync(IReadOnlyList<Close> closes, CancellationToken ct);

    /// <summary>The newest closes per symbol, oldest first.</summary>
    Task<IReadOnlyDictionary<(Market Market, string Symbol), IReadOnlyList<decimal>>> GetClosesAsync(
        IReadOnlyCollection<string> symbols, int take, CancellationToken ct);
}

// ---------------------------------------------------------------- wire

public sealed record MarketDto(
    bool AutoPrices,
    IReadOnlyList<FeedDto> Feeds,
    IReadOnlyList<QuoteDto> Quotes,
    IndexSeries? Index,
    QuoteDto? UsIndex,
    IReadOnlyList<QuoteDto> Gainers,
    IReadOnlyList<QuoteDto> Losers,
    FxRate? Fx);

public sealed record FeedDto(string Key, string Label, string Source, string SourceUrl, DateTimeOffset? CheckedAt, bool Ok);

public sealed record QuoteDto(
    string Ticker, string Name, string Market, decimal Price, decimal Change, decimal ChangePct, DateTimeOffset AsOf,
    IReadOnlyList<decimal> History);

public sealed record NewsDto(DateTimeOffset? CheckedAt, bool Ok, IReadOnlyList<string> Sources, IReadOnlyList<NewsItemDto> Items);

public sealed record NewsItemDto(
    string Id, string Title, string Url, string Source, DateTimeOffset PublishedAt, string Summary, string Region,
    IReadOnlyList<string> Tickers, IReadOnlyList<string> Topics);

/// <summary>Asks the background worker for a refresh now instead of at its next slot.</summary>
public interface IMarketRefresher
{
    /// <summary>False when a manual refresh already ran in the last minute.</summary>
    bool RequestRefresh();

    /// <summary>Names that have no US price yet. Each is asked for once, straight away.</summary>
    void NeedUs(IEnumerable<string> symbols);
}

public sealed record ListedDto(string Ticker, decimal Price, decimal ChangePct);
