using FinanceOs.Application.Markets;
using FinanceOs.Domain.Portfolios;
using FinanceOs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceOs.Infrastructure.Markets;

/// <summary>The last good reply of one feed. Public market data only, nothing about an owner.</summary>
public sealed class MarketCacheEntry
{
    public Feed Feed { get; set; }
    public string Json { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
}

public sealed class DailyClose
{
    public Market Market { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public DateOnly Day { get; set; }
    public decimal Price { get; set; }
}

internal sealed class MarketStore(FinanceDbContext db) : IMarketStore
{
    public async Task<IReadOnlyDictionary<Feed, (string Json, DateTimeOffset At)>> LoadAsync(CancellationToken ct) =>
        await db.MarketCache.AsNoTracking().ToDictionaryAsync(x => x.Feed, x => (x.Json, x.At), ct);

    public async Task SaveAsync(Feed feed, string json, DateTimeOffset at, CancellationToken ct)
    {
        var row = await db.MarketCache.SingleOrDefaultAsync(x => x.Feed == feed, ct);
        if (row is null) db.MarketCache.Add(row = new MarketCacheEntry { Feed = feed });
        row.Json = json;
        row.At = at;
        await db.SaveChangesAsync(ct);
    }

    public async Task SaveClosesAsync(IReadOnlyList<Close> closes, CancellationToken ct)
    {
        foreach (var group in closes.GroupBy(c => (c.Market, c.Day)))
        {
            var known = await db.DailyCloses.Where(x => x.Market == group.Key.Market && x.Day == group.Key.Day).ToDictionaryAsync(x => x.Symbol, ct);
            foreach (var c in group.DistinctBy(c => c.Symbol))
            {
                if (known.TryGetValue(c.Symbol, out var row)) row.Price = c.Price;
                else db.DailyCloses.Add(new DailyClose { Market = c.Market, Symbol = c.Symbol, Day = c.Day, Price = c.Price });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyDictionary<(Market Market, string Symbol), IReadOnlyList<decimal>>> GetClosesAsync(
        IReadOnlyCollection<string> symbols, int take, CancellationToken ct)
    {
        if (symbols.Count == 0) return new Dictionary<(Market, string), IReadOnlyList<decimal>>();
        // Bounded by date, not row count: weekends and holidays make `take` sessions span about 1.6x as many days.
        var newest = await db.DailyCloses.MaxAsync(x => (DateOnly?)x.Day, ct);
        if (newest is null) return new Dictionary<(Market, string), IReadOnlyList<decimal>>();
        var from = newest.Value.AddDays(-(take * 8 / 5));
        var rows = await db.DailyCloses.AsNoTracking().Where(x => symbols.Contains(x.Symbol) && x.Day >= from).OrderBy(x => x.Day).ToListAsync(ct);
        return rows.GroupBy(x => (x.Market, x.Symbol))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<decimal>)g.TakeLast(take).Select(x => x.Price).ToList());
    }
}
