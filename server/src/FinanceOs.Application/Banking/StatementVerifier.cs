using System.Globalization;

namespace FinanceOs.Application.Banking;

/// <summary>
/// Checks a statement against itself before anything is saved: every line must move the running balance by
/// exactly its amount, and the lines must add up to the totals the bank printed. A clean statement proves
/// the reader understood the file; any mismatch is reported to the user instead of silently stored.
/// </summary>
public static class StatementVerifier
{
    private const decimal Tolerance = 0.01m;
    private const int MaxIssues = 20;
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    public static IReadOnlyList<string> Verify(ParsedStatement s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var issues = new List<string>();
        void Add(string issue)
        {
            if (issues.Count < MaxIssues) issues.Add(issue);
        }

        if (s.Lines.Count == 0 && Math.Abs(s.Opening - s.Closing) > Tolerance)
            Add($"The statement lists no transactions, but the balance moved from {M(s.Opening)} to {M(s.Closing)}.");

        var running = s.Opening;
        decimal debits = 0, credits = 0;
        foreach (var line in s.Lines)
        {
            if (line.Debit < 0 || line.Credit < 0 || (line.Debit > 0 && line.Credit > 0) || (line.Debit == 0 && line.Credit == 0))
                Add($"The line on {D(line.PostedOn)} ({Short(line.Narration)}) has an unreadable amount.");
            if (line.PostedOn < s.From || line.PostedOn > s.To)
                Add($"The line on {D(line.PostedOn)} falls outside the statement period.");

            debits += line.Debit;
            credits += line.Credit;
            running += line.Credit - line.Debit;
            if (line.Balance is { } printed)
            {
                if (Math.Abs(running - printed) > Tolerance)
                    Add($"On {D(line.PostedOn)} the balance should be {M(running)} but the statement shows {M(printed)}.");
                running = printed; // resynchronise so one bad line is reported once, not on every line after it
            }
        }

        if (s.TotalDebit is { } td && Math.Abs(td - debits) > Tolerance)
            Add($"Debits add up to {M(debits)}; the statement's total is {M(td)}.");
        if (s.TotalCredit is { } tc && Math.Abs(tc - credits) > Tolerance)
            Add($"Credits add up to {M(credits)}; the statement's total is {M(tc)}.");
        if (Math.Abs(s.Opening + credits - debits - s.Closing) > Tolerance)
            Add($"Opening {M(s.Opening)} plus credits minus debits is {M(s.Opening + credits - debits)}, not the closing {M(s.Closing)}.");

        return issues;
    }

    private static string M(decimal v) => v.ToString("N2", En);
    private static string D(DateOnly d) => d.ToString("d MMM yyyy", En);
    private static string Short(string s) => s.Length <= 40 ? s : s[..40] + "…";
}
