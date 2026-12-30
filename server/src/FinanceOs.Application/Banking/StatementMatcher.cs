using FinanceOs.Domain.Banking;

namespace FinanceOs.Application.Banking;

/// <summary>
/// A statement is the bank's final word. Alerts word the same movement differently and can land a day or two
/// away, so a new statement line is paired with what is already stored by amount, running balance and date.
/// Each stored row pairs with one line at most, so two genuine payments of the same size both survive.
/// </summary>
public static class StatementMatcher
{
    /// <summary>How far apart the bank's alert and its statement may date one movement.</summary>
    public const int Days = 3;

    /// <returns>
    /// Repeats: lines another statement already brought in, to be skipped. Confirmed: alert rows these lines
    /// replace; a category chosen by hand moves over to the new row. Replaced: each of those with its new line.
    /// </returns>
    public static (HashSet<BankTransaction> Repeats, List<BankTransaction> Confirmed, List<(BankTransaction Alert, BankTransaction Line)> Replaced) Match(
        IReadOnlyList<BankTransaction> lines, IEnumerable<BankTransaction> stored)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var pool = stored.ToList();
        var repeats = new HashSet<BankTransaction>();
        var confirmed = new List<BankTransaction>();
        var replaced = new List<(BankTransaction, BankTransaction)>();
        var open = new List<BankTransaction>(lines);

        // Same amount and same running balance first: that is the same movement. Then alerts that only agree on the amount.
        Pair((line, row) => row.Balance is { } b && b == line.Balance);
        Pair((_, row) => row.FromAlert);
        return (repeats, confirmed, replaced);

        void Pair(Func<BankTransaction, BankTransaction, bool> same)
        {
            foreach (var line in open.ToList())
            {
                var row = pool.Where(r => r.Amount == line.Amount && Gap(r, line) <= Days && same(line, r)).MinBy(r => Gap(r, line));
                if (row is null) continue;
                pool.Remove(row);
                open.Remove(line);
                if (!row.FromAlert)
                {
                    repeats.Add(line);
                    continue;
                }

                confirmed.Add(row);
                replaced.Add((row, line));
                if (row.CategorySource == CategorySource.Manual) line.Recategorise(row.Category, CategorySource.Manual);
            }
        }
    }

    public static int Gap(BankTransaction a, BankTransaction b) => Math.Abs(a.PostedOn.DayNumber - b.PostedOn.DayNumber);
}
