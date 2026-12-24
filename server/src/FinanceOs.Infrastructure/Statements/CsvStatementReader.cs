using System.Globalization;
using System.Text;
using FinanceOs.Application.Banking;

namespace FinanceOs.Infrastructure.Statements;

/// <summary>
/// Reads a CSV export from any bank or wallet (Access, OPay, Kuda and others offer one). Columns are found
/// by header name: a date, a description, and either debit and credit columns or one signed amount column.
/// A balance column is optional; without it the statement cannot be checked line by line.
/// </summary>
internal sealed class CsvStatementReader : IStatementReader
{
    private const int MaxRows = 20_000;
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "dd-MMM-yyyy", "d-MMM-yyyy", "dd MMM yyyy", "d MMM yyyy",
        "dd-MMM-yy", "yyyy/MM/dd", "dd.MM.yyyy", "yyyy-MM-dd HH:mm:ss", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "MMM d, yyyy",
    ];

    public string Name => "CSV";

    public bool CanRead(string fileName, ReadOnlySpan<byte> head) =>
        fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && !head.StartsWith("%PDF"u8);

    public ParsedStatement Read(ReadOnlyMemory<byte> content, string? password, CancellationToken ct)
    {
        var text = Encoding.UTF8.GetString(content.Span).TrimStart('﻿');
        var rows = Parse(text).ToList();
        var headerIdx = rows.FindIndex(r => Find(r, "date") >= 0 && (Find(r, "amount") >= 0 || Find(r, "debit") >= 0 || Find(r, "credit") >= 0));
        if (headerIdx < 0) throw new StatementFormatException("No header row with a date and an amount column was found.");
        var h = rows[headerIdx];
        var cDate = Find(h, "trans date", "transaction date", "posted", "date");
        var cValue = Find(h, "value date");
        var cDesc = Find(h, "narration", "description", "details", "remarks", "memo", "particulars", "reference");
        var cDebit = Find(h, "debit", "withdrawal", "money out", "paid out", "dr");
        var cCredit = Find(h, "credit", "deposit", "money in", "paid in", "cr");
        var cAmount = Find(h, "amount");
        var cBalance = Find(h, "balance");
        if (cDebit < 0 && cCredit < 0 && cAmount < 0) throw new StatementFormatException("No amount, debit or credit column was found.");

        var lines = new List<ParsedLine>();
        foreach (var r in rows.Skip(headerIdx + 1))
        {
            ct.ThrowIfCancellationRequested();
            if (lines.Count >= MaxRows) throw new StatementFormatException($"CSV files are limited to {MaxRows:N0} rows.");
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            if (!TryDate(Cell(r, cDate), out var posted)) continue; // totals and footer rows
            var value = TryDate(Cell(r, cValue), out var v) ? v : posted;
            decimal debit = 0, credit = 0;
            if (cDebit >= 0 || cCredit >= 0)
            {
                debit = Math.Abs(Num(Cell(r, cDebit)) ?? 0);
                credit = Math.Abs(Num(Cell(r, cCredit)) ?? 0);
            }

            if (debit == 0 && credit == 0 && Num(Cell(r, cAmount)) is { } amt)
            {
                if (amt < 0) debit = -amt;
                else credit = amt;
            }

            if (debit == 0 && credit == 0) continue;
            var narration = Narration.Clean(Cell(r, cDesc));
            lines.Add(new ParsedLine(posted, value, narration, Narration.Counterparty(narration), debit, credit, Num(Cell(r, cBalance))));
        }

        if (lines.Count == 0) throw new StatementFormatException("No transactions were found in the CSV.");

        // Many exports list newest first; statements are processed oldest first.
        if (lines[0].PostedOn > lines[^1].PostedOn) lines.Reverse();
        var first = lines[0];
        var opening = first.Balance is { } b ? b - first.Signed : 0;
        var closing = lines[^1].Balance ?? opening + lines.Sum(l => l.Signed);
        return new ParsedStatement("CSV", string.Empty, string.Empty, string.Empty, lines.Min(l => l.PostedOn), lines.Max(l => l.PostedOn),
            opening, closing, null, null, lines);
    }

    private static int Find(List<string> header, params string[] names)
    {
        foreach (var name in names)
        {
            var i = header.FindIndex(c => Norm(c) == name);
            if (i >= 0) return i;
        }

        foreach (var name in names.Where(n => n.Length > 2))
        {
            var i = header.FindIndex(c => Norm(c).Contains(name, StringComparison.Ordinal));
            if (i >= 0) return i;
        }

        return -1;
    }

    private static string Norm(string s) => s.Trim().Trim('(', ')').ToLowerInvariant().Replace("(₦)", "", StringComparison.Ordinal).Replace("(ngn)", "", StringComparison.Ordinal).Trim();

    private static string Cell(List<string> r, int i) => i >= 0 && i < r.Count ? r[i].Trim() : string.Empty;

    private static bool TryDate(string s, out DateOnly d)
    {
        d = default;
        if (s.Length == 0) return false;
        if (DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt))
        {
            d = DateOnly.FromDateTime(dt);
            return true;
        }

        return false;
    }

    private static decimal? Num(string s)
    {
        if (s.Length == 0 || s == "-") return null;
        var neg = s.StartsWith('(') && s.EndsWith(')');
        var clean = new string(s.Where(c => char.IsAsciiDigit(c) || c is '.' or '-').ToArray());
        if (!decimal.TryParse(clean, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v)) return null;
        return neg ? -Math.Abs(v) : v;
    }

    /// <summary>RFC 4180: quoted fields, doubled quotes, commas and newlines inside quotes.</summary>
    private static IEnumerable<List<string>> Parse(string text)
    {
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    quoted = true;
                    break;
                case ',':
                    row.Add(cell.ToString());
                    cell.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(cell.ToString());
                    cell.Clear();
                    yield return row;
                    row = [];
                    break;
                default:
                    cell.Append(c);
                    break;
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            yield return row;
        }
    }
}
