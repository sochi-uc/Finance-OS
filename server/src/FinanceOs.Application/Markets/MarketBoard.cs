using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Text.Json;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Markets;

/// <summary>
/// The current picture of the market, shared by every request. Readers get immutable snapshots; only the
/// background worker writes. A failed refresh changes the status and nothing else, so the last good prices stay up.
/// </summary>
public sealed class MarketBoard
{
    public const string UsIndexSymbol = ".SPX";

    private readonly ConcurrentDictionary<Feed, FeedState> _state = new();
    private volatile FrozenDictionary<string, Quote> _ngx = FrozenDictionary<string, Quote>.Empty;
    private volatile FrozenDictionary<string, Quote> _us = FrozenDictionary<string, Quote>.Empty;
    private volatile IndexSeries? _index;
    private volatile FxRate? _fx;
    private volatile IReadOnlyList<NewsItem> _news = [];

    public IEnumerable<Quote> Ngx => _ngx.Values;
    public IndexSeries? Index => _index;
    public FxRate? Fx => _fx;
    public IReadOnlyList<NewsItem> News => _news;
    public Quote? UsIndex => _us.GetValueOrDefault(UsIndexSymbol);

    public FeedState State(Feed feed) => _state.GetValueOrDefault(feed) ?? new FeedState(null, true);

    /// <summary>The quote for a holding, in the market it trades on.</summary>
    public Quote? Find(Market market, string ticker) => (market == Market.US ? _us : _ngx).GetValueOrDefault(ticker);

    /// <summary>Research cards don't record a market: a ticker listed in Lagos is the Lagos one.</summary>
    public Quote? Find(string ticker) => _ngx.GetValueOrDefault(ticker) ?? _us.GetValueOrDefault(ticker);

    /// <summary>True once Lagos prices are in, which is when "not on NGX" starts to mean something.</summary>
    public bool KnowsNgx => _ngx.Count > 0;

    public void Set(Feed feed, object value, DateTimeOffset at)
    {
        switch (feed, value)
        {
            case (Feed.Ngx, IReadOnlyList<Quote> q): _ngx = Freeze(q); break;
            case (Feed.Us, IReadOnlyList<Quote> q): _us = Freeze(q); break;
            case (Feed.Index, IndexSeries s): _index = s; break;
            case (Feed.Fx, FxRate r): _fx = r; break;
            case (Feed.News, IReadOnlyList<NewsItem> n): _news = n; break;
            default: throw new ArgumentException($"Unexpected value for {feed}.", nameof(value));
        }

        _state[feed] = new FeedState(at, true);
    }

    public void Fail(Feed feed) => _state[feed] = State(feed) with { Ok = false };

    /// <summary>Restores a saved copy at start-up. A copy this version can't read is ignored: a fresh one is on its way.</summary>
    public void Restore(Feed feed, string json, DateTimeOffset at)
    {
        try
        {
            object? value = feed switch
            {
                Feed.Ngx or Feed.Us => JsonSerializer.Deserialize<List<Quote>>(json),
                Feed.Index => JsonSerializer.Deserialize<IndexSeries>(json),
                Feed.Fx => JsonSerializer.Deserialize<FxRate>(json),
                Feed.News => JsonSerializer.Deserialize<List<NewsItem>>(json),
                _ => null,
            };
            if (value is not null) Set(feed, value, at);
        }
        catch (JsonException)
        {
            // Written by an older version.
        }
    }

    private static FrozenDictionary<string, Quote> Freeze(IReadOnlyList<Quote> quotes) =>
        quotes.DistinctBy(q => q.Symbol).ToFrozenDictionary(q => q.Symbol, StringComparer.Ordinal);
}
