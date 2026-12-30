using FinanceOs.Domain.Banking;

namespace FinanceOs.Application.Banking;

/// <summary>
/// A broker's emails say how much moved but not what is left, so the balance is worked out: the last statement that
/// adds up, plus every emailed movement since.
/// </summary>
public static class BrokerBalance
{
    /// <param name="stored">Rows already saved.</param>
    /// <param name="fresh">Emailed movements about to be saved.</param>
    public static void Settle(Account account, IEnumerable<StatementImport> imports, IReadOnlyList<BankTransaction> stored,
        IReadOnlyList<BankTransaction> fresh)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(stored);
        var emailed = stored.Concat(fresh).Where(r => r.FromAlert).ToList();
        if (imports.Where(i => i.Verified).MaxBy(i => i.PeriodTo) is { } last)
        {
            // An emailed row dated on the statement's last day is only still here if the statement doesn't list it.
            var since = emailed.Where(r => r.PostedOn >= last.PeriodTo).ToList();
            account.SetBalance(last.Closing + since.Sum(r => r.Amount), since.Select(r => r.PostedOn).Append(last.PeriodTo).Max());
            return;
        }

        // No statement yet: build on the balance typed in, which already includes everything up to its own day
        // unless that day was itself reached by email.
        var asOf = account.BalanceAsOf;
        var byEmail = stored.Any(r => r.FromAlert && r.PostedOn == asOf);
        var add = fresh.Where(r => asOf is null || r.PostedOn > asOf || (byEmail && r.PostedOn == asOf)).ToList();
        if (add.Count > 0) account.SetBalance(account.Balance + add.Sum(r => r.Amount), add.Max(r => r.PostedOn));
    }
}
