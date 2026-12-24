using System.Globalization;
using System.Text.RegularExpressions;

namespace FinanceOs.Infrastructure.Statements;

/// <summary>
/// Cleans Nigerian bank narrations and pulls out who the money went to or came from. Banks pad narrations
/// with session references; those carry no meaning for the owner and are dropped here.
/// </summary>
internal static partial class Narration
{
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const int TimeoutMs = 1000; // safety net on 600-character inputs; see Categoriser
    private static readonly TextInfo Title = CultureInfo.InvariantCulture.TextInfo;

    /// <summary>Removes long reference numbers and stray separators, and collapses whitespace.</summary>
    public static string Clean(string raw)
    {
        // Bounded input keeps every regex below linear-time and inside its timeout, whatever a file contains.
        if (raw.Length > MaxInput) raw = raw[..MaxInput];
        var s = LongDigits().Replace(raw, " ");
        s = SlashDigits().Replace(s, string.Empty);
        s = Spaces().Replace(s, " ").Trim(' ', '/', '-');
        return s;
    }

    private const int MaxInput = 600;

    public static string Counterparty(string narration)
    {
        if (narration.Length > MaxInput) narration = narration[..MaxInput];
        var reversal = Reversal().Match(narration);
        if (reversal.Success) narration = narration[reversal.Length..]; // "REV/MOB/UTO/NAME/..." names the original payee
        if (Known(narration) is { } known) return known;

        var card = CardPurchase().Match(narration);
        if (card.Success) return Merchant(card.Groups["rest"].Value, online: card.Groups["kind"].Value.Equals("WEB", StringComparison.OrdinalIgnoreCase));
        var agent = PosTransfer().Match(narration);
        if (agent.Success) return Merchant(agent.Groups["rest"].Value, online: false);
        if (TopUp().IsMatch(narration)) return "Mobile top-up";

        foreach (var pattern in Patterns)
        {
            var m = pattern.Match(narration);
            if (m.Success) return Tidy(m.Groups["cp"].Value);
        }

        if (Stamp().IsMatch(narration)) return "Stamp duty";
        if (Sms().IsMatch(narration)) return "SMS alerts";
        var first = narration.Split('/', 2)[0];
        return Tidy(first);
    }

    private static readonly Regex[] Patterns =
    [
        MobUto(), Tnf(), TrfFrom(), Ussd(), TransferFrom(), TransferTo(), Dividend(), Nip(),
    ];

    /// <summary>Lines that carry no person's name, only a kind of entry; a plain label reads better than the code.</summary>
    private static string? Known(string n)
    {
        if (InterestPaid().IsMatch(n)) return "Interest";
        if (Withholding().IsMatch(n)) return "Withholding tax";
        if (CardMaintenance().IsMatch(n)) return "Card maintenance";
        if (CardCheck().IsMatch(n)) return "Card check";
        if (BareTransfer().IsMatch(n)) return "Bank transfer";
        return null;
    }

    /// <summary>
    /// Card purchases print a terminal id, the merchant, then address or location noise:
    /// "POS Pur @ 4KX7Q912-T GREEN LEAF CU OT 305", "Web Pur @ -DLO*Streamly P7731 Lagos N".
    /// Keeps the merchant; falls back to a generic label when the terminal printed no name.
    /// </summary>
    private static string Merchant(string rest, bool online)
    {
        var s = StripTerminal(rest.Trim().TrimStart('-').Trim());
        if (online)
        {
            var star = s.IndexOf('*', StringComparison.Ordinal);
            if (star > 0) s = star <= 4 ? s[(star + 1)..] : s[..star];
            s = s.Split('/', 2)[0];
        }

        var words = new List<string>();
        foreach (var w in s.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var bare = w.Trim(',', '.', ';');
            if (Address().IsMatch(bare)) break;                                  // "PLOT 9", "KM 10": address from here on
            if (online && bare.Any(char.IsAsciiDigit) && words.Count > 0) break; // "Streamly P7731 Lagos N"
            if (bare.All(char.IsAsciiDigit) || Junk().IsMatch(bare)) continue;  // bare numbers, terminal ids, NULL
            if (words.Count == 0 && bare.Length == 1) continue;                  // the "T" after some terminal ids
            words.Add(bare);
        }

        while (words.Count > 1 && words[^1].Length <= 2) words.RemoveAt(words.Count - 1); // country or branch codes
        // "LA LA", "OG OG": the terminal printed only a place code twice; that's not a merchant.
        if (words.Count > 0 && words[0].Length <= 3 && words.All(w => w.Equals(words[0], StringComparison.OrdinalIgnoreCase))) words.Clear();
        var name = Tidy(string.Join(' ', words));
        return name.Length >= 2 ? name : online ? "Online payment" : "Card payment";
    }

    private static string StripTerminal(string s)
    {
        // "5091KQWE-LA LA" → "LA LA"; "3TEXKQ7B-118 3TEXKQ7B 118" → "118 3TEXKQ7B 118"
        var m = TerminalPrefix().Match(s);
        return m.Success ? s[m.Length..] : s;
    }

    private static string Tidy(string raw)
    {
        var s = GluedDigits().Replace(raw, " ");  // "ROE8000000001": a phone number stuck to a name
        s = TerminalId().Replace(s, " ");
        s = TrailingStub().Replace(s, string.Empty);
        s = Spaces().Replace(s, " ").Trim(' ', '/', '-', '@', ':');
        if (s.Length > 60) s = s[..60].TrimEnd();
        return s.Any(char.IsLower) ? s : Title.ToTitleCase(s.ToLowerInvariant());
    }

    [GeneratedRegex(@"\b\d{9,}\b", Opts, TimeoutMs)] private static partial Regex LongDigits();
    [GeneratedRegex(@"/\s*\d{6,}", Opts, TimeoutMs)] private static partial Regex SlashDigits();
    [GeneratedRegex(@"\s+", Opts, TimeoutMs)] private static partial Regex Spaces();
    [GeneratedRegex(@"^MOB\d?/UT[OU]/(?:From\s+)?(?<cp>[^/]+)", Opts, TimeoutMs)] private static partial Regex MobUto();
    [GeneratedRegex(@"^TRF.{0,40}?FRM\s+(?<cp>.+?)(?:\s+TO\b.*)?$", Opts, TimeoutMs)] private static partial Regex TrfFrom();
    [GeneratedRegex(@"^USSD/From\s+(?<cp>.+?)\s+To\b", Opts, TimeoutMs)] private static partial Regex Ussd();
    [GeneratedRegex(@"^REV/", Opts, TimeoutMs)] private static partial Regex Reversal();
    [GeneratedRegex(@"^Interest\s+Paid\b", Opts, TimeoutMs)] private static partial Regex InterestPaid();
    [GeneratedRegex(@"^WHT\b", Opts, TimeoutMs)] private static partial Regex Withholding();
    [GeneratedRegex(@"^CARD\s+MAINT", Opts, TimeoutMs)] private static partial Regex CardMaintenance();
    [GeneratedRegex(@"^MasterCard\s+New\s+test|^Visa\s+(?:New\s+)?test", Opts, TimeoutMs)] private static partial Regex CardCheck();
    [GeneratedRegex(@"^(?:\d+:\s*TRANSFER$|AT\d+TRF|TNF-\s*/)", Opts, TimeoutMs)] private static partial Regex BareTransfer();
    [GeneratedRegex(@"(?<=[A-Z])\d{7,}", Opts, TimeoutMs)] private static partial Regex GluedDigits();
    [GeneratedRegex(@"^TNF-(?<cp>[^/]+)", Opts, TimeoutMs)] private static partial Regex Tnf();
    [GeneratedRegex(@"^Transfer from\s+(?<cp>.+)$", Opts, TimeoutMs)] private static partial Regex TransferFrom();
    [GeneratedRegex(@"^Transfer to\s+(?<cp>.+)$", Opts, TimeoutMs)] private static partial Regex TransferTo();
    [GeneratedRegex(@"/(?<cp>[A-Z][A-Z .&]+?)\s+(?:INTERIM|FINAL)?\s*DIV", Opts, TimeoutMs)] private static partial Regex Dividend();
    [GeneratedRegex(@"^NIP(?:/|\s)+(?:[A-Z]{2,6}/)?(?<cp>[^/]+)", Opts, TimeoutMs)] private static partial Regex Nip();
    [GeneratedRegex(@"^(?<kind>POS|WEB)\s+(?:Pur|PYMT)\s*@?\s*(?<rest>.*)$", Opts, TimeoutMs)] private static partial Regex CardPurchase();
    [GeneratedRegex(@"^POS\s+Trf\s*@?\s*(?<rest>.+)$", Opts, TimeoutMs)] private static partial Regex PosTransfer();
    [GeneratedRegex(@"^MOB\s*TOP\s*-?UP\b", Opts, TimeoutMs)] private static partial Regex TopUp();
    [GeneratedRegex(@"^(?=[A-Z0-9]*\d)[A-Z0-9]{6,9}-\s*", Opts, TimeoutMs)] private static partial Regex TerminalPrefix();
    [GeneratedRegex(@"^(?:PLOT|KM\d*|NO\.?|SUITE|BLOCK|ROAD|RD|STREET|ST)$", Opts, TimeoutMs)] private static partial Regex Address();
    [GeneratedRegex(@"^(?:NULL|N/?A|(?=[A-Z0-9]*\d[A-Z0-9]*\d)(?=[A-Z0-9]*[A-Z])[A-Z0-9]{5,}|\d+[A-Z]{1,3}|-+)$", Opts, TimeoutMs)] private static partial Regex Junk();
    [GeneratedRegex(@"STAMP\s*DUTY", Opts, TimeoutMs)] private static partial Regex Stamp();
    [GeneratedRegex(@"\bSMS\b", Opts, TimeoutMs)] private static partial Regex Sms();

    // POS terminal ids look like "60444KLM-" or "3TEXKQ7B-118": letters and digits fused together.
    [GeneratedRegex(@"(?<!\S)(?=[A-Z0-9]*\d)(?=[A-Z0-9]*[A-Z])[A-Z0-9]+-[A-Z0-9]*(?!\S)|(?<!\S)\d{3,}(?!\S)", Opts, TimeoutMs)] private static partial Regex TerminalId();

    // Single-character leftovers at the end of a wrapped POS narration ("... CAFE1 G").
    [GeneratedRegex(@"(\s+[A-Z0-9])+$", RegexOptions.CultureInvariant, TimeoutMs)] private static partial Regex TrailingStub();
}
