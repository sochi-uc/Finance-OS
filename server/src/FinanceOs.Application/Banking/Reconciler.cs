using System.Globalization;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Banking;

/// <summary>
/// Answers "can I trust these numbers?": compares the cash Finance OS holds against the real accounts,
/// finds months with no statement, and walks each account's running balance to find missing transactions.
/// </summary>
public static class Reconciler
{
    private const decimal Tolerance = 0.01m;
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    public static ReconcileDto Build(Portfolio portfolio, IReadOnlyList<Account> accounts, IReadOnlyList<StatementImport> imports,
        IReadOnlyList<BankTransaction> rows)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(imports);
        ArgumentNullException.ThrowIfNull(rows);

        var names = accounts.ToDictionary(a => a.Id, a => a.Name);
        var health = accounts.Select(a => Health(a, imports.Where(i => i.AccountId == a.Id).ToList(), rows.Where(r => r.AccountId == a.Id).ToList()))
            .ToList();

        var ngnAccounts = accounts.Where(a => a.Currency == Currency.NGN && a.Kind != AccountKind.Card).ToList();
        var usdAccounts = accounts.Where(a => a.Currency == Currency.USD && a.Kind != AccountKind.Card).ToList();
        var ngn = new CashCheckDto(portfolio.NgnCash, ngnAccounts.Sum(a => a.Balance), ngnAccounts.Sum(a => a.Balance) - portfolio.NgnCash, ngnAccounts.Count);
        var usd = new CashCheckDto(portfolio.UsdCash, usdAccounts.Sum(a => a.Balance), usdAccounts.Sum(a => a.Balance) - portfolio.UsdCash, usdAccounts.Count);

        var checks = new List<CheckDto>();
        if (accounts.Count == 0)
        {
            checks.Add(new CheckDto("warn", "No accounts yet", "Add your bank accounts and wallets so Finance OS can check its cash against them."));
        }
        else
        {
            checks.Add(CashCheck("Naira cash", ngn, "₦"));
            if (usd.Accounts > 0 || usd.InFinanceOs != 0) checks.Add(CashCheck("Dollar cash", usd, "$"));

            var unverified = imports.Count(i => !i.Verified);
            checks.Add(imports.Count == 0
                ? new CheckDto("warn", "No statements imported", "Import a statement to check every transaction against the bank's own totals.")
                : unverified == 0
                    ? new CheckDto("ok", "Statements add up", $"All {imports.Count} imported statement{(imports.Count == 1 ? "" : "s")} match the bank's printed totals line by line.")
                    : new CheckDto("fail", "Statements with mismatches", $"{unverified} of {imports.Count} statements did not add up. Open them below to see which lines."));

            var missing = health.Where(h => h.MissingMonths.Count > 0).ToList();
            checks.Add(missing.Count == 0
                ? new CheckDto("ok", "No missing months", "Every month between your first and latest statement is covered.")
                : new CheckDto("warn", "Missing statements",
                    string.Join(" ", missing.Select(h => $"{h.Name}: {string.Join(", ", h.MissingMonths.Select(MonthLabel))}."))));

            var breaks = health.Sum(h => h.ChainBreaks.Count);
            checks.Add(breaks == 0
                ? new CheckDto("ok", "Running balance is unbroken", "Each transaction moves the balance by exactly its amount.")
                : new CheckDto("warn", "Gaps in the running balance",
                    $"{breaks} place{(breaks == 1 ? "" : "s")} where the balance jumps without a matching transaction, usually a missing statement."));

            var loose = rows.Count(r => r.FromAlert && imports.Any(i => i.Verified && i.AccountId == r.AccountId
                && i.PeriodFrom <= r.PostedOn && i.PeriodTo.AddDays(-StatementMatcher.Days) > r.PostedOn));
            if (loose > 0)
            {
                checks.Add(new CheckDto("warn", "Alerts not on a statement",
                    $"{loose} transaction{(loose == 1 ? "" : "s")} came from an alert email, but the statement for that period doesn't list {(loose == 1 ? "it" : "them")}. Often a payment the bank reversed."));
            }

            var stale = accounts.Where(a => a.BalanceAsOf is { } d && d < DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-45)).ToList();
            if (stale.Count > 0)
            {
                checks.Add(new CheckDto("warn", "Old balances",
                    string.Join(" ", stale.Select(a => $"{a.Name} was last updated {a.BalanceAsOf!.Value.ToString("d MMM yyyy", En)}."))));
            }
        }

        var importDtos = imports.OrderByDescending(i => i.PeriodTo).ThenByDescending(i => i.At).Take(60)
            .Select(i => new ImportDto(i.Id, i.AccountId, names.GetValueOrDefault(i.AccountId, ""), i.At, i.Source, i.PeriodFrom, i.PeriodTo,
                i.Added, i.Skipped, i.Verified, i.Issues))
            .ToList();
        return new ReconcileDto(health, ngn, usd, checks, importDtos);
    }

    private static CheckDto CashCheck(string label, CashCheckDto c, string sym)
    {
        if (c.Accounts == 0)
            return new CheckDto("warn", label, $"Finance OS holds {sym}{c.InFinanceOs:N2} but no {label.ToLowerInvariant()} account is set up to check it against.");
        if (Math.Abs(c.Difference) <= Tolerance)
            return new CheckDto("ok", $"{label} matches", $"Finance OS and your {c.Accounts} account{(c.Accounts == 1 ? "" : "s")} agree at {sym}{c.InAccounts:N2}.");
        return new CheckDto("fail", $"{label} is out by {sym}{Math.Abs(c.Difference):N2}",
            $"Finance OS holds {sym}{c.InFinanceOs:N2}; your accounts hold {sym}{c.InAccounts:N2}. Use the accounts' figure if your accounts are right.");
    }

    private static AccountHealthDto Health(Account a, List<StatementImport> imports, List<BankTransaction> rows)
    {
        DateOnly? from = imports.Count > 0 ? imports.Min(i => i.PeriodFrom) : rows.Count > 0 ? rows.Min(r => r.PostedOn) : null;
        DateOnly? to = imports.Count > 0 ? imports.Max(i => i.PeriodTo) : rows.Count > 0 ? rows.Max(r => r.PostedOn) : null;

        var missing = new List<string>();
        if (imports.Count > 0 && from is { } f && to is { } t)
        {
            for (var m = new DateOnly(f.Year, f.Month, 1); m <= t; m = m.AddMonths(1))
            {
                var end = m.AddMonths(1).AddDays(-1);
                if (!imports.Any(i => i.PeriodFrom <= end && i.PeriodTo >= m)) missing.Add(m.ToString("yyyy-MM", CultureInfo.InvariantCulture));
            }
        }

        var breaks = new List<ChainBreakDto>();
        decimal? prev = null;
        // Statement lines only: an alert can be missed, or arrive before the one ahead of it.
        foreach (var r in rows.Where(r => !r.FromAlert).OrderBy(r => r.PostedOn).ThenBy(r => r.Id))
        {
            if (r.Balance is not { } bal) continue;
            if (prev is { } p && Math.Abs(p + r.Amount - bal) > Tolerance && breaks.Count < 12)
                breaks.Add(new ChainBreakDto(r.PostedOn, p + r.Amount, bal));
            prev = bal;
        }

        return new AccountHealthDto(a.Id, a.Name, a.Institution, a.Currency.ToString(), a.Balance, a.BalanceAsOf, imports.Count,
            imports.Count(i => !i.Verified), from, to, missing, breaks);
    }

    private static string MonthLabel(string key) =>
        DateOnly.ParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("MMM yyyy", En);
}
