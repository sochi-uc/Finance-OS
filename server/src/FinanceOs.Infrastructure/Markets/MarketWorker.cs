using System.Text.Json;
using FinanceOs.Application;
using FinanceOs.Application.Markets;
using FinanceOs.Domain.Portfolios;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FinanceOs.Infrastructure.Markets;

/// <summary>
/// Keeps prices, the exchange rate and headlines current with nobody asking. Each feed runs on its own clock:
/// often while its market trades, rarely when it's shut. A feed that fails keeps its last good data on screen
/// and is retried after 2, 4, 8… minutes, up to an hour.
/// </summary>
internal sealed class MarketWorker(
    IServiceScopeFactory scopes, IMarketSource source, INewsSource news, MarketBoard board, IChangeNotifier notifier,
    IConfiguration config, TimeProvider clock, ILogger<MarketWorker> log) : BackgroundService, IMarketRefresher
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ManualGap = TimeSpan.FromMinutes(1);

    // US symbols need the NGX list first (it decides which research names are not Nigerian), hence the order.
    private static readonly Feed[] Order = [Feed.Ngx, Feed.Us, Feed.Fx, Feed.Index, Feed.News];

    private readonly Dictionary<Feed, DateTimeOffset> _due = [];
    private readonly Dictionary<Feed, int> _failures = [];
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly HashSet<string> _usAsked = [];
    private readonly Lock _gate = new();
    private DateTimeOffset _lastManual = DateTimeOffset.MinValue;
    private volatile bool _force;
    private volatile bool _usWanted;

    public bool RequestRefresh()
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            if (now - _lastManual < ManualGap) return false;
            _lastManual = now;
            _force = true;
            if (_wake.CurrentCount == 0) _wake.Release();
            return true;
        }
    }

    public void NeedUs(IEnumerable<string> symbols)
    {
        lock (_gate)
        {
            // Asked once per name: a symbol no source knows must not cause a request on every page view.
            var before = _usAsked.Count;
            _usAsked.UnionWith(symbols);
            if (_usAsked.Count == before) return;
            _usWanted = true;
            if (_wake.CurrentCount == 0) _wake.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Market:Enabled", true)) return;
        try
        {
            await RestoreAsync(stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunDueAsync(stoppingToken);
                await _wake.WaitAsync(Tick, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
    }

    private async Task RestoreAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        foreach (var (feed, saved) in await scope.ServiceProvider.GetRequiredService<IMarketStore>().LoadAsync(ct))
            board.Restore(feed, saved.Json, saved.At);
    }

    internal async Task RunDueAsync(CancellationToken ct, bool force = false)
    {
        force |= _force;
        _force = false;
        if (_usWanted)
        {
            _usWanted = false;
            _due.Remove(Feed.Us);
        }

        var ran = false;
        var pricesPending = false;
        foreach (var feed in Order)
        {
            if (pricesPending && feed > Feed.Us && feed != Feed.Fx)
            {
                // Prices reach the portfolios before the slower feeds load, so a quote and a holding never disagree for long.
                pricesPending = false;
                await ApplyAsync(ct);
                notifier.PublishMarket();
            }

            var now = clock.GetUtcNow();
            if (!force && _due.TryGetValue(feed, out var due) && now < due) continue;
            ran = true;
            pricesPending |= feed is Feed.Ngx or Feed.Us or Feed.Fx;
            try
            {
                await RefreshAsync(feed, ct);
                _failures[feed] = 0;
                _due[feed] = clock.GetUtcNow() + Interval(feed, now);
            }
#pragma warning disable CA1031 // whatever a source does wrong, the others and the app carry on
            catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                board.Fail(feed);
                var n = _failures[feed] = _failures.GetValueOrDefault(feed) + 1;
                var wait = TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Min(n, 6))));
                _due[feed] = clock.GetUtcNow() + wait;
                log.LogWarning("Market feed {Feed} failed ({Count} in a row), next try in {Wait}: {Reason}", feed, n, wait, ex.Message);
            }
        }

        if (ran) notifier.PublishMarket();
    }

    private async Task RefreshAsync(Feed feed, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IMarketStore>();
        object value;
        switch (feed)
        {
            case Feed.Ngx:
                var ngx = await source.GetNgxAsync(ct);
                await store.SaveClosesAsync(ngx.Closes, ct);
                value = KeepDates(ngx.Quotes, board);
                break;
            case Feed.Us:
                var us = await source.GetUsAsync((await TrackingAsync(scope, ct)).UsSymbols, ct);
                await store.SaveClosesAsync(us.Closes, ct);
                value = us.Quotes;
                break;
            case Feed.Index:
                value = await source.GetIndexAsync(ct);
                break;
            case Feed.Fx:
                value = await source.GetFxAsync(ct);
                break;
            default:
                value = await news.GetAsync((await TrackingAsync(scope, ct)).Names, ct);
                break;
        }

        var at = clock.GetUtcNow();
        board.Set(feed, value, at);
        await store.SaveAsync(feed, JsonSerializer.Serialize(value, value.GetType()), at, ct);
    }

    /// <summary>
    /// An undated price list that hasn't changed at all is the same session seen again (a holiday, or before the open),
    /// so it keeps the date it had.
    /// </summary>
    internal static IReadOnlyList<Quote> KeepDates(IReadOnlyList<Quote> fresh, MarketBoard board)
    {
        var same = fresh.All(q => board.Find(Market.NGX, q.Symbol) is { } old && old.Price == q.Price && old.Change == q.Change);
        return same ? fresh.Select(q => q with { AsOf = board.Find(Market.NGX, q.Symbol)!.AsOf }).ToList() : fresh;
    }

    private async Task<TrackingList> TrackingAsync(AsyncServiceScope scope, CancellationToken ct) =>
        TrackingList.From(await scope.ServiceProvider.GetRequiredService<IPortfolioStore>().ListAsync(ct), board);

    private async Task ApplyAsync(CancellationToken ct)
    {
        IReadOnlyList<string> owners;
        await using (var scope = scopes.CreateAsyncScope()) owners = (await TrackingAsync(scope, ct)).AutoPricedOwners;
        foreach (var owner in owners)
        {
            await using var scope = scopes.CreateAsyncScope(); // a DbContext per owner: one conflict can't spoil the next
            await scope.ServiceProvider.GetRequiredService<PortfolioService>().ApplyMarketAsync(owner, ct);
        }
    }

    /// <summary>How long until the next look, given the time of this one (UTC).</summary>
    internal static TimeSpan Interval(Feed feed, DateTimeOffset now)
    {
        var weekday = now.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
        var hour = now.UtcDateTime.TimeOfDay.TotalHours;
        return feed switch
        {
            Feed.Ngx => weekday && hour is >= 9 and < 17 ? TimeSpan.FromMinutes(10) : TimeSpan.FromHours(2),   // trades 09:00–13:30 UTC, closes published after
            Feed.Us => weekday && hour is >= 13 and < 22 ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(2),    // 09:30–16:00 New York, summer and winter time
            Feed.Index => TimeSpan.FromHours(3),
            Feed.Fx => TimeSpan.FromHours(6), // the source itself updates once a day
            _ => TimeSpan.FromMinutes(15),
        };
    }

    public override void Dispose()
    {
        _wake.Dispose();
        base.Dispose();
    }
}
