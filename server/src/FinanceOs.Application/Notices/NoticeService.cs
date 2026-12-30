using FinanceOs.Application.Banking;
using FinanceOs.Application.Mail;
using FinanceOs.Application.Markets;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Notices;

/// <summary>Gathers the facts, asks <see cref="NoticeBuilder"/> what is worth saying, and remembers what was seen.</summary>
public sealed class NoticeService(
    IPortfolioStore portfolios, IBankingStore banking, IMailStore mail, INoticeStore marks, PortfolioService portfolioService, MarketBoard board,
    IChangeNotifier notifier, TimeProvider clock)
{
    private const int MaxRows = 20_000;
    private const int KeepMarksDays = 400;

    public async Task<NoticesDto> GetAsync(string ownerId, CancellationToken ct)
    {
        var p = await PortfolioAsync(ownerId, ct);
        var seen = (await marks.GetAsync(p.Id, ct)).GroupBy(m => m.Key).ToDictionary(g => g.Key, g => g.Any(m => m.Dismissed), StringComparer.Ordinal);
        var groups = (await BuildAsync(p, ct))
            .Select(g => g with { Items = g.Items.Where(n => !seen.GetValueOrDefault(n.Key)).Select(n => n with { New = !seen.ContainsKey(n.Key) }).ToList() })
            .Where(g => g.Items.Count > 0).OrderBy(g => g.Items[0].Priority).ToList();
        return new NoticesDto(groups.Sum(g => g.Items.Count(n => n.New && n.Priority < 3)), groups);
    }

    /// <summary>Marks notices as seen, or puts them away. Keys that aren't on show now are ignored, so nothing made up is ever stored.</summary>
    public async Task MarkAsync(string ownerId, IReadOnlyList<string>? keys, bool dismiss, CancellationToken ct)
    {
        var p = await PortfolioAsync(ownerId, ct);
        var asked = (keys ?? []).ToHashSet(StringComparer.Ordinal);
        var shown = (await BuildAsync(p, ct)).SelectMany(g => g.Items).Select(n => n.Key).Where(k => k.Length <= NoticeMark.KeyMax && asked.Contains(k)).ToList();
        if (shown.Count == 0) return;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var known = await marks.GetAsync(p.Id, ct);
        marks.RemoveRange(known.Where(m => m.On < today.AddDays(-KeepMarksDays)));
        foreach (var key in shown)
        {
            var mark = known.FirstOrDefault(m => m.Key == key);
            if (mark is null) marks.Add(mark = NoticeMark.Create(p.Id, key, today));
            if (dismiss) mark.Dismiss();
        }

        await banking.SaveChangesAsync(ct);
        notifier.PublishNotices(ownerId);
    }

    public async Task<DividendsDto> GetDividendsAsync(string ownerId, CancellationToken ct)
    {
        var p = await PortfolioAsync(ownerId, ct);
        var rows = await banking.GetDividendsAsync(p.Id, ct);
        return DividendBook.Read(rows, Names(p), DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
    }

    private async Task<IReadOnlyList<NoticeGroupDto>> BuildAsync(Portfolio p, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var accounts = await banking.GetAccountsAsync(p.Id, ct);
        var naira = accounts.Where(a => a.Currency == Currency.NGN).Select(a => a.Id).ToList();
        // Back to January at least, so the year's dividends are whole; five months are enough for everything else.
        var from = new DateOnly(today.Year, today.Month, 1).AddMonths(-5);
        if (from.Year == today.Year) from = new DateOnly(today.Year, 1, 1);
        var rows = naira.Count == 0 ? [] : await banking.GetFlowsAsync(p.Id, naira, from, null, MaxRows, ct);
        var link = await mail.GetAsync(p.Id, ct);
        var locked = link is null ? 0 : (await mail.CountsAsync(p.Id, ct)).Where(c => c.Outcome == MailOutcome.Locked).Sum(c => c.Count);
        var muted = p.NewsMuted.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return NoticeBuilder.Build(new NoticeFacts(
            now, accounts, rows, p.Budget.Where(b => b.Category == BudgetCategory.Invest).Sum(b => b.Amount),
            p.Holdings.Select(h => new TrackedName(h.Ticker, h.Name)).ToList(), p.Watchlist.Select(w => new TrackedName(w.Ticker, w.Name)).ToList(),
            board.News.Where(n => !muted.Contains(n.Source)).ToList(), t => board.Find(t), link?.Status == MailLinkStatus.Reconnect, locked));
    }

    private static List<TrackedName> Names(Portfolio p) =>
        p.Holdings.Select(h => new TrackedName(h.Ticker, h.Name)).Concat(p.Watchlist.Select(w => new TrackedName(w.Ticker, w.Name))).DistinctBy(n => n.Ticker).ToList();

    private async Task<Portfolio> PortfolioAsync(string ownerId, CancellationToken ct)
    {
        await portfolioService.EnsurePortfolioAsync(ownerId, ct);
        return (await portfolios.GetAsync(ownerId, ct))!;
    }
}
