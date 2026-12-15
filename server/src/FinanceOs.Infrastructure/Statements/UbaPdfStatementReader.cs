using System.Globalization;
using System.Text.RegularExpressions;
using FinanceOs.Application.Banking;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Exceptions;

namespace FinanceOs.Infrastructure.Statements;

/// <summary>
/// Reads UBA e-statements (the monthly "My Bank Statement" PDF). Works from word positions rather than
/// text order: each row is anchored on its transaction date in the left column; narration words belong
/// to the nearest anchor; amounts are sorted into debit, credit and balance by where they end on the page.
/// The running balance then confirms each amount's direction.
/// </summary>
internal sealed partial class UbaPdfStatementReader : IStatementReader
{
    private const int MaxPages = 120;
    private const double LineTolerance = 2.5;
    private const decimal Tolerance = 0.01m;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string Name => "UBA PDF";

    public bool CanRead(string fileName, ReadOnlySpan<byte> head) => head.StartsWith("%PDF"u8);

    public ParsedStatement Read(ReadOnlyMemory<byte> content, string? password, CancellationToken ct)
    {
        PdfDocument doc;
        try
        {
            doc = PdfDocument.Open(content.ToArray(), new ParsingOptions { Password = password ?? string.Empty, UseLenientParsing = true });
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new StatementPasswordException(string.IsNullOrEmpty(password)
                ? "This statement is password-protected. Enter the password from the bank's email."
                : "That password didn't open the statement.");
        }
#pragma warning disable CA1031 // any parser failure on an uploaded file is a user-facing format error, never a 500
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            throw new StatementFormatException("This PDF couldn't be read.");
        }

        using (doc)
        {
            if (doc.NumberOfPages > MaxPages) throw new StatementFormatException($"Statements over {MaxPages} pages aren't supported.");
            var pages = new List<List<Line>>(doc.NumberOfPages);
            foreach (var page in doc.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                pages.Add(Lines(page.GetWords()));
            }

            return Parse(pages);
        }
    }

    // ------------------------------------------------------------------ layout

    private sealed record Line(double Y, List<Word> Words)
    {
        public string Text => string.Join(' ', Words.Select(w => w.Text));
    }

    private static List<Line> Lines(IEnumerable<Word> words)
    {
        var lines = new List<Line>();
        foreach (var w in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
        {
            var line = lines.Count > 0 && Math.Abs(lines[^1].Y - w.BoundingBox.Bottom) <= LineTolerance ? lines[^1] : null;
            if (line is null)
            {
                line = new Line(w.BoundingBox.Bottom, []);
                lines.Add(line);
            }

            line.Words.Add(w);
        }

        foreach (var l in lines) l.Words.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
        return lines;
    }

    // ------------------------------------------------------------------ parsing

    private static ParsedStatement Parse(List<List<Line>> pages)
    {
        if (pages.Count == 0) throw new StatementFormatException("The PDF has no pages.");
        var first = pages[0];
        var all = pages.SelectMany(p => p).ToList();

        var periodIdx = first.FindIndex(l => Period().IsMatch(l.Text));
        if (periodIdx < 0) throw new StatementFormatException("This doesn't look like a UBA statement: no statement period found.");
        var period = Period().Match(first[periodIdx].Text);
        var from = Date(period.Groups[1].Value);
        var to = Date(period.Groups[2].Value);
        var holder = periodIdx > 0 ? first[periodIdx - 1].Text.Trim() : string.Empty;

        var opening = Summary(first, "Opening Balance") ?? throw new StatementFormatException("No opening balance found on the first page.");
        var closing = Summary(first, "Closing Balance") ?? throw new StatementFormatException("No closing balance found on the first page.");
        var totalDebit = Summary(first, "Total Debit");
        var totalCredit = Summary(first, "Total Credit");
        var currency = first.FirstOrDefault(l => l.Text.Contains("Currency:", StringComparison.Ordinal))?.Words[^1].Text ?? string.Empty;
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)) currency = string.Empty;
        var mask = all.Select(l => Mask().Match(l.Text)).FirstOrDefault(m => m.Success)?.Value ?? string.Empty;

        var lines = new List<ParsedLine>();
        var running = opening;
        foreach (var page in pages)
        {
            foreach (var row in Rows(page))
            {
                if (row.Narration.StartsWith("Opening Balance", StringComparison.OrdinalIgnoreCase)) continue;
                var debit = row.Debit;
                var credit = row.Credit;
                if (row.Balance is { } bal)
                {
                    // The balance column is the ground truth for direction: fix an amount read into the wrong column.
                    var delta = bal - running;
                    if (Math.Abs(delta - (credit - debit)) > Tolerance && Math.Abs(delta + (credit - debit)) <= Tolerance)
                        (debit, credit) = (credit, debit);
                    running = bal;
                }
                else
                {
                    running += credit - debit;
                }

                var narration = Narration.Clean(row.Narration);
                lines.Add(new ParsedLine(row.PostedOn, row.ValueOn, narration, Narration.Counterparty(narration), debit, credit, row.Balance));
            }
        }

        return new ParsedStatement("UBA PDF", holder, mask, currency, from, to, opening, closing, totalDebit, totalCredit, lines);
    }

    private static decimal? Summary(List<Line> page, string label)
    {
        var line = page.FirstOrDefault(l => l.Text.Contains(label + ":", StringComparison.OrdinalIgnoreCase));
        var amount = line?.Words.Select(w => w.Text).LastOrDefault(t => Amount().IsMatch(t));
        return amount is null ? null : Money(amount);
    }

    private sealed record Row(DateOnly PostedOn, DateOnly ValueOn, string Narration, decimal Debit, decimal Credit, decimal? Balance);

    private static IEnumerable<Row> Rows(List<Line> page)
    {
        var header = page.FirstOrDefault(l => l.Words.Any(w => w.Text == "NARRATION") && l.Words.Any(w => w.Text == "BALANCE"));
        if (header is null) yield break;
        var creditCol = header.Words.FirstOrDefault(w => w.Text == "CREDIT");
        var balanceCol = header.Words.First(w => w.Text == "BALANCE");
        var debitCol = header.Words.FirstOrDefault(w => w.Text == "DEBIT");
        if (creditCol is null || debitCol is null) yield break;

        var creditSplit = (creditCol.BoundingBox.Left + creditCol.BoundingBox.Right) / 2;
        var balanceSplit = balanceCol.BoundingBox.Left;
        var amountMinX = debitCol.BoundingBox.Left - 40;
        var top = header.Y - 7; // skips the second header line ("DATE ... NO")
        const double bottom = 40; // page footer ("Bank Statement - n")

        var body = page.Where(l => l.Y < top && l.Y > bottom).ToList();
        var anchors = body.Where(l => l.Words.Count > 0 && l.Words[0].BoundingBox.Left < 60 && DateWord().IsMatch(l.Words[0].Text)).ToList();
        if (anchors.Count == 0) yield break;

        var buckets = anchors.ToDictionary(a => a, _ => new List<Word>());
        foreach (var line in body)
        {
            var nearest = anchors.MinBy(a => Math.Abs(a.Y - line.Y))!;
            foreach (var w in line.Words)
            {
                if (line == nearest && w.BoundingBox.Left < 140 && DateWord().IsMatch(w.Text)) continue; // the two date columns
                buckets[nearest].Add(w);
            }
        }

        foreach (var anchor in anchors)
        {
            var dates = anchor.Words.Where(w => w.BoundingBox.Left < 140 && DateWord().IsMatch(w.Text)).ToList();
            var posted = Date(dates[0].Text);
            var value = dates.Count > 1 ? Date(dates[1].Text) : posted;
            var words = buckets[anchor];

            decimal debit = 0, credit = 0;
            decimal? balance = null;
            var narration = new List<string>();
            foreach (var w in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
            {
                if (w.BoundingBox.Left >= amountMinX && Amount().IsMatch(w.Text))
                {
                    var v = Money(w.Text);
                    if (w.BoundingBox.Right > balanceSplit) balance = v;
                    else if (w.BoundingBox.Right < creditSplit) debit += v;
                    else credit += v;
                    continue;
                }

                if (RefToken().IsMatch(w.Text) || w.Text == "/") continue;
                narration.Add(w.Text);
            }

            yield return new Row(posted, value, string.Join(' ', narration), debit, credit, balance);
        }
    }

    private static DateOnly Date(string s) =>
        DateOnly.TryParseExact(s.Trim('(', ')'), "dd-MMM-yyyy", Inv, DateTimeStyles.None, out var d)
            ? d
            : throw new StatementFormatException($"Unreadable date '{s}'.");

    private static decimal Money(string s) => decimal.Parse(s.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Number, Inv);

    [GeneratedRegex(@"\((\d{2}-[A-Za-z]{3}-\d{4})\s*-\s*(\d{2}-[A-Za-z]{3}-\d{4})\)", RegexOptions.CultureInvariant, 50)]
    private static partial Regex Period();

    [GeneratedRegex(@"^\d{2}-[A-Za-z]{3}-\d{4}$", RegexOptions.CultureInvariant, 50)]
    private static partial Regex DateWord();

    [GeneratedRegex(@"^-?\d{1,3}(?:,\d{3})*\.\d{2}$", RegexOptions.CultureInvariant, 50)]
    private static partial Regex Amount();

    [GeneratedRegex(@"\b\d{2,4}[xX*]{3,}\d{1,4}\b", RegexOptions.CultureInvariant, 50)]
    private static partial Regex Mask();

    [GeneratedRegex(@"^\d{5,}$", RegexOptions.CultureInvariant, 50)]
    private static partial Regex RefToken();
}
