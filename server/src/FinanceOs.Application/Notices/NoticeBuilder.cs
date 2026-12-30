using System.Globalization;
using FinanceOs.Application.Banking;
using FinanceOs.Application.Markets;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Notices;

/// <summary>Everything the notices are worked out from, already loaded.</summary>
/// <param name="Rows">Naira movements, broker accounts included, for at least the last five months.</param>
/// <param name="InvestPlan">What the budget sets aside to invest each month.</param>
/// <param name="Locked">Bank statements waiting for an account number or password.</param>
public sealed record NoticeFacts(
    DateTimeOffset Now, IReadOnlyList<Account> Accounts, IReadOnlyList<BankTransaction> Rows, decimal InvestPlan,
    IReadOnlyList<TrackedName> Held, IReadOnlyList<TrackedName> Watched, IReadOnlyList<NewsItem> News, Func<string, Quote?> Quote,
    bool MailLost, int Locked);

/// <summary>
/// Works out what the owner should know today. Pure: the same facts always give the same notices, so every rule can be
/// tested by hand. Rules of thumb name the book or guide they come from, and nothing is said without figures behind it.
/// </summary>
public static class NoticeBuilder
{
    private const int Now = 1, Worth = 2, Quiet = 3;
    private const decimal BigJump = 1.25m;
    private const decimal WorthSaying = 5_000m;

    private const string Clason = "George S. Clason, The Richest Man in Babylon";
    private const string Warren = "Elizabeth Warren and Amelia Warren Tyagi, All Your Worth (the 50/30/20 plan)";
    private const string Vanguard = "Vanguard, emergency fund guide";

    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    private static readonly (string Key, string Label, string? Hint)[] Order =
    [
        ("attention", "Needs fixing", null),
        ("payments", "Payments coming up", "Dates and amounts come from the last time your bank charged each one."),
        ("investing", "Investing", null),
        ("spending", "Spending and saving", null),
        ("dividends", "Dividends", null),
        ("ideas", "In the news", "Things to read up on, ranked by how many publishers report them and whether you own the share. Not advice, and nobody can promise a return."),
    ];

    private static readonly SpendCategory[] Watchable = [SpendCategory.Food, SpendCategory.Shopping, SpendCategory.Transport, SpendCategory.Airtime];

    public static IReadOnlyList<NoticeGroupDto> Build(NoticeFacts f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var today = DateOnly.FromDateTime(f.Now.UtcDateTime);
        var brokers = f.Accounts.Where(a => a.Kind == AccountKind.Broker).Select(a => a.Id).ToHashSet();
        var bank = f.Rows.Where(r => !brokers.Contains(r.AccountId)).ToList();
        var groups = new Dictionary<string, List<NoticeDto>>
        {
            ["attention"] = Attention(f),
            ["payments"] = Payments(f, bank, today),
            ["investing"] = Investing(f, bank, brokers, today),
            ["spending"] = Spending(f, bank, today),
            ["dividends"] = Dividends(f, today),
            ["ideas"] = Ideas(f),
        };
        return Order.Where(o => groups[o.Key].Count > 0)
            .Select(o => new NoticeGroupDto(o.Key, o.Label, o.Hint, groups[o.Key].OrderBy(n => n.Priority).ToList())) // stable: each group's own order holds inside a priority
            .OrderBy(g => g.Items[0].Priority).ToList();
    }

    // ------------------------------------------------------------------ needs fixing

    private static List<NoticeDto> Attention(NoticeFacts f)
    {
        var list = new List<NoticeDto>();
        if (f.MailLost)
            list.Add(new("mail:lost", Now, "warn", "Bank emails have stopped", "Google ended the permission, so nothing new is coming in. Connect Gmail again.", null, true, "settings/email"));
        if (f.Locked > 0)
            list.Add(new($"mail:locked:{f.Locked}", Worth, "warn", $"{f.Locked} bank statement{(f.Locked == 1 ? " is" : "s are")} still locked",
                "Add your full account number to the bank's card and the app works out the password and opens them.", null, true, "money/cash"));
        return list;
    }

    // ------------------------------------------------------------------ payments

    private static List<NoticeDto> Payments(NoticeFacts f, List<BankTransaction> bank, DateOnly today) =>
        Subscriptions.Next(bank, today).Where(u => u.NextOn.DayNumber - today.DayNumber <= 31).Select(u =>
        {
            var days = u.NextOn.DayNumber - today.DayNumber;
            var account = f.Accounts.FirstOrDefault(a => a.Id == u.AccountId);
            var last = $"It took {Naira(u.Amount)} on {Day(u.LastOn)}";
            if (days < 0)
                return new NoticeDto($"pay:{u.Key}:{u.NextOn:yyyy-MM-dd}:late", Quiet, "info", $"{u.Name} hasn't come out yet",
                    $"{last}, so it was due around {Day(u.NextOn)}. It may be late, cancelled or paid from somewhere else.", u.NextOn, true, "money/activity");
            var priority = days <= 2 ? Now : days <= 7 ? Worth : Quiet;
            var when = days switch { 0 => "today", 1 => "tomorrow", _ => $"in {days} days" };
            var from = account is null ? "" : $" from {account.Name}";
            var body = $"About {Naira(u.Amount)}{from}, around {Day(u.NextOn)}. It last came out on {Day(u.LastOn)}.";
            var tone = "info";
            if (days <= 7 && account is { Kind: not AccountKind.Card } && account.Balance < u.Amount)
            {
                (priority, tone) = (Now, "warn");
                body += $" {account.Name} has {Naira(account.Balance)}, which won't cover it.";
            }

            // Closer in, it is a new notice, so one put away weeks ahead still comes back when it matters.
            return new NoticeDto($"pay:{u.Key}:{u.NextOn:yyyy-MM-dd}:{(days <= 2 ? "now" : days <= 7 ? "week" : "month")}", priority, tone,
                $"{u.Name} {when}", body, u.NextOn, true, "money/activity");
        }).ToList();

    // ------------------------------------------------------------------ investing

    private static List<NoticeDto> Investing(NoticeFacts f, List<BankTransaction> bank, HashSet<Guid> brokers, DateOnly today)
    {
        var list = new List<NoticeDto>();
        if (f.InvestPlan <= 0) return list;
        var where = f.Accounts.FirstOrDefault(a => a.Kind == AccountKind.Broker)?.Name ?? "your broker";
        var month = today.ToString("MMMM", En);
        var key = $"invest:{today:yyyy-MM}";

        // The same money can show twice: leaving the bank and reaching the broker. The larger of the two is the honest total.
        var left = -bank.Where(r => r.Amount < 0 && r.Category == SpendCategory.Investing && InMonth(r, today)).Sum(r => r.Amount);
        var reached = f.Rows.Where(r => brokers.Contains(r.AccountId) && r.Amount > 0 && r.Category == SpendCategory.Self && InMonth(r, today)).Sum(r => r.Amount);
        var sent = Math.Max(left, reached);
        if (sent >= f.InvestPlan)
        {
            list.Add(new($"{key}:done", Quiet, "good", $"{month}'s investing is done", $"{Naira(sent)} has gone to {where}{(sent >= f.InvestPlan * 2 ? $", {Math.Floor(sent / f.InvestPlan).ToString("0", En)} times your {Naira(f.InvestPlan)} plan" : $", and your plan was {Naira(f.InvestPlan)}")}. Well done.", null, true, "investments"));
            return list;
        }

        var late = today.Day >= 25;
        var left2 = DateTime.DaysInMonth(today.Year, today.Month) - today.Day;
        var end = late ? left2 == 0 ? " Today is the last day of the month." : $" {left2} day{(left2 == 1 ? "" : "s")} left this month." : "";
        list.Add(new($"{key}:{(late ? "late" : "early")}", late ? Now : Worth, late ? "warn" : "info",
            sent > 0 ? $"Put {Naira(f.InvestPlan - sent)} more into {where}" : $"Put {Naira(f.InvestPlan)} into {where}",
            (sent > 0 ? $"{Naira(sent)} of {month}'s {Naira(f.InvestPlan)} has gone in." : $"That's your plan for {month}, and nothing has gone in yet.") + end,
            null, true, "money/budget"));
        return list;
    }

    // ------------------------------------------------------------------ spending and saving

    private static List<NoticeDto> Spending(NoticeFacts f, List<BankTransaction> bank, DateOnly today)
    {
        var list = new List<NoticeDto>();
        var start = new DateOnly(today.Year, today.Month, 1);
        var prior = Enumerable.Range(1, 3).Select(i => start.AddMonths(-i)).Where(m => bank.Any(r => InMonth(r, m))).ToList();
        if (prior.Count < 2) return list; // one month isn't a habit

        foreach (var c in Watchable)
        {
            var mine = bank.Where(r => r.Amount < 0 && r.Category == c).ToList();
            var spent = -mine.Where(r => InMonth(r, today)).Sum(r => r.Amount);
            var usual = -mine.Where(r => prior.Any(m => InMonth(r, m))).Sum(r => r.Amount) / prior.Count;
            if (usual <= 0) continue;
            var label = CashflowAnalyzer.Label(Wire.Key(c));
            var key = $"spend:{Wire.Key(c)}:{today:yyyy-MM}";
            if (spent >= usual * BigJump && spent - usual >= WorthSaying)
            {
                var big = mine.Where(r => InMonth(r, today)).MinBy(r => r.Amount)!;
                list.Add(new($"{key}:over", Worth, "warn", $"{label} is over your usual",
                    $"{Naira(spent)} so far this month. You usually spend {Naira(usual)} in a whole month. The biggest was {Naira(-big.Amount)}{(big.Counterparty.Length > 0 ? $" to {big.Counterparty}" : "")}.",
                    null, true, "money/spending"));
            }
            else if (today.Day <= 20 && spent >= usual * 0.8m && usual >= WorthSaying)
            {
                list.Add(new($"{key}:pace", Worth, "info", $"{label} is running ahead",
                    $"{Naira(spent)} by {Day(today)}, against {Naira(usual)} in a usual month.", null, true, "money/spending"));
            }
        }

        var cash = f.Accounts.Where(a => a.Currency == Currency.NGN && a.Kind is AccountKind.Bank or AccountKind.Wallet).Sum(a => a.Balance);
        var monthly = prior.Average(m => Spent(bank, m));
        var cushion = monthly > 0 ? cash / monthly : 99;
        if (cushion < 3)
        {
            list.Add(new($"cushion:{today:yyyy-MM}", Worth, "info", "Build your cushion a little more",
                $"The {Naira(cash)} in your bank accounts covers about {cushion.ToString("0.0", En)} months at your recent {Naira(monthly)} a month. Aim for 3 to 6 months. Even a small amount each month gets you there.",
                null, true, "money/cash", Vanguard));
        }

        if (prior[0] == start.AddMonths(-1) && Kept(bank, prior[0], cushion) is { } kept) list.Add(kept);
        return list;
    }

    /// <summary>How much of the last full month's money stayed, held against the two best-known rules.</summary>
    private static NoticeDto? Kept(List<BankTransaction> bank, DateOnly m, decimal cushion)
    {
        var came = bank.Where(r => r.Amount > 0 && r.Category is not SpendCategory.Self and not SpendCategory.Refund && InMonth(r, m)).Sum(r => r.Amount);
        if (came <= 0) return null;
        var spent = Spent(bank, m);
        var invested = -bank.Where(r => r.Amount < 0 && r.Category == SpendCategory.Investing && InMonth(r, m)).Sum(r => r.Amount);
        var kept = came - spent;
        var pct = kept / came * 100;
        var share = invested / came * 100;
        var name = m.ToString("MMMM", En);
        var key = $"kept:{m:yyyy-MM}";
        var fact = $"{Naira(came)} came in during {name} and you spent {Naira(spent)}.";
        if (kept < 0)
            return new(key, Worth, "warn", $"{name} ran {Naira(-kept)} over", $"{fact} A fresh month is a fresh start: decide what you'll keep first, then spend the rest.", null, true, "money/spending", Clason);
        if (pct < 10)
            return new(key, Worth, "warn", $"You kept {pct.ToString("0", En)}% of {name}'s money", $"{fact} Next step: put a tenth of what comes in aside before you spend any of it.", null, true, "money/budget", Clason);
        if (pct < 20)
            return new(key, Quiet, "info", $"You kept {pct.ToString("0", En)}% of {name}'s money", $"{fact} You're past the first tenth. The next mark is 20%.", null, true, "money/budget", Warren);
        if (share < 10 && cushion >= 3)
            return new(key, Worth, "info", $"You kept {pct.ToString("0", En)}% but invested {share.ToString("0", En)}%", $"{fact} {Naira(invested)} went into investments. You've done the hard part. Next step: put more of what you keep to work.", null, true, "investments", Clason);
        return new(key, Quiet, "good", $"You kept {pct.ToString("0", En)}% of {name}'s money", $"{fact} That beats the 20% mark. Well done, keep it up.", null, true, "money/spending", Warren);
    }

    // ------------------------------------------------------------------ dividends

    private static List<NoticeDto> Dividends(NoticeFacts f, DateOnly today)
    {
        var d = DividendBook.Read(f.Rows, f.Held.Concat(f.Watched).DistinctBy(n => n.Ticker).ToList(), today);
        var list = d.Payments.Where(p => today.DayNumber - p.On.DayNumber <= 30).Select(p => new NoticeDto(
            string.Create(En, $"div:{p.On:yyyy-MM-dd}:{p.Amount:0.00}"), Worth, "good", $"{p.Name} paid you {Exact(p.Amount)}",
            $"It reached your bank on {Day(p.On)}, after tax.", p.On, true, "investments")).DistinctBy(n => n.Key).ToList();
        if (d.ThisYear > 0)
        {
            var count = d.Years.First(y => y.Year == today.Year).Count;
            list.Add(new(string.Create(En, $"div:year:{today.Year}:{d.ThisYear:0.00}"), Quiet, "info", $"{Exact(d.ThisYear)} in dividends this year",
                $"Your shares have paid you {(count == 1 ? "once" : $"{count} times")}, with {Exact(d.ThisMonth)} in {today.ToString("MMMM", En)}. Your budget uses the real monthly figure.", null, true, "investments"));
        }

        return list;
    }

    // ------------------------------------------------------------------ in the news

    private static List<NoticeDto> Ideas(NoticeFacts f)
    {
        var held = f.Held.Select(h => h.Ticker).ToHashSet(StringComparer.Ordinal);
        return NewsIdeas.Rank(f.News, f.Held, f.Watched, t => f.Quote(t) is not null, f.Now).Select(i => new NoticeDto(
            $"idea:{i.Key}:{NewsIdeas.Week(f.Now)}",
            i.Stocks.Any(s => held.Contains(s.Ticker)) ? Worth : Quiet, i.Mixed ? "info" : i.Good ? "good" : "warn", i.Title, i.Why,
            DateOnly.FromDateTime(i.Evidence[0].PublishedAt.UtcDateTime), true, "research/news", null,
            i.Stocks.Select(s =>
            {
                var q = f.Quote(s.Ticker);
                return new NoticeStockDto(s.Ticker, s.Name, held.Contains(s.Ticker), q?.Price, q?.ChangePct);
            }).ToList(),
            i.Evidence.Select(e => new NoticeLinkDto(e.Title, e.Url, e.Source)).ToList())).ToList();
    }

    // ------------------------------------------------------------------ words and sums

    private static decimal Spent(List<BankTransaction> bank, DateOnly m) =>
        -bank.Where(r => r.Amount < 0 && r.Category is not SpendCategory.Self and not SpendCategory.Investing && InMonth(r, m)).Sum(r => r.Amount);

    private static bool InMonth(BankTransaction r, DateOnly m) => r.PostedOn.Year == m.Year && r.PostedOn.Month == m.Month;
    private static string Naira(decimal v) => string.Create(En, $"₦{Math.Round(v, 0, MidpointRounding.AwayFromZero):N0}");
    private static string Exact(decimal v) => string.Create(En, $"₦{v:N2}");
    private static string Day(DateOnly d) => d.ToString("d MMMM", En);
}
