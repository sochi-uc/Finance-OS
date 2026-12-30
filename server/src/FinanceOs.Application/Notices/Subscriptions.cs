using System.Text.RegularExpressions;
using FinanceOs.Domain.Banking;

namespace FinanceOs.Application.Notices;

/// <param name="Amount">What the latest charge came to: a dollar price moves with the exchange rate.</param>
public sealed record Upcoming(string Key, string Name, decimal Amount, DateOnly LastOn, DateOnly NextOn, Guid AccountId);

/// <summary>
/// Monthly payments that will come round again, worked out from when the bank last charged them. The same service is
/// printed differently from month to month ("SPOTIFY_FABXOQ", "DME*Spotify"), so the well-known ones go by name.
/// </summary>
public static partial class Subscriptions
{
    private const int LateDays = 10; // after this it was cancelled, or paid another way

    private static readonly (string Key, string Name, Regex Is)[] Known =
    [
        ("claude", "Claude", Claude()), ("chatgpt", "ChatGPT", ChatGpt()), ("spotify", "Spotify", Spotify()), ("ticktick", "TickTick", TickTick()),
        ("netflix", "Netflix", Netflix()), ("youtube", "YouTube", YouTube()), ("icloud", "iCloud", ICloud()), ("canva", "Canva", Canva()),
        ("github", "GitHub", GitHub()), ("dstv", "DStv", Dstv()), ("tiktok", "TikTok", TikTok()),
    ];

    public static IReadOnlyList<Upcoming> Next(IReadOnlyList<BankTransaction> rows, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var found = new List<Upcoming>();
        foreach (var g in rows.Where(r => r.Amount < 0 && r.Category is not SpendCategory.Self and not SpendCategory.Fees and not SpendCategory.Investing)
                     .Select(r => (Row: r, Who: Name(r))).Where(x => x.Who is not null).GroupBy(x => x.Who!.Value))
        {
            var charges = g.Select(x => x.Row).OrderBy(r => r.PostedOn).ThenBy(r => r.Id).ToList();
            var last = charges[^1];
            // Two charges a month apart make a monthly payment; one could be a single purchase.
            if (!charges.Any(r => last.PostedOn.DayNumber - r.PostedOn.DayNumber is >= 26 and <= 35)) continue;
            var next = last.PostedOn.AddMonths(1);
            if (next.AddDays(LateDays) < today) continue;
            found.Add(new Upcoming(g.Key.Key, g.Key.Name, -last.Amount, last.PostedOn, next, last.AccountId));
        }

        return found.OrderBy(u => u.NextOn).ToList();
    }

    private static (string Key, string Name)? Name(BankTransaction r)
    {
        var text = $"{r.Narration} {r.Counterparty}";
        foreach (var k in Known)
        {
            if (k.Is.IsMatch(text)) return (k.Key, k.Name);
        }

        if (r.Category != SpendCategory.Bills) return null;
        var key = Categoriser.Key(r.Counterparty);
        return key.Length < 3 ? null : (key.ToLowerInvariant().Replace(' ', '-'), r.Counterparty);
    }

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"ANTHROPIC|\bCLAUDE\b", Opts, 1000)] private static partial Regex Claude();
    [GeneratedRegex(@"OPENAI|CHATGPT", Opts, 1000)] private static partial Regex ChatGpt();
    [GeneratedRegex(@"SPOTIF", Opts, 1000)] private static partial Regex Spotify();
    [GeneratedRegex(@"TICK\s?TICK", Opts, 1000)] private static partial Regex TickTick();
    [GeneratedRegex(@"NETFLIX", Opts, 1000)] private static partial Regex Netflix();
    [GeneratedRegex(@"YOUTUBE", Opts, 1000)] private static partial Regex YouTube();
    [GeneratedRegex(@"ICLOUD", Opts, 1000)] private static partial Regex ICloud();
    [GeneratedRegex(@"\bCANVA\b", Opts, 1000)] private static partial Regex Canva();
    [GeneratedRegex(@"\bGITHUB\b", Opts, 1000)] private static partial Regex GitHub();
    [GeneratedRegex(@"\bDSTV\b", Opts, 1000)] private static partial Regex Dstv();
    [GeneratedRegex(@"TIK\s?TOK", Opts, 1000)] private static partial Regex TikTok();
}
