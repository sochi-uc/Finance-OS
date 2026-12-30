using FinanceOs.Application.Banking;
using FinanceOs.Application.Common;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;
using Microsoft.EntityFrameworkCore;

namespace FinanceOs.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IBankingStore"/>. SQLite stores decimals as text, so it can test them
/// for equality but cannot compare, order or sum them in SQL: direction is filtered on the stored IsCredit flag,
/// rows are ordered by date and id, and totals are added up in memory over bounded result sets.
/// </summary>
internal sealed class BankingStore(FinanceDbContext db) : IBankingStore
{
    // Ordered in memory: SQLite cannot ORDER BY a DateTimeOffset. An owner has at most 50 accounts.
    public async Task<IReadOnlyList<Account>> GetAccountsAsync(Guid portfolioId, CancellationToken ct) =>
        (await db.Accounts.Where(a => a.PortfolioId == portfolioId).ToListAsync(ct)).OrderBy(a => a.CreatedAt).ToList();

    public Task<Account?> GetAccountAsync(Guid portfolioId, Guid accountId, CancellationToken ct) =>
        db.Accounts.SingleOrDefaultAsync(a => a.PortfolioId == portfolioId && a.Id == accountId, ct);

    public void Add(Account account) => db.Accounts.Add(account);
    public void Remove(Account account) => db.Accounts.Remove(account);

    public async Task<IReadOnlyDictionary<Guid, AccountStats>> GetAccountStatsAsync(Guid portfolioId, CancellationToken ct)
    {
        var rows = await db.BankTransactions.AsNoTracking()
            .Where(t => t.PortfolioId == portfolioId)
            .GroupBy(t => t.AccountId)
            .Select(g => new { g.Key, Count = g.Count(), First = g.Min(t => t.PostedOn), Last = g.Max(t => t.PostedOn) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => new AccountStats(r.Count, r.First, r.Last));
    }

    public async Task<IReadOnlyList<BankTransaction>> GetRowsAsync(Guid accountId, DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.BankTransactions.Where(t => t.AccountId == accountId && t.PostedOn >= from && t.PostedOn <= to)
            .OrderBy(t => t.PostedOn).ThenBy(t => t.Id).ToListAsync(ct);

    public void AddRange(IEnumerable<BankTransaction> transactions) => db.BankTransactions.AddRange(transactions);

    public void RemoveRange(IEnumerable<BankTransaction> transactions) => db.BankTransactions.RemoveRange(transactions);

    public Task<BankTransaction?> GetTransactionAsync(Guid portfolioId, long id, CancellationToken ct) =>
        db.BankTransactions.SingleOrDefaultAsync(t => t.PortfolioId == portfolioId && t.Id == id, ct);

    public async Task<IReadOnlyList<BankTransaction>> GetForUpdateAsync(Guid portfolioId, int cap, CancellationToken ct) =>
        await db.BankTransactions.Where(t => t.PortfolioId == portfolioId).OrderBy(t => t.Id).Take(cap).ToListAsync(ct);

    public async Task<IReadOnlyList<BankTransaction>> GetByCounterpartyAsync(Guid portfolioId, string counterparty, CancellationToken ct) =>
        string.IsNullOrEmpty(counterparty)
            ? []
            : await db.BankTransactions.Where(t => t.PortfolioId == portfolioId && t.Counterparty == counterparty).Take(5_000).ToListAsync(ct);

    public async Task<(IReadOnlyList<BankTransaction> Items, int Total, decimal SumIn, decimal SumOut)> QueryAsync(
        Guid portfolioId, TransactionFilter f, int offset, int limit, CancellationToken ct)
    {
        var q = db.BankTransactions.AsNoTracking().Where(t => t.PortfolioId == portfolioId);
        if (f.AccountId is { } a) q = q.Where(t => t.AccountId == a);
        if (f.From is { } from) q = q.Where(t => t.PostedOn >= from);
        if (f.To is { } to) q = q.Where(t => t.PostedOn <= to);
        if (f.Category is { } c) q = q.Where(t => t.Category == c);
        if (f.Credits is { } credits) q = q.Where(t => t.IsCredit == credits);
        if (f.Text is { } text)
        {
            var like = "%" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal) + "%";
            q = q.Where(t => EF.Functions.Like(t.Narration, like, "\\") || EF.Functions.Like(t.Counterparty, like, "\\"));
        }

        var amounts = await q.Select(t => t.Amount).Take(100_000).ToListAsync(ct);
        var items = await q.OrderByDescending(t => t.PostedOn).ThenByDescending(t => t.Id).Skip(offset).Take(limit).ToListAsync(ct);
        return (items, amounts.Count, amounts.Where(x => x > 0).Sum(), -amounts.Where(x => x < 0).Sum());
    }

    public async Task<IReadOnlyList<BankTransaction>> GetFlowsAsync(Guid portfolioId, IReadOnlyCollection<Guid> accountIds, DateOnly? from,
        DateOnly? to, int cap, CancellationToken ct)
    {
        var ids = accountIds.ToList();
        var q = db.BankTransactions.AsNoTracking().Where(t => t.PortfolioId == portfolioId && ids.Contains(t.AccountId));
        if (from is { } f) q = q.Where(t => t.PostedOn >= f);
        if (to is { } t2) q = q.Where(t => t.PostedOn <= t2);

        // Newest rows win when the cap bites, then hand them back oldest first.
        var rows = await q.OrderByDescending(t => t.PostedOn).ThenByDescending(t => t.Id).Take(cap).ToListAsync(ct);
        rows.Reverse();
        return rows;
    }

    public async Task<IReadOnlyList<BankTransaction>> GetDividendsAsync(Guid portfolioId, CancellationToken ct) =>
        await db.BankTransactions.AsNoTracking()
            .Where(t => t.PortfolioId == portfolioId && t.IsCredit && t.Category == SpendCategory.Dividends
                && db.Accounts.Any(a => a.Id == t.AccountId && a.Currency == Currency.NGN))
            .OrderBy(t => t.PostedOn).ThenBy(t => t.Id).Take(5_000).ToListAsync(ct);

    public void Add(StatementImport import) => db.StatementImports.Add(import);

    public async Task<IReadOnlyList<StatementImport>> GetImportsAsync(Guid portfolioId, CancellationToken ct) =>
        await db.StatementImports.AsNoTracking().Where(i => i.PortfolioId == portfolioId).OrderBy(i => i.PeriodFrom).Take(2_000).ToListAsync(ct);

    public async Task<IReadOnlyList<CategoryRule>> GetRulesAsync(Guid portfolioId, CancellationToken ct) =>
        await db.CategoryRules.Where(r => r.PortfolioId == portfolioId).Take(1_000).ToListAsync(ct);

    public void Add(CategoryRule rule) => db.CategoryRules.Add(rule);

    public async Task<IReadOnlyList<Repayment>> GetRepaymentsAsync(Guid portfolioId, CancellationToken ct) =>
        await db.Repayments.Where(r => r.PortfolioId == portfolioId).Take(RepaymentService.Max).ToListAsync(ct);

    public void Add(Repayment repayment) => db.Repayments.Add(repayment);
    public void Remove(Repayment repayment) => db.Repayments.Remove(repayment);

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(ex);
        }
    }
}
