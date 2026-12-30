using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FinanceOs.Application.Banking;
using FinanceOs.Application.Markets;
using FinanceOs.Application.Notices;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Tests;

/// <summary>Every rule behind the notice centre, checked against made-up money.</summary>
public sealed class NoticeTests
{
    private static readonly Guid Pid = Guid.NewGuid();
    private static readonly Account Bank = Make("Main", AccountKind.Bank, 500_000);
    private static readonly Account Broker = Make("Shares", AccountKind.Broker, 0);
    private static readonly TrackedName[] Held = [new("ARADEL", "Aradel Holdings Plc"), new("ZENITHBANK", "Zenith Bank Plc")];
    private static readonly DateTimeOffset Mid = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    private static Account Make(string name, AccountKind kind, decimal balance)
    {
        var a = Account.Create(Pid, name, "Test", kind, Currency.NGN, "", DateTimeOffset.UnixEpoch);
        a.SetBalance(balance, new DateOnly(2026, 12, 1));
        return a;
    }

    private static BankTransaction T(string on, decimal amount, SpendCategory c, string who = "Someone", string text = "line", Account? at = null)
    {
        var d = DateOnly.Parse(on, System.Globalization.CultureInfo.InvariantCulture);
        return BankTransaction.Create(at ?? Bank, d, d, text, who, amount, null, c, CategorySource.Rule, null);
    }

    private static NoticeFacts Facts(IReadOnlyList<BankTransaction> rows, DateTimeOffset? now = null, decimal plan = 0, IReadOnlyList<NewsItem>? news = null,
        Account? bank = null, bool lost = false, int locked = 0) =>
        new(now ?? Mid, [bank ?? Bank, Broker], rows, plan, Held, [], news ?? [], t => t == "SEPLAT" ? new Quote(t, t, Market.NGX, 10, 9, 1, 11, Mid) : null, lost, locked);

    private static NoticeDto? Find(NoticeFacts f, string prefix) =>
        NoticeBuilder.Build(f).SelectMany(g => g.Items).SingleOrDefault(n => n.Key.StartsWith(prefix, StringComparison.Ordinal));

    private static NewsItem News(string title, string source = "Paper", int daysAgo = 1) =>
        new(Guid.NewGuid().ToString("N"), title, "https://example.test/a", source, Mid.AddDays(-daysAgo), "", "ng");

    // ------------------------------------------------------------------ payments

    [Fact]
    public void A_subscription_is_followed_through_the_names_banks_print_for_it()
    {
        List<BankTransaction> rows =
        [
            T("2026-10-13", -800, SpendCategory.Bills, "Spotify_Abcdef Lan"), T("2026-11-13", -800, SpendCategory.Bills, "Spotify", "DLO*Spotify P1"),
            T("2026-10-20", -20_000, SpendCategory.Bills, "Anthropic", "ANTHROPIC* CLAUDE SUB"), T("2026-11-20", -21_000, SpendCategory.Bills, "Anthropic", "ANTHROPIC* CLAUDE SUB"),
            T("2026-12-09", -900, SpendCategory.Bills, "Google TickTick To Do"), T("2026-11-09", -850, SpendCategory.Bills, "GOOGLETickTickToDo Lagos"),
            T("2026-12-01", -1_500, SpendCategory.Bills, "Once Only"),
        ];
        var next = Subscriptions.Next(rows, new DateOnly(2026, 12, 11));
        Assert.Equal(["Spotify", "Claude", "TickTick"], next.Select(n => n.Name));
        Assert.Equal(new DateOnly(2026, 12, 20), next[1].NextOn);
        Assert.Equal(21_000m, next[1].Amount);
    }

    [Theory]
    [InlineData(1, 3, "month")]
    [InlineData(8, 2, "week")]
    [InlineData(12, 1, "now")]
    [InlineData(18, 3, "late")]
    public void A_payment_gets_more_pressing_as_it_gets_closer(int day, int priority, string stage)
    {
        List<BankTransaction> rows = [T("2026-10-13", -800, SpendCategory.Bills, "Spotify"), T("2026-11-13", -800, SpendCategory.Bills, "Spotify")];
        var n = Find(Facts(rows, new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero)), "pay:spotify");
        Assert.NotNull(n);
        Assert.Equal(priority, n.Priority);
        Assert.EndsWith(stage, n.Key, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cancelled_subscription_goes_quiet_and_a_short_balance_is_urgent()
    {
        List<BankTransaction> rows = [T("2026-10-13", -800, SpendCategory.Bills, "Spotify"), T("2026-11-13", -800, SpendCategory.Bills, "Spotify")];
        Assert.Null(Find(Facts(rows, new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero)), "pay:"));

        var poor = Make("Main", AccountKind.Bank, 500);
        rows = [T("2026-10-20", -800, SpendCategory.Bills, "Spotify", at: poor), T("2026-11-20", -800, SpendCategory.Bills, "Spotify", at: poor)];
        var n = Find(Facts(rows, bank: poor), "pay:spotify")!;
        Assert.Equal((1, "warn"), (n.Priority, n.Tone));
        Assert.Contains("won't cover it", n.Body, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ investing

    [Fact]
    public void The_monthly_plan_is_chased_until_it_is_met_and_never_counted_twice()
    {
        Assert.Equal((2, "Put ₦20,000 into Shares"), Of(Find(Facts([], plan: 20_000), "invest:")!));
        Assert.Equal(1, Find(Facts([], new DateTimeOffset(2026, 12, 27, 9, 0, 0, TimeSpan.Zero), 20_000), "invest:")!.Priority);

        // The same 12,000 leaves the bank and arrives at the broker, less a fee.
        List<BankTransaction> rows = [T("2026-12-03", -12_050, SpendCategory.Investing, "Broker"), T("2026-12-03", 12_000, SpendCategory.Self, "Deposit", at: Broker)];
        Assert.Equal("Put ₦7,950 more into Shares", Find(Facts(rows, plan: 20_000), "invest:")!.Title);
        Assert.Equal("good", Find(Facts(rows, plan: 12_000), "invest:")!.Tone);
        Assert.Null(Find(Facts(rows), "invest:")); // no plan, nothing to chase

        static (int, string) Of(NoticeDto n) => (n.Priority, n.Title);
    }

    // ------------------------------------------------------------------ spending

    private static List<BankTransaction> Habits(decimal december) =>
    [
        T("2026-10-02", 100_000, SpendCategory.Transfer), T("2026-10-05", -20_000, SpendCategory.Food), T("2026-11-02", 100_000, SpendCategory.Transfer),
        T("2026-11-05", -20_000, SpendCategory.Food), T("2026-12-05", -december, SpendCategory.Food, "Pizza Place"),
    ];

    [Fact]
    public void Food_is_flagged_only_when_it_beats_your_own_habit()
    {
        var over = Find(Facts(Habits(30_000)), "spend:food")!;
        Assert.Equal("warn", over.Tone);
        Assert.Contains("₦30,000", over.Body, StringComparison.Ordinal);
        Assert.Contains("Pizza Place", over.Body, StringComparison.Ordinal);
        Assert.EndsWith("pace", Find(Facts(Habits(17_000)), "spend:food")!.Key, StringComparison.Ordinal);
        Assert.Null(Find(Facts(Habits(5_000)), "spend:food"));
        Assert.Null(Find(Facts(Habits(30_000).Skip(2).ToList()), "spend:food")); // one month isn't a habit
    }

    [Theory]
    [InlineData(-130_000, "warn", "ran ₦30,000 over")]
    [InlineData(-95_000, "warn", "You kept 5%")]
    [InlineData(-85_000, "info", "You kept 15%")]
    public void What_you_kept_is_held_against_the_books(decimal spent, string tone, string title)
    {
        List<BankTransaction> rows = [T("2026-10-02", 100_000, SpendCategory.Income), T("2026-11-02", 100_000, SpendCategory.Income),
            T("2026-11-03", 50_000, SpendCategory.Self), T("2026-11-04", spent, SpendCategory.Other)];
        var n = Find(Facts(rows), "kept:2026-11")!;
        Assert.Equal(tone, n.Tone);
        Assert.Contains(title, n.Title, StringComparison.Ordinal);
        Assert.NotNull(n.Source);
    }

    [Fact]
    public void Keeping_a_lot_but_investing_little_gets_a_nudge_only_with_a_cushion()
    {
        List<BankTransaction> rows = [T("2026-10-02", 100_000, SpendCategory.Income), T("2026-10-03", -50_000, SpendCategory.Other),
            T("2026-11-02", 100_000, SpendCategory.Income), T("2026-11-04", -50_000, SpendCategory.Other)];
        Assert.Contains("invested 0%", Find(Facts(rows), "kept:")!.Title, StringComparison.Ordinal);
        Assert.Null(Find(Facts(rows), "cushion:"));
        var thin = Facts(rows, bank: Make("Main", AccountKind.Bank, 60_000));
        Assert.Equal("good", Find(thin, "kept:")!.Tone);
        Assert.Contains("1.2 months", Find(thin, "cushion:")!.Body, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ dividends

    [Fact]
    public void Dividends_add_up_by_month_year_and_company_and_leave_interest_out()
    {
        List<BankTransaction> rows =
        [
            T("2025-07-30", 100, SpendCategory.Dividends, text: "NFT ARADEL DIV/ARADEL - PAYMENT 1"), T("2026-07-30", 414, SpendCategory.Dividends, text: "NFT ARADEL DIV/ARADEL - PAYMENT 2"),
            T("2026-11-02", 176.85m, SpendCategory.Dividends, text: "NFT REGISTRAR RE/ZENITH BANK INTERIM DIV 2"), T("2026-12-07", 126, SpendCategory.Dividends, text: "NFT OTHERCO DIV 1/X"),
            T("2026-12-08", 9, SpendCategory.Dividends, text: "Interest Paid 01-12-2026"),
        ];
        var d = DividendBook.Read(rows, Held, new DateOnly(2026, 12, 15));
        Assert.Equal((126m, 716.85m, 816.85m), (d.ThisMonth, d.ThisYear, d.AllTime));
        Assert.Equal(12, d.Months.Count);
        Assert.Equal(("2026-01", "2026-12"), (d.Months[0].Month, d.Months[^1].Month));
        Assert.Equal([("Aradel", 514m), ("Zenith Bank", 176.85m), ("Otherco", 126m)], d.Payers.Select(p => (p.Name, p.Amount)));
        Assert.Equal([2026, 2025], d.Years.Select(y => y.Year));
        Assert.Equal("Otherco paid you ₦126.00", Find(Facts(rows), "div:2026-12-07")!.Title);
    }

    // ------------------------------------------------------------------ news

    [Theory]
    [InlineData("Oil prices climb as supply tightens", "oil:up")]
    [InlineData("Brent slips below $60 a barrel", "oil:down")]
    [InlineData("Seplat profit helped by higher oil prices", "oil:up")]
    [InlineData("CBN raises interest rate again", "rates:up")]
    [InlineData("Why the naira is depreciating despite CBN help", "naira:down")]
    [InlineData("Naira under siege: record-high dollar tests buffers", null)]
    [InlineData("Palm oil prices rise", "palm:up")]
    [InlineData("Eterna Oil is a top stock pick", null)]
    public void Headlines_are_read_for_what_is_moving_and_which_way(string title, string? key)
    {
        var ideas = NewsIdeas.Rank([News(title)], Held, [new("PRESCO", "Presco Plc")], _ => true, Mid, 9);
        if (key is null) Assert.Empty(ideas);
        else Assert.Contains(ideas, i => i.Key == key);
        if (key == "palm:up") Assert.DoesNotContain(ideas, i => i.Key.StartsWith("oil:", StringComparison.Ordinal));
    }

    [Fact]
    public void Ideas_rank_by_publishers_and_stake_and_say_nothing_when_publishers_disagree()
    {
        List<NewsItem> news = [News("Oil prices surge", "A"), News("Crude jumps 4%", "B"), News("Telecom tariffs rise", "A"), News("Oil prices fall", "C", 9)];
        var ideas = NewsIdeas.Rank(news, Held, [], _ => true, Mid);
        Assert.Equal(["oil:up", "tariff:up"], ideas.Select(i => i.Key));
        Assert.Equal("ARADEL", ideas[0].Stocks[0].Ticker); // the owner's own first
        Assert.Empty(NewsIdeas.Rank([News("Oil prices surge"), News("Oil prices fall")], Held, [], _ => true, Mid));
        Assert.Empty(NewsIdeas.Rank([News("Telecom tariffs fall")], Held, [], _ => true, Mid)); // bad news about a stranger
        Assert.Empty(NewsIdeas.Rank([News("Telecom tariffs rise")], Held, [], _ => false, Mid)); // not listed, not named
    }

    [Theory]
    [InlineData("Zenith Bank 9M profit after tax falls 11%", "results:ZENITHBANK:down")]
    [InlineData("Aradel revenue rises sevenfold as finance costs and tax cut profit", "results:ARADEL:mixed")]
    [InlineData("Aradel proposes N10 final dividend", "dividend:ARADEL")]
    public void News_about_your_own_companies_is_picked_out(string title, string key) =>
        Assert.Contains(NewsIdeas.Rank([News(title)], Held, [], _ => false, Mid), i => i.Key == key);

    // ------------------------------------------------------------------ the whole

    [Fact]
    public void The_most_pressing_group_comes_first_and_nothing_uses_a_long_dash()
    {
        var groups = NoticeBuilder.Build(Facts(Habits(30_000), plan: 20_000, lost: true, locked: 2, news: [News("Oil prices surge")]));
        Assert.Equal("attention", groups[0].Key);
        Assert.Equal(groups.Select(g => g.Items[0].Priority).Order(), groups.Select(g => g.Items[0].Priority));
        var all = groups.SelectMany(g => g.Items).ToList();
        Assert.Equal(all.Count, all.Select(n => n.Key).Distinct().Count());
        Assert.All(all, n => Assert.DoesNotContain("—", n.Title + n.Body, StringComparison.Ordinal));
        Assert.All(all, n => Assert.True(n.Key.Length <= NoticeMark.KeyMax));
    }
}

/// <summary>The same through the real API: seen, put away, and the budget following real dividends.</summary>
public sealed class NoticeApiTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private static async Task<JsonElement> Json(HttpResponseMessage res)
    {
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpClient> WithDividend(HttpClient c)
    {
        var id = (await Json(await c.PostAsJsonAsync("/api/accounts", new { name = "Main", institution = "Test Bank", kind = "bank", currency = "NGN" }))).GetProperty("id").GetString();
        var day = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes($"Date,Description,Debit,Credit,Balance\n{day},NFT TESTCO DIV/TESTCO PAYMENT 1,,250.50,250.50\n"));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", "s.csv");
        await Json(await c.PostAsync($"/api/accounts/{id}/statements", form));
        return c;
    }

    private static List<JsonElement> Items(JsonElement n) => n.GetProperty("groups").EnumerateArray().SelectMany(g => g.GetProperty("items").EnumerateArray()).ToList();

    [Fact]
    public async Task Notices_are_new_until_seen_and_gone_once_put_away()
    {
        var c = await WithDividend(await factory.SignedInAsync());
        var first = await Json(await c.GetAsync("/api/notices"));
        Assert.Equal(1, first.GetProperty("unread").GetInt32());
        var key = Items(first).Single(i => i.GetProperty("priority").GetInt32() == 2).GetProperty("key").GetString()!;

        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/api/notices/seen", new { keys = new[] { key, "made:up" } })).StatusCode);
        var seen = await Json(await c.GetAsync("/api/notices"));
        Assert.Equal(0, seen.GetProperty("unread").GetInt32());
        Assert.False(Items(seen).Single(i => i.GetProperty("key").GetString() == key).GetProperty("new").GetBoolean());

        await c.PostAsJsonAsync("/api/notices/dismiss", new { keys = new[] { key } });
        await c.PostAsJsonAsync("/api/notices/dismiss", new { keys = new[] { key } });
        Assert.DoesNotContain(Items(await Json(await c.GetAsync("/api/notices"))), i => i.GetProperty("key").GetString() == key);

        // Someone else's notices are their own, and a read-only key can look but not touch.
        var other = await WithDividend(await factory.SignedInAsync());
        Assert.Equal(1, (await Json(await other.GetAsync("/api/notices"))).GetProperty("unread").GetInt32());
        var reader = await factory.KeyClientAsync(other, readOnly: true);
        await Json(await reader.GetAsync("/api/notices"));
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/notices/seen", new { keys = new[] { key } })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Browser().GetAsync("/api/notices")).StatusCode);
    }

    [Fact]
    public async Task The_budget_uses_the_dividends_that_really_came()
    {
        var c = await factory.SignedInAsync();
        await Json(await c.PostAsJsonAsync("/api/budget", new { category = "income", item = "Allowance", amount = 1000 }));
        var typed = await Json(await c.PostAsJsonAsync("/api/budget", new { category = "income", item = "Dividends", amount = 70 }));
        Assert.Equal(1070m, typed.GetProperty("budgetSummary").GetProperty("income").GetDecimal()); // none seen yet: the plan stands

        await WithDividend(c);
        var now = await Json(await c.GetAsync("/api/portfolio"));
        Assert.Equal(1250.50m, now.GetProperty("budgetSummary").GetProperty("income").GetDecimal());
        var line = now.GetProperty("budget").EnumerateArray().Single(l => l.GetProperty("item").GetString() == "Dividends");
        Assert.True(line.GetProperty("fromBank").GetBoolean());
        Assert.Equal(250.50m, (await Json(await c.GetAsync("/api/dividends"))).GetProperty("thisYear").GetDecimal());
    }
}
