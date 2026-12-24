using System.Text.RegularExpressions;

namespace FinanceOs.Application.Markets;

/// <summary>
/// Decides whether a headline is about a company. Legal suffixes are dropped ("Aradel Holdings Plc" matches
/// "Aradel"), whole words only, so "UPDC" never matches inside another word.
/// </summary>
public static partial class NameMatcher
{
    [GeneratedRegex(@"[\s,]+(plc|holdings?|limited|ltd|inc|nigeria|corporation)\.?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Suffix();

    public static string Clean(string name)
    {
        var t = name.Trim().TrimEnd('.');
        while (true)
        {
            var next = Suffix().Replace(t, string.Empty).Trim();
            if (next.Length < 3 || next == t) return t;
            t = next;
        }
    }

    public static bool Matches(string text, TrackedName company)
    {
        var name = Clean(company.Name);
        if (name.Length >= 4 && ContainsWord(text, name, StringComparison.OrdinalIgnoreCase)) return true;
        // Short tickers are everyday words (TIP, UPS): they only count in capitals, and only from four letters up.
        return company.Ticker.Length switch
        {
            >= 5 => ContainsWord(text, company.Ticker, StringComparison.OrdinalIgnoreCase),
            4 => ContainsWord(text, company.Ticker, StringComparison.Ordinal),
            _ => false,
        };
    }

    private static bool ContainsWord(string text, string word, StringComparison how)
    {
        for (var i = text.IndexOf(word, how); i >= 0; i = text.IndexOf(word, i + 1, how))
        {
            var end = i + word.Length;
            if ((i == 0 || !char.IsLetterOrDigit(text[i - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]))) return true;
        }

        return false;
    }
}
