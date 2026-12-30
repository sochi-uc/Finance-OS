using System.Globalization;
using System.Text.RegularExpressions;
using FinanceOs.Application.Markets;
using FinanceOs.Domain.Banking;

namespace FinanceOs.Application.Banking;

/// <param name="Months">The last twelve calendar months, oldest first, empty ones included.</param>
/// <param name="Years">Every year with a payment, newest first.</param>
/// <param name="Payments">Newest first.</param>
public sealed record DividendsDto(
    decimal ThisMonth, decimal ThisYear, decimal AllTime, IReadOnlyList<DividendMonthDto> Months, IReadOnlyList<DividendYearDto> Years,
    IReadOnlyList<DividendPayerDto> Payers, IReadOnlyList<DividendDto> Payments);

public sealed record DividendMonthDto(string Month, decimal Amount);

public sealed record DividendYearDto(int Year, decimal Amount, int Count);

public sealed record DividendPayerDto(string Name, string? Ticker, decimal Amount, int Count);

public sealed record DividendDto(DateOnly On, string Name, string? Ticker, decimal Amount);

/// <summary>
/// Dividends that really arrived, read from the bank's own credits. That is after withholding tax, and counts each one
/// once: a registrar's email about the same payment is never added on top.
/// </summary>
public static partial class DividendBook
{
    public static bool IsDividend(BankTransaction t)
    {
        ArgumentNullException.ThrowIfNull(t);
        return t.Amount > 0 && t.Category == SpendCategory.Dividends && (!Interest().IsMatch(t.Narration) || Dividend().IsMatch(t.Narration));
    }

    public static decimal InMonth(IEnumerable<BankTransaction> rows, DateOnly today) =>
        rows.Where(r => IsDividend(r) && r.PostedOn.Year == today.Year && r.PostedOn.Month == today.Month).Sum(r => r.Amount);

    public static DividendsDto Read(IEnumerable<BankTransaction> rows, IReadOnlyList<TrackedName> names, DateOnly today)
    {
        var paid = rows.Where(IsDividend).OrderByDescending(r => r.PostedOn).ThenByDescending(r => r.Id).Select(r =>
        {
            var (name, ticker) = Payer(r, names);
            return new DividendDto(r.PostedOn, name, ticker, r.Amount);
        }).ToList();
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
        return new DividendsDto(
            paid.Where(d => d.On.Year == today.Year && d.On.Month == today.Month).Sum(d => d.Amount),
            paid.Where(d => d.On.Year == today.Year).Sum(d => d.Amount),
            paid.Sum(d => d.Amount),
            Enumerable.Range(0, 12).Select(first.AddMonths).Select(m => new DividendMonthDto(
                m.ToString("yyyy-MM", CultureInfo.InvariantCulture), paid.Where(d => d.On.Year == m.Year && d.On.Month == m.Month).Sum(d => d.Amount))).ToList(),
            paid.GroupBy(d => d.On.Year).Select(g => new DividendYearDto(g.Key, g.Sum(d => d.Amount), g.Count())).OrderByDescending(y => y.Year).ToList(),
            paid.GroupBy(d => (d.Name, d.Ticker)).Select(g => new DividendPayerDto(g.Key.Name, g.Key.Ticker, g.Sum(d => d.Amount), g.Count()))
                .OrderByDescending(p => p.Amount).ToList(),
            paid.Take(200).ToList());
    }

    /// <summary>The company, when the bank's text names one the owner holds or watches; otherwise whatever stands before "DIV".</summary>
    private static (string Name, string? Ticker) Payer(BankTransaction t, IReadOnlyList<TrackedName> names)
    {
        if (names.FirstOrDefault(n => NameMatcher.Matches(t.Narration, n)) is { } known) return (NameMatcher.Clean(known.Name), known.Ticker);
        var m = Before().Match(t.Narration);
        var raw = m.Success ? m.Groups["who"].Value : t.Counterparty;
        var words = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (words.Length == 0 ? "Dividend" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(words.ToLowerInvariant()), null);
    }

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"\bINTEREST\b|\bINT\.?\s*PAID", Opts, 1000)] private static partial Regex Interest();
    [GeneratedRegex(@"\bDIV(?:IDEND)?S?\b", Opts, 1000)] private static partial Regex Dividend();
    [GeneratedRegex(@"^(?:NFT\s+|NIP\s+)?(?:[^/]*/)?(?<who>[^/]+?)\s+(?:INTERIM\s+|FINAL\s+)?DIV(?:IDEND)?\b", Opts, 1000)] private static partial Regex Before();
}
