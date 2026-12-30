using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using FinanceOs.Application.Mail;
using FinanceOs.Domain.Banking;
using FinanceOs.Infrastructure.Statements;

namespace FinanceOs.Infrastructure.Mail;

/// <summary>
/// Turns bank alert emails into movements. Email is untrusted twice over: anyone can write to an inbox, and anyone
/// who sends the owner money chooses the narration. So the sender must pass Google's checks for the bank's own
/// domain, and labels are matched to the cell after them in order, which stops a narration from posing as a balance.
/// </summary>
internal sealed partial class BankMailReader : IBankMailReader
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ who sent it

    public bool IsGenuine(MailItem mail, BankMail bank, string from)
    {
        if (!MailAddress.TryCreate(mail.From, out var sender) || !sender.Address.Equals(from, StringComparison.OrdinalIgnoreCase)) return false;
        // Comments and quoted text can hold anything the sender likes; the verdicts are outside them.
        var parts = Quoted().Replace(mail.Authentication, " ").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts[0] != "mx.google.com") return false;
        return parts.Skip(1).Select(p => p.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Any(words => words[0] switch
        {
            "dmarc=pass" => words.Contains($"header.from={bank.Domain}", StringComparer.OrdinalIgnoreCase),
            "dkim=pass" => words.Contains($"header.i=@{bank.Domain}", StringComparer.OrdinalIgnoreCase)
                           || words.Contains($"header.d={bank.Domain}", StringComparer.OrdinalIgnoreCase),
            _ => false,
        });
    }

    // ------------------------------------------------------------------ what it says

    public ParsedAlert? ReadAlert(MailItem mail, MailBank bank)
    {
        var html = Hidden().Replace(mail.Html, " ");
        try
        {
            return bank switch
            {
                MailBank.Uba => Uba(Pairs(Cells(html), UbaLabels)),
                MailBank.Access => Access(mail.Subject, Pairs(Cells(html), AccessLabels)),
                MailBank.Opay => Opay(html),
                MailBank.Bamboo => Bamboo(html, mail.Id),
                _ => null,
            };
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static readonly string[] UbaLabels =
        ["Account Name", "Transaction Type", "Transaction Amount", "Transaction Currency", "Account Number", "Transaction Narration", "Transaction Remarks",
         "Date and Time", "Available Balance", "Cleared Balance"];

    private static ParsedAlert? Uba(Dictionary<string, string> v)
    {
        if (!v.TryGetValue("Transaction Type", out var type) || !v.TryGetValue("Date and Time", out var when)) return null;
        var remarks = v.GetValueOrDefault("Transaction Remarks", string.Empty);
        var raw = v.GetValueOrDefault("Transaction Narration", string.Empty);
        // A reversal undoes whatever it names. Only an undone transfer out is known to be money back; any other kind
        // could go either way, so it is left for the statement to settle.
        var credit = type.StartsWith("CREDIT", StringComparison.OrdinalIgnoreCase)
                     || (type.StartsWith("REVERSAL", StringComparison.OrdinalIgnoreCase) && raw.StartsWith("REV/MOB/", StringComparison.OrdinalIgnoreCase));
        if (!credit && !type.StartsWith("DEBIT", StringComparison.OrdinalIgnoreCase)) return null;
        if (remarks.Any(char.IsLetter) && !raw.Contains(remarks, StringComparison.OrdinalIgnoreCase)) raw = $"{raw}/{remarks}";
        var narration = Narration.Clean(raw);
        var on = Date(when, "dd-MMM-yyyy HH:mm", "dd-MMM-yyyy HH:mm:ss", "dd-MMM-yyyy");
        return new ParsedAlert(v.GetValueOrDefault("Account Number", string.Empty), v.GetValueOrDefault("Account Name", string.Empty),
            v.GetValueOrDefault("Transaction Currency", string.Empty), on, on, Signed(Money(v["Transaction Amount"]), credit), Balance(v), narration,
            Narration.Counterparty(narration), $"{when} {remarks}");
    }

    private static readonly string[] AccessLabels =
        ["A/C Number", "Account Name", "Description", "Reference Number", "Transaction Branch", "Transaction Date", "Value Date", "Available Balance"];

    private static ParsedAlert? Access(string subject, Dictionary<string, string> v)
    {
        var head = AccessSubject().Match(subject);
        if (!head.Success || !v.TryGetValue("Transaction Date", out var when)) return null;
        var holder = v.GetValueOrDefault("Account Name", string.Empty);
        var narration = Narration.Clean(v.GetValueOrDefault("Description", string.Empty));
        var between = Between().Match(narration);
        if (between.Success)
        {
            // "JANE ROE/MOB/UTO/ADA EXAMPLE": both ends are named, and the owner is one of them.
            var other = Categoriser.IsOwnName(between.Groups["b"].Value, [holder]) ? between.Groups["a"].Value : between.Groups["b"].Value;
            narration = $"MOB/UTO/{other.Trim()}";
        }

        var on = Date(when, "dd-MMM-yyyy");
        return new ParsedAlert(v.GetValueOrDefault("A/C Number", string.Empty), holder, head.Groups["ccy"].Value.ToUpperInvariant(), on,
            v.TryGetValue("Value Date", out var value) ? Date(value, "dd-MMM-yyyy") : on,
            Signed(Money(head.Groups["amount"].Value), head.Groups["kind"].Value.Equals("Credit", StringComparison.OrdinalIgnoreCase)), Balance(v), narration,
            Narration.Counterparty(narration), v.GetValueOrDefault("Reference Number", string.Empty));
    }

    private static readonly string[] OpayLabels = ["Name", "Bank", "Account Number", "Amount", "Transaction No.", "Transaction Date"];

    /// <summary>OPay only emails outgoing transfers. The account number in the message is the other person's, so it is never read out.</summary>
    private static ParsedAlert? Opay(string html)
    {
        var chunks = Chunks(html);
        var sentence = OpaySentence().Match(string.Join(' ', chunks));
        var v = Pairs(chunks, OpayLabels);
        if (!sentence.Success || !v.TryGetValue("Transaction Date", out var when)) return null;
        var name = v.GetValueOrDefault("Name", string.Empty);
        var to = Narration.Clean($"Transfer to {name}");
        var on = Date(Ordinal().Replace(when, "$1"), "MMM d, yyyy HH:mm:ss", "MMM d, yyyy HH:mm", "MMM d, yyyy");
        return new ParsedAlert(string.Empty, string.Empty, "NGN", on, on, -Money(sentence.Groups["amount"].Value), Money(sentence.Groups["balance"].Value),
            v.TryGetValue("Bank", out var bank) && bank.Length > 0 ? $"{to} · {bank}" : to, Narration.Counterparty(to), v.GetValueOrDefault("Transaction No.", when));
    }

    /// <summary>
    /// A finished deposit: "Amount deposited: ₦49,850.00", "Date: 27, December 2026 11:58 AM". It is what reached the
    /// wallet, after Bamboo's own fee, so it is less than what left the bank. No balance is given.
    /// </summary>
    private static ParsedAlert? Bamboo(string html, string reference)
    {
        var m = BambooDeposit().Match(string.Join(' ', Chunks(html)));
        if (!m.Success) return null;
        var on = Date(m.Groups["date"].Value, "d, MMMM yyyy");
        return new ParsedAlert(string.Empty, string.Empty, "NGN", on, on, Money(m.Groups["amount"].Value), null, "Deposit", "Deposit", reference);
    }

    // ------------------------------------------------------------------ layout

    /// <summary>
    /// Walks label, value, label, value. Whatever follows a label is its value even if it reads like another label,
    /// and the first of a kind wins.
    /// </summary>
    private static Dictionary<string, string> Pairs(List<string> cells, string[] labels)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i + 1 < cells.Count; i++)
        {
            var label = labels.FirstOrDefault(l => l.Equals(cells[i].TrimEnd(':', ' '), StringComparison.OrdinalIgnoreCase));
            if (label is null) continue;
            found.TryAdd(label, cells[++i]);
        }

        return found;
    }

    /// <summary>Text of every table cell that holds no other table, in order.</summary>
    private static List<string> Cells(string html)
    {
        var cells = new List<string>();
        StringBuilder? open = null;
        foreach (var (tag, text) in Tokens(html))
        {
            if (tag is "td" or "th") open = new StringBuilder(); // a cell inside a cell starts afresh: only the innermost counts
            else if (tag is "/td" or "/th")
            {
                if (open is not null) cells.Add(Tidy(open.ToString()));
                open = null;
            }
            else open?.Append(tag.Length == 0 ? text : " ");
        }

        return cells;
    }

    /// <summary>Every run of text between two tags, empties left out.</summary>
    private static List<string> Chunks(string html) => Tokens(html).Where(t => t.Tag.Length == 0).Select(t => Tidy(t.Text)).Where(t => t.Length > 0).ToList();

    private static IEnumerable<(string Tag, string Text)> Tokens(string html)
    {
        var i = 0;
        while (i < html.Length)
        {
            var lt = html.IndexOf('<', i);
            if (lt < 0) lt = html.Length;
            if (lt > i) yield return (string.Empty, html[i..lt]);
            if (lt == html.Length) yield break;
            var gt = html.IndexOf('>', lt);
            if (gt < 0) yield break;
            var end = lt + 1;
            while (end < gt && (char.IsAsciiLetterOrDigit(html[end]) || (end == lt + 1 && html[end] == '/'))) end++;
            var name = html[(lt + 1)..end].ToLowerInvariant();
            if (name.Length > 0) yield return (name, string.Empty);
            i = gt + 1;
        }
    }

    private static string Tidy(string raw)
    {
        var text = string.Join(' ', WebUtility.HtmlDecode(raw).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= 600 ? text : text[..600];
    }

    // ------------------------------------------------------------------ values

    private static decimal? Balance(Dictionary<string, string> v) => v.TryGetValue("Available Balance", out var b) && Amount().IsMatch(b) ? Money(b) : null;

    private static decimal Signed(decimal amount, bool credit) => credit ? amount : -amount;

    private static decimal Money(string raw)
    {
        var m = Amount().Match(raw);
        return m.Success ? decimal.Parse(m.Value.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Number, Inv) : throw new FormatException("No amount.");
    }

    private static DateOnly Date(string raw, params string[] formats) =>
        DateTime.TryParseExact(raw.Trim(), formats, Inv, DateTimeStyles.None, out var d) ? DateOnly.FromDateTime(d) : throw new FormatException("No date.");

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const int TimeoutMs = 1000;

    [GeneratedRegex(@"\([^()]*\)|""[^""]*""", Opts, TimeoutMs)] private static partial Regex Quoted();
    [GeneratedRegex(@"<!--.*?-->|<(style|script|head)\b.*?</\1\s*>", Opts | RegexOptions.Singleline, TimeoutMs)] private static partial Regex Hidden();
    [GeneratedRegex(@"-?\d{1,3}(?:,\d{3})+(?:\.\d{1,2})?|-?\d+(?:\.\d{1,2})?", Opts, TimeoutMs)] private static partial Regex Amount();
    [GeneratedRegex(@"\[(?<kind>Debit|Credit):\s*(?<amount>[\d,]+(?:\.\d{1,2})?)\s*(?<ccy>[A-Z]{3})\]", Opts, TimeoutMs)] private static partial Regex AccessSubject();
    [GeneratedRegex(@"^(?<a>[^/]+)/MOB\d?/UT[OU]/(?<b>[^/]+)", Opts, TimeoutMs)] private static partial Regex Between();
    [GeneratedRegex(@"transfer of\s*(?:₦|NGN|N)?\s*(?<amount>[\d,]+(?:\.\d{1,2})?)\s+is successful.{0,80}?available balance is\s*(?:₦|NGN|N)?\s*(?<balance>[\d,]+(?:\.\d{1,2})?)", Opts, TimeoutMs)]
    private static partial Regex OpaySentence();
    [GeneratedRegex(@"Amount deposited:\s*₦\s*(?<amount>[\d,]+(?:\.\d{1,2})?)\s+Date:\s*(?<date>\d{1,2}, [A-Z]+ \d{4})", Opts, TimeoutMs)]
    private static partial Regex BambooDeposit();
    [GeneratedRegex(@"\b(\d{1,2})(?:st|nd|rd|th)\b", Opts, TimeoutMs)] private static partial Regex Ordinal();
}
