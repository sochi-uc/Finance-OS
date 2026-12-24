using FinanceOs.Application.Mail;
using FinanceOs.Domain.Banking;
using FinanceOs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceOs.Infrastructure.Mail;

internal sealed class MailStore(FinanceDbContext db) : IMailStore
{
    private static readonly MailOutcome[] Waits = [MailOutcome.Locked, MailOutcome.NoAccount, MailOutcome.OtherAccount, MailOutcome.Unreadable];

    public Task<MailLink?> GetAsync(Guid portfolioId, CancellationToken ct) => db.MailLinks.SingleOrDefaultAsync(x => x.PortfolioId == portfolioId, ct);
    public void Add(MailLink link) => db.MailLinks.Add(link);
    public void Add(MailMessage message) => db.MailMessages.Add(message);

    public async Task<IReadOnlyList<string>> ConnectedOwnersAsync(CancellationToken ct) =>
        await db.MailLinks.AsNoTracking().Where(x => x.Status == MailLinkStatus.Connected).Select(x => x.OwnerId).ToListAsync(ct);

    public async Task<HashSet<string>> SeenAsync(Guid portfolioId, MailBank bank, CancellationToken ct) =>
        (await Of(portfolioId, bank).Where(m => m.Outcome != MailOutcome.Pending).Select(m => m.MessageId).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

    public async Task<IReadOnlyList<MailMessage>> PendingAsync(Guid portfolioId, MailBank bank, CancellationToken ct) =>
        await Of(portfolioId, bank).Where(m => m.Outcome == MailOutcome.Pending).ToListAsync(ct);

    public async Task RetryAsync(Guid portfolioId, MailBank bank, CancellationToken ct)
    {
        foreach (var m in await Of(portfolioId, bank).Where(m => Waits.Contains(m.Outcome)).ToListAsync(ct)) m.Set(MailOutcome.Pending);
    }

    public async Task<IReadOnlyList<MailMessage>> RecentAsync(Guid portfolioId, int take, CancellationToken ct) =>
        await db.MailMessages.AsNoTracking().Where(m => m.PortfolioId == portfolioId).OrderByDescending(m => m.Id).Take(take).ToListAsync(ct);

    public async Task<IReadOnlyList<(MailBank Bank, MailOutcome Outcome, int Count)>> CountsAsync(Guid portfolioId, CancellationToken ct) =>
        (await db.MailMessages.AsNoTracking().Where(m => m.PortfolioId == portfolioId).GroupBy(m => new { m.Bank, m.Outcome })
            .Select(g => new { g.Key.Bank, g.Key.Outcome, Count = g.Count() }).ToListAsync(ct)).Select(g => (g.Bank, g.Outcome, g.Count)).ToList();

    private IQueryable<MailMessage> Of(Guid portfolioId, MailBank bank) => db.MailMessages.Where(m => m.PortfolioId == portfolioId && m.Bank == bank);
}
