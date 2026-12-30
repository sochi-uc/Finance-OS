using FinanceOs.Domain.Banking;

namespace FinanceOs.Application.Banking;

/// <summary>
/// Persistence for accounts and their history. Shares the unit of work with <see cref="IPortfolioStore"/>,
/// so an import, its activity entry and the account balance commit together or not at all.
/// Every read is scoped to a portfolio already resolved from the signed-in owner (OWASP A01).
/// </summary>
public interface IBankingStore
{
    Task<IReadOnlyList<Account>> GetAccountsAsync(Guid portfolioId, CancellationToken ct);
    Task<Account?> GetAccountAsync(Guid portfolioId, Guid accountId, CancellationToken ct);
    void Add(Account account);
    void Remove(Account account);

    Task<IReadOnlyDictionary<Guid, AccountStats>> GetAccountStatsAsync(Guid portfolioId, CancellationToken ct);

    /// <summary>Tracked rows of one account in a date window, oldest first.</summary>
    Task<IReadOnlyList<BankTransaction>> GetRowsAsync(Guid accountId, DateOnly from, DateOnly to, CancellationToken ct);
    void AddRange(IEnumerable<BankTransaction> transactions);
    void RemoveRange(IEnumerable<BankTransaction> transactions);

    Task<BankTransaction?> GetTransactionAsync(Guid portfolioId, long id, CancellationToken ct);
    /// <summary>Tracked rows (for re-categorisation), bounded by <paramref name="cap"/>.</summary>
    Task<IReadOnlyList<BankTransaction>> GetForUpdateAsync(Guid portfolioId, int cap, CancellationToken ct);

    Task<IReadOnlyList<BankTransaction>> GetByCounterpartyAsync(Guid portfolioId, string counterparty, CancellationToken ct);

    /// <summary>Filtered, newest first, one page. Also returns the total count and sums for the whole filter.</summary>
    Task<(IReadOnlyList<BankTransaction> Items, int Total, decimal SumIn, decimal SumOut)> QueryAsync(
        Guid portfolioId, TransactionFilter filter, int offset, int limit, CancellationToken ct);

    /// <summary>Read-only rows for analysis, oldest first. Bounded by <paramref name="cap"/>.</summary>
    Task<IReadOnlyList<BankTransaction>> GetFlowsAsync(Guid portfolioId, IReadOnlyCollection<Guid> accountIds, DateOnly? from, DateOnly? to,
        int cap, CancellationToken ct);

    /// <summary>Read-only: every credit filed under dividends on the owner's naira accounts.</summary>
    Task<IReadOnlyList<BankTransaction>> GetDividendsAsync(Guid portfolioId, CancellationToken ct);

    void Add(StatementImport import);
    Task<IReadOnlyList<StatementImport>> GetImportsAsync(Guid portfolioId, CancellationToken ct);

    Task<IReadOnlyList<CategoryRule>> GetRulesAsync(Guid portfolioId, CancellationToken ct);
    void Add(CategoryRule rule);

    /// <summary>Tracked, every one the owner has.</summary>
    Task<IReadOnlyList<Repayment>> GetRepaymentsAsync(Guid portfolioId, CancellationToken ct);
    void Add(Repayment repayment);
    void Remove(Repayment repayment);

    Task SaveChangesAsync(CancellationToken ct);
}

public sealed record AccountStats(int Count, DateOnly? FirstOn, DateOnly? LastOn);

public sealed record TransactionFilter(
    Guid? AccountId, DateOnly? From, DateOnly? To, SpendCategory? Category, bool? Credits, string? Text);
