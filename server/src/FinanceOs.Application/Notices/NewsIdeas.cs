using System.Globalization;
using System.Text.RegularExpressions;
using FinanceOs.Application.Markets;

namespace FinanceOs.Application.Notices;

/// <param name="Good">Whether the news helps the companies named, or hurts them.</param>
/// <param name="Mixed">Headlines point both ways.</param>
public sealed record Idea(
    string Key, string Title, string Why, bool Good, bool Mixed, IReadOnlyList<TrackedName> Stocks, IReadOnlyList<NewsItem> Evidence, int Score);

/// <summary>
/// Turns headlines into things worth reading up on. Plain rules: a subject, which way it is moving, and the kind of
/// company that touches. It ranks by how many publishers say so, whether the owner has a stake, and how fresh it is.
/// It never says what a share will do, because no headline can.
/// </summary>
public static partial class NewsIdeas
{
    private static readonly TimeSpan Window = TimeSpan.FromDays(5);
    private static readonly char[] ClauseEnds = [':', ';', '?', '|'];

    private sealed record Side(string Title, string Why, bool Good, TrackedName[] Stocks);

    private sealed record Theme(string Key, Regex Subject, Regex? Context, Side Up, Side Down);

    private static readonly TrackedName Aradel = new("ARADEL", "Aradel"), Seplat = new("SEPLAT", "Seplat"), Oando = new("OANDO", "Oando"),
        Zenith = new("ZENITHBANK", "Zenith Bank"), Gtco = new("GTCO", "GTCO"), Stanbic = new("STANBIC", "Stanbic IBTC"),
        MayBaker = new("MAYBAKER", "May & Baker"), BuaFoods = new("BUAFOODS", "BUA Foods"), Nestle = new("NESTLE", "Nestle Nigeria"),
        Berger = new("JBERGER", "Julius Berger"), Dangcem = new("DANGCEM", "Dangote Cement"), BuaCement = new("BUACEMENT", "BUA Cement"),
        Presco = new("PRESCO", "Presco"), Okomu = new("OKOMUOIL", "Okomu Oil"), Exchange = new("NGXGROUP", "NGX Group"),
        Mtn = new("MTNN", "MTN Nigeria"), Airtel = new("AIRTELAFRI", "Airtel Africa");

    private static readonly Theme[] Themes =
    [
        new("oil", Oil(), null,
            new("Oil prices are up", "These companies sell crude, so each barrel brings in more.", true, [Aradel, Seplat, Oando]),
            new("Oil prices are down", "These companies sell crude, so each barrel brings in less.", false, [Aradel, Seplat, Oando])),
        new("naira", Naira(), null,
            new("The naira is getting stronger", "These companies buy raw materials from abroad, which now cost them less.", true, [MayBaker, BuaFoods, Nestle]),
            new("The naira is getting weaker", "These companies are paid in dollars or at dollar prices, which now turn into more naira.", true, [Seplat, Aradel])),
        new("rates", CentralBank(), Rates(),
            new("Nigerian interest rates are going up", "Banks can earn more on what they lend and on Treasury bills.", true, [Zenith, Stanbic, Gtco]),
            new("Nigerian interest rates are coming down", "Treasury bills pay less, which can send more money into shares. The exchange earns from that trading.", true, [Exchange])),
        new("cement", Cement(), null,
            new("Cement prices or demand are up", "These companies make cement.", true, [Dangcem, BuaCement]),
            new("Cement prices or demand are down", "These companies make cement.", false, [Dangcem, BuaCement])),
        new("building", Building(), null,
            new("More money is going into roads and buildings", "Big contracts go to builders and cement makers.", true, [Berger, Dangcem]),
            new("Less money is going into roads and buildings", "Builders and cement makers depend on big contracts.", false, [Berger, Dangcem])),
        new("palm", Palm(), null,
            new("Palm oil prices are up", "These companies grow and sell palm oil.", true, [Presco, Okomu]),
            new("Palm oil prices are down", "These companies grow and sell palm oil.", false, [Presco, Okomu])),
        new("tariff", Tariff(), null,
            new("Call and data prices are going up", "Networks earn more from each customer.", true, [Mtn, Airtel]),
            new("Call and data prices are coming down", "Networks earn less from each customer.", false, [Mtn, Airtel])),
    ];

    /// <param name="listed">Whether a ticker trades in Lagos today; an idea never names one that doesn't.</param>
    public static IReadOnlyList<Idea> Rank(IReadOnlyList<NewsItem> news, IReadOnlyList<TrackedName> held, IReadOnlyList<TrackedName> watched,
        Func<string, bool> listed, DateTimeOffset now, int take = 4)
    {
        ArgumentNullException.ThrowIfNull(news);
        var fresh = news.Where(n => now - n.PublishedAt <= Window).OrderByDescending(n => n.PublishedAt).ToList();
        var mine = held.Select(h => h.Ticker).ToHashSet(StringComparer.Ordinal);
        var follow = watched.Select(w => w.Ticker).ToHashSet(StringComparer.Ordinal);
        var ideas = Themes.Select(t => FromTheme(t, fresh)).OfType<Idea>()
            .Concat(held.Concat(watched).DistinctBy(c => c.Ticker).Select(c => FromCompany(c, fresh)).OfType<Idea>())
            .Concat(held.Concat(watched).DistinctBy(c => c.Ticker).Select(c => FromDividend(c, fresh)).OfType<Idea>());

        return ideas.Select(i =>
            {
                var stocks = i.Stocks.Where(s => mine.Contains(s.Ticker) || follow.Contains(s.Ticker) || listed(s.Ticker))
                    .OrderBy(s => mine.Contains(s.Ticker) ? 0 : follow.Contains(s.Ticker) ? 1 : 2).ToList();
                var stake = stocks.Any(s => mine.Contains(s.Ticker)) ? 25 : stocks.Any(s => follow.Contains(s.Ticker)) ? 12 : 0;
                var age = now - i.Evidence[0].PublishedAt;
                return i with
                {
                    Stocks = stocks, Evidence = i.Evidence.DistinctBy(e => e.Source).Take(3).ToList(),
                    Score = 10 * Math.Min(4, i.Evidence.Select(e => e.Source).Distinct().Count()) + stake + (age.TotalDays <= 1 ? 8 : age.TotalDays <= 3 ? 4 : 0),
                };
            })
            // Bad news is only worth a notice about something the owner has or follows.
            .Where(i => i.Stocks.Count > 0 && (i.Good || i.Mixed || i.Stocks.Any(s => mine.Contains(s.Ticker) || follow.Contains(s.Ticker))))
            .OrderByDescending(i => i.Score).ThenBy(i => i.Key, StringComparer.Ordinal).Take(take).ToList();
    }

    private static Idea? FromTheme(Theme t, List<NewsItem> news)
    {
        var said = news.Where(n => t.Context is null || t.Context.IsMatch(n.Title)).Select(n => (Item: n, Way: Direction(n.Title, t.Subject)))
            .Where(x => x.Way != 0).ToList();
        var up = said.Count(x => x.Way > 0);
        var most = Math.Max(up, said.Count - up);
        if (said.Count == 0 || most * 3 < said.Count * 2) return null; // publishers disagree: that isn't a direction
        var way = up == most ? 1 : -1;
        var side = way > 0 ? t.Up : t.Down;
        return new Idea($"{t.Key}:{(way > 0 ? "up" : "down")}", side.Title, side.Why, side.Good, false, side.Stocks,
            said.Where(x => x.Way == way).Select(x => x.Item).ToList(), 0);
    }

    private static Idea? FromCompany(TrackedName c, List<NewsItem> news)
    {
        var said = news.Where(n => NameMatcher.Matches(n.Title, c)).Select(n => (Item: n, Ways: Results().Matches(n.Title)
            .Select(m => Direction(n.Title, m.Index, m.Length)).Where(w => w != 0).ToList())).Where(x => x.Ways.Count > 0).ToList();
        if (said.Count == 0) return null;
        var ways = said.SelectMany(x => x.Ways).ToList();
        var mixed = ways.Any(w => w > 0) && ways.Any(w => w < 0);
        var good = !mixed && ways[0] > 0;
        var name = NameMatcher.Clean(c.Name);
        return new Idea($"results:{c.Ticker}:{(mixed ? "mixed" : good ? "up" : "down")}", $"{name} has new results",
            mixed ? "The headlines point both ways, so read the figures before you decide anything."
            : good ? "The headlines say sales or profit grew. Check whether the share price has already moved."
            : "The headlines say sales or profit fell. Find out whether that is a one-off.",
            good, mixed, [c], said.Select(x => x.Item).ToList(), 0);
    }

    private static Idea? FromDividend(TrackedName c, List<NewsItem> news)
    {
        var said = news.Where(n => NameMatcher.Matches(n.Title, c) && Declares().IsMatch(n.Title)).ToList();
        return said.Count == 0 ? null : new Idea($"dividend:{c.Ticker}", $"{NameMatcher.Clean(c.Name)} is talking about a dividend",
            "You only get it if you own the shares by the qualification date, so look that date up.", true, false, [c], said, 0);
    }

    // ------------------------------------------------------------------ which way it is moving

    private static int Direction(string title, Regex subject) => subject.Match(title) is { Success: true } m ? Direction(title, m.Index, m.Length) : 0;

    /// <summary>The first word of movement after the subject and inside the same clause; failing that, the nearest one just before it.</summary>
    internal static int Direction(string title, int at, int length)
    {
        var end = title.IndexOfAny(ClauseEnds, at + length);
        var after = title[at..Math.Min(end < 0 ? title.Length : end, Math.Min(title.Length, at + length + 45))];
        if (Moves().Match(after) is { Success: true } next) return Way(next);
        var start = Math.Max(0, at - 14); // "higher oil prices", "weak naira", "cut profit"
        var cut = title.LastIndexOfAny(ClauseEnds, at > 0 ? at - 1 : 0);
        start = Math.Max(start, cut + 1);
        return Moves().Matches(title[start..at]) is { Count: > 0 } before ? Way(before[^1]) : 0;
    }

    private static int Way(Match m) => m.Groups["up"].Success ? 1 : -1;

    /// <summary>The week a notice belongs to: the same story next week is worth saying again.</summary>
    public static string Week(DateTimeOffset now) =>
        string.Create(CultureInfo.InvariantCulture, $"{ISOWeek.GetYear(now.UtcDateTime)}-W{ISOWeek.GetWeekOfYear(now.UtcDateTime):00}");

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"\b(?:(?<up>ris(?:e|es|ing)|rose|climb(?:s|ed|ing)?|jump(?:s|ed|ing)?|surg(?:e|es|ed|ing)|gain(?:s|ed|ing)?|soar(?:s|ed|ing)?|rall(?:y|ies|ied|ying)|up|higher|highs?|strengthen(?:s|ed|ing)?|strong(?:er)?|appreciat(?:e|es|ed|ing)|hik(?:e|es|ed|ing)|rais(?:e|es|ed|ing)|increas(?:e|es|ed|ing)|grow(?:s|ing|n)?|grew|rebound(?:s|ed)?|boost(?:s|ed)?)|(?<down>fall(?:s|en|ing)?|fell|drop(?:s|ped|ping)?|slump(?:s|ed)?|slip(?:s|ped)?|slid(?:e|es|ing)?|declin(?:e|es|ed|ing)|down|lower|lows?|weak(?:er|en|ens|ened|ening)?|depreciat(?:e|es|ed|ing)|cut(?:s|ting)?|plung(?:e|es|ed|ing)|tumbl(?:e|es|ed|ing)|eas(?:e|es|ed|ing)|crash(?:es|ed)?|los(?:e|es|ing)|lost|sink(?:s|ing)?|sank|reduc(?:e|es|ed|ing)))\b", Opts, 1000)]
    private static partial Regex Moves();

    [GeneratedRegex(@"\b(?:crude(?:\s+oil)?|brent|(?<!palm\s)oil\s+(?:prices?|futures))\b", Opts, 1000)] private static partial Regex Oil();
    [GeneratedRegex(@"\bnaira\b", Opts, 1000)] private static partial Regex Naira();
    [GeneratedRegex(@"\b(?:CBN|MPC|MPR)\b", Opts, 1000)] private static partial Regex CentralBank();
    [GeneratedRegex(@"\bMPR\b|\b(?:interest|policy|lending|benchmark|key)\s+rates?\b|\b(?:hikes?|cuts?|raises?|lowers?)\s+rates?\b|\brate\s+(?:hike|cut)", Opts, 1000)] private static partial Regex Rates();
    [GeneratedRegex(@"\bcement\s+(?:prices?|demand|sales)\b", Opts, 1000)] private static partial Regex Cement();
    [GeneratedRegex(@"\b(?:infrastructure|road|construction)\s+(?:spending|budget|funding)\b", Opts, 1000)] private static partial Regex Building();
    [GeneratedRegex(@"\bpalm\s+oil\s+prices?\b", Opts, 1000)] private static partial Regex Palm();
    [GeneratedRegex(@"\b(?:telecoms?|call|data)\s+(?:tariffs?|prices?)\b", Opts, 1000)] private static partial Regex Tariff();
    [GeneratedRegex(@"\b(?:profits?|revenues?|earnings)(?:\s+(?:before|after)\s+tax)?\b", Opts, 1000)] private static partial Regex Results();
    [GeneratedRegex(@"\b(?:propos|declar|approv|announc|recommend|pays?\b|paid\b)\w*.*\bdividends?\b", Opts, 1000)] private static partial Regex Declares();
}
