using System.Globalization;
using System.Text.RegularExpressions;
using FinanceOs.Application.Banking;
using UglyToad.PdfPig.Content;

namespace FinanceOs.Infrastructure.Statements;

/// <summary>
/// Any other bank's statement, read from its own column headings: a date, something out, something in and a running
/// balance. No bank-specific knowledge, so nothing here is taken on trust: the running balance decides each
/// amount's direction and <see cref="StatementVerifier"/> has the last word.
/// </summary>
internal static partial class TablePdfLayout
{
    private const decimal Tolerance = 0.01m;
    private const double FooterY = 30;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] DateFormats =
        ["dd-MMM-yyyy", "d-MMM-yyyy", "dd-MMM-yy", "d-MMM-yy", "dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "dd-MM-yyyy", "yyyy-MM-dd", "dd/MMM/yyyy", "dd.MM.yyyy"];

    private sealed record Columns(double Y, double Date, double Out, double In, double Balance, double? Reference);

    private sealed record Row(DateOnly PostedOn, DateOnly ValueOn, string Narration, decimal Out, decimal In, decimal? Balance);

    public static ParsedStatement Parse(List<List<PdfLine>> pages)
    {
        Columns? columns = null;
        var rows = new List<Row>();
        foreach (var page in pages)
        {
            var here = Header(page);
            columns = here ?? columns; // later pages often drop the headings
            if (columns is null) continue;
            rows.AddRange(Rows(page, columns, here?.Y ?? double.MaxValue));
        }

        if (columns is null) throw new StatementFormatException("No table with a date, debit, credit and balance was found in this PDF.");
        var all = pages.SelectMany(p => p).ToList();

        // A row that only carries a balance is "brought forward": the opening balance, not a movement.
        var forward = rows.Count > 0 && rows[0] is { Out: 0, In: 0, Balance: { } brought } ? brought : (decimal?)null;
        rows = rows.Where(r => r.Out != 0 || r.In != 0).ToList();
        if (rows.Count == 0) throw new StatementFormatException("No transactions were found in this PDF.");

        var firstRow = rows[0];
        var opening = Labelled(all, "Opening Balance") ?? forward
            ?? (firstRow.Balance is { } b ? b - firstRow.In + firstRow.Out : throw new StatementFormatException("No opening balance was found."));
        rows = InOrder(rows, opening);
        var lines = new List<ParsedLine>();
        var running = opening;
        foreach (var r in rows)
        {
            var (debit, credit) = (r.Out, r.In);
            if (r.Balance is { } bal)
            {
                var delta = bal - running;
                if (Math.Abs(delta - (credit - debit)) > Tolerance && Math.Abs(delta + (credit - debit)) <= Tolerance) (debit, credit) = (credit, debit);
                running = bal;
            }
            else
            {
                running += credit - debit;
            }

            var narration = Narration.Clean(r.Narration);
            lines.Add(new ParsedLine(r.PostedOn, r.ValueOn, narration, Narration.Counterparty(narration), debit, credit, r.Balance));
        }

        var closing = Labelled(all, "Closing Balance") ?? Labelled(all, "Ending Balance") ?? running;
        // Access has printed a closing balance that disagrees with its own totals. When the opening balance and both
        // totals agree with every line read, the last line is right and the printed closing is not.
        if (closing != running && TotalsAgree(all, opening, lines.Sum(l => l.Debit), lines.Sum(l => l.Credit))) closing = running;
        var (from, to) = PeriodOf(all) ?? (lines.Min(l => l.PostedOn), lines.Max(l => l.PostedOn));
        if (lines.Any(l => l.PostedOn < from || l.PostedOn > to)) (from, to) = (lines.Min(l => l.PostedOn), lines.Max(l => l.PostedOn));
        return new ParsedStatement("PDF", string.Empty, MaskOf(all), CurrencyOf(all), from, to, opening, closing, null, null, lines);
    }

    /// <summary>
    /// Some banks print one day's lines out of order, a fee above the transfer it belongs to. Where the next line doesn't
    /// follow from the balance, one from the same day that does goes first. When none does, the printed order stands
    /// and the verifier reports it.
    /// </summary>
    private static List<Row> InOrder(List<Row> rows, decimal opening)
    {
        var left = new List<Row>(rows);
        var sorted = new List<Row>(rows.Count);
        var running = opening;
        while (left.Count > 0)
        {
            var i = left.FindIndex(r => r.PostedOn != left[0].PostedOn || Follows(r, running));
            if (i < 0 || left[i].PostedOn != left[0].PostedOn) i = 0;
            var next = left[i];
            left.RemoveAt(i);
            sorted.Add(next);
            running = next.Balance ?? running + next.In - next.Out;
        }

        return sorted;
    }

    private static bool Follows(Row r, decimal running) =>
        r.Balance is { } b && Math.Abs(Math.Abs(b - running) - Math.Abs(r.In - r.Out)) <= Tolerance;

    // ------------------------------------------------------------------ table

    private static Columns? Header(List<PdfLine> page)
    {
        for (var i = 0; i < page.Count; i++)
        {
            var near = page.Where(l => Math.Abs(l.Y - page[i].Y) <= 14).SelectMany(l => l.Words).ToList(); // headings may wrap onto a second line
            var line = page[i].Words;
            var debit = line.FirstOrDefault(w => OutWord().IsMatch(w.Text));
            var credit = line.FirstOrDefault(w => InWord().IsMatch(w.Text));
            var balance = near.LastOrDefault(w => w.Text.StartsWith("Balance", StringComparison.OrdinalIgnoreCase));
            var date = near.Where(w => w.Text.StartsWith("Date", StringComparison.OrdinalIgnoreCase)).MinBy(w => w.BoundingBox.Left);
            if (debit is null || credit is null || balance is null || date is null) continue;
            var reference = line.FirstOrDefault(w => w.Text.StartsWith("Ref", StringComparison.OrdinalIgnoreCase))?.BoundingBox.Left;
            return new Columns(page[i].Y, date.BoundingBox.Left, debit.BoundingBox.Right, credit.BoundingBox.Right, balance.BoundingBox.Right, reference);
        }

        return null;
    }

    private static IEnumerable<Row> Rows(List<PdfLine> page, Columns c, double top)
    {
        var body = page.Where(l => l.Y < top - 2 && l.Y > FooterY).ToList();
        var anchors = body.Where(l => l.Words.Any(w => Math.Abs(w.BoundingBox.Left - c.Date) <= 45 && TryDate(w.Text, out _))).ToList();
        if (anchors.Count == 0) yield break;
        var gap = anchors.Zip(anchors.Skip(1), (a, b) => a.Y - b.Y).DefaultIfEmpty(24).Max();
        var parts = anchors.ToDictionary(a => a, _ => new List<Word>());
        for (var i = 0; i < body.Count; i++)
        {
            var home = Home(body, anchors, i);
            if (Math.Abs(home.Y - body[i].Y) <= gap) parts[home].AddRange(body[i].Words);
        }

        var left = Math.Min(c.Out, c.In) - 70; // amounts are right-aligned under their heading, never far left of it
        foreach (var anchor in anchors)
        {
            var dates = anchor.Words.Where(w => TryDate(w.Text, out _)).ToList();
            TryDate(dates[0].Text, out var posted);
            var value = dates.Count > 1 && TryDate(dates[1].Text, out var v) ? v : posted;
            decimal debit = 0, credit = 0;
            decimal? balance = null;
            var text = new List<string>();
            foreach (var w in parts[anchor])
            {
                if (dates.Contains(w)) continue;
                var figure = w.Text.TrimStart('₦', '$');
                if (w.BoundingBox.Left < left || !Amount().IsMatch(figure))
                {
                    if (c.Reference is { } r && Math.Abs(w.BoundingBox.Left - r) <= 6) continue; // the bank's own reference, a column of its own
                    if (!Reference().IsMatch(w.Text) && w.Text != "-") text.Add(w.Text);
                    continue;
                }

                var amount = Money(figure);
                var x = w.BoundingBox.Right;
                var (dOut, dIn, dBal) = (Math.Abs(x - c.Out), Math.Abs(x - c.In), Math.Abs(x - c.Balance));
                if (dBal <= dOut && dBal <= dIn) balance = amount;
                else if (dOut <= dIn) debit += Math.Abs(amount);
                else credit += Math.Abs(amount);
            }

            yield return new Row(posted, value, string.Join(' ', text), debit, credit, balance);
        }
    }

    /// <summary>
    /// The row a wrapped line belongs to. Lines of one row sit closer together than rows do, so follow the smaller
    /// gaps, up or down, to a dated line. Where the spacing is even, the nearest dated line wins.
    /// </summary>
    private static PdfLine Home(List<PdfLine> body, List<PdfLine> anchors, int i)
    {
        var up = Reach(-1);
        var down = Reach(1);
        if (up.Row is null || down.Row is null) return (up.Row ?? down.Row)!;
        if (Math.Abs(up.Widest - down.Widest) > 1) return up.Widest < down.Widest ? up.Row : down.Row;
        return up.Row.Y - body[i].Y <= body[i].Y - down.Row.Y ? up.Row : down.Row;

        (PdfLine? Row, double Widest) Reach(int step)
        {
            var widest = 0d;
            for (var j = i; j >= 0 && j < body.Count; j += step)
            {
                if (j != i) widest = Math.Max(widest, Math.Abs(body[j].Y - body[j - step].Y));
                if (anchors.Contains(body[j])) return (body[j], widest);
            }

            return (null, 0);
        }
    }

    // ------------------------------------------------------------------ summary

    /// <summary>The bank's own summary line: opening, everything out and everything in, next to each other.</summary>
    private static bool TotalsAgree(List<PdfLine> lines, decimal opening, decimal debits, decimal credits) => lines.Any(l =>
    {
        var figures = l.Words.Where(w => Amount().IsMatch(w.Text)).Select(w => Money(w.Text)).ToList();
        var at = figures.IndexOf(opening);
        return at >= 0 && at + 2 < figures.Count && figures[at + 1] == debits && figures[at + 2] == credits;
    });

    private static decimal? Labelled(List<PdfLine> lines, string label)
    {
        // The label can also be a heading in a summary table, with no figure after it.
        foreach (var line in lines.Where(l => l.Text.Contains(label, StringComparison.OrdinalIgnoreCase)))
        {
            var after = line.Text[(line.Text.IndexOf(label, StringComparison.OrdinalIgnoreCase) + label.Length)..];
            var amount = after.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim(':', '₦', '$')).FirstOrDefault(t => Amount().IsMatch(t));
            if (amount is not null) return Money(amount);
        }

        return null;
    }

    private static (DateOnly From, DateOnly To)? PeriodOf(List<PdfLine> lines)
    {
        foreach (var l in lines.Where(l => PeriodWord().IsMatch(l.Text) || DateToDate().IsMatch(l.Text)))
        {
            var written = LongDate().Matches(l.Text).Select(m => DateOnly.TryParseExact($"{m.Groups["d"].Value} {m.Groups["m"].Value} {m.Groups["y"].Value}",
                "d MMMM yyyy", Inv, DateTimeStyles.None, out var d) ? d : (DateOnly?)null).OfType<DateOnly>().Take(2).ToList();
            if (written.Count == 2 && written[0] <= written[1]) return (written[0], written[1]);
            var dates = l.Words.Select(w => TryDate(w.Text.Trim('(', ')', ','), out var d) ? d : (DateOnly?)null).OfType<DateOnly>().Take(2).ToList();
            if (dates.Count == 2 && dates[0] <= dates[1]) return (dates[0], dates[1]);
        }

        return null;
    }

    /// <summary>The last four digits of the account number, whether or not the bank masked it. The rest is dropped here.</summary>
    private static string MaskOf(List<PdfLine> lines)
    {
        var m = lines.Select(l => AccountNumber().Match(l.Text)).FirstOrDefault(m => m.Success);
        if (m is null) return string.Empty;
        var raw = m.Groups["n"].Value;
        return raw.Length <= 4 ? raw : $"xxxxxx{raw[^4..]}";
    }

    private static string CurrencyOf(List<PdfLine> lines)
    {
        var line = lines.Select(l => CurrencyWord().Match(l.Text)).FirstOrDefault(m => m.Success);
        return line is null ? string.Empty : line.Groups["c"].Value.ToUpperInvariant() is "USD" ? "USD" : "NGN";
    }

    private static bool TryDate(string s, out DateOnly d) => DateOnly.TryParseExact(s, DateFormats, Inv, DateTimeStyles.None, out d);

    private static decimal Money(string s) => decimal.Parse(s.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Number, Inv);

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const int TimeoutMs = 1000;

    [GeneratedRegex(@"^(?:Debits?|Withdrawals?)\b", Opts, TimeoutMs)] private static partial Regex OutWord();
    [GeneratedRegex(@"^(?:Credits?|Lodge?ments?|Deposits?)\b", Opts, TimeoutMs)] private static partial Regex InWord();
    [GeneratedRegex(@"^-?\d{1,3}(?:,\d{3})*\.\d{2}$|^-?\d+\.\d{2}$", Opts, TimeoutMs)] private static partial Regex Amount();
    [GeneratedRegex(@"^\d{7,}$", Opts, TimeoutMs)] private static partial Regex Reference();
    [GeneratedRegex(@"\b(?:Period|From|Between)\b", Opts, TimeoutMs)] private static partial Regex PeriodWord();
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2} to \d{4}-\d{2}-\d{2}$", Opts, TimeoutMs)] private static partial Regex DateToDate();
    [GeneratedRegex(@"\b(?<m>[A-Z]{3,9}) (?<d>\d{1,2})(?:ST|ND|RD|TH)?, (?<y>\d{4})\b", Opts, TimeoutMs)] private static partial Regex LongDate();
    [GeneratedRegex(@"\b(?:Account|A/C)\s*(?:No\.?|Number)\s*:?\s*(?<n>[\dxX*]{6,20})\b", Opts, TimeoutMs)] private static partial Regex AccountNumber();
    [GeneratedRegex(@"\bCurrency\s*:?\s*(?<c>NGN|USD|NAIRA)\b", Opts, TimeoutMs)] private static partial Regex CurrencyWord();
}
