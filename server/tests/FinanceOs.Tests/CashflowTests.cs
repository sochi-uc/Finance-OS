using FinanceOs.Application.Banking;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Tests;

public sealed class CashflowTests
{
    private static readonly Account Main = Account.Create(Guid.NewGuid(), "Main", "Test Bank", AccountKind.Bank, Currency.NGN, "", DateTimeOffset.UnixEpoch);

    private static BankTransaction T(DateOnly on, decimal amount, decimal balance, SpendCategory c, string cp = "Someone", string narration = "line") =>
        BankTransaction.Create(Main, on, on, narration, cp, amount, balance, c, CategorySource.Rule, null);

    private static List<BankTransaction> Sample()
    {
        var rows = new List<BankTransaction>();
        decimal bal = 100_000;
        var start = new DateOnly(2026, 8, 3); // a Monday
        for (var w = 0; w < 13; w++)
        {
            var d = start.AddDays(w * 7);
            bal -= 10_000;
            rows.Add(T(d, -10_000, bal, SpendCategory.Self, "Ada Nwosu"));          // weekly move to own wallet
            bal -= 2_000;
            rows.Add(T(d.AddDays(4), -2_000, bal, SpendCategory.Food, "Campus Cafe")); // Fridays
        }

        rows.Add(T(new DateOnly(2026, 9, 1), 50_000, 0, SpendCategory.Income, "Employer"));
        rows.Add(T(new DateOnly(2026, 9, 2), -50, 0, SpendCategory.Fees, "Stamp duty", "FGN STAMP DUTY"));
        rows.Add(T(new DateOnly(2026, 9, 3), -20_000, 0, SpendCategory.Investing, "Bamboo"));
        return rows;
    }

    [Fact]
    public void Moves_between_own_accounts_are_not_spending()
    {
        var c = CashflowAnalyzer.Analyze(Sample(), [Main], null, null, null, "NGN");
        Assert.Equal(130_000m, c.Totals.MovedBetweenAccounts);
        Assert.Equal(50_000m, c.Totals.In);
        Assert.Equal(20_000m, c.Totals.Invested);
        Assert.Equal(13 * 2_000m + 50m, c.Totals.Spending);
    }

    [Fact]
    public void Weekly_payments_are_detected_as_recurring()
    {
        var c = CashflowAnalyzer.Analyze(Sample(), [Main], null, null, null, "NGN");
        var food = Assert.Single(c.Recurring, r => r.Counterparty == "Campus Cafe");
        Assert.Equal("weekly", food.Cadence);
        Assert.Equal(2_000m, food.Amount);
        Assert.True(food.Active);
        Assert.Contains(c.Recurring, r => r.Category == "self");
    }

    [Fact]
    public void Fees_are_broken_down_and_insights_are_written()
    {
        var c = CashflowAnalyzer.Analyze(Sample(), [Main], null, null, null, "NGN");
        Assert.Equal(50m, c.Fees.Total);
        Assert.Equal("Stamp duty", Assert.Single(c.Fees.Breakdown).Label);
        Assert.Contains(c.Insights, i => i.Title == "Busiest day" && i.Body.Contains("Friday", StringComparison.Ordinal));
        Assert.All(c.Insights, i => Assert.DoesNotContain("—", i.Body, StringComparison.Ordinal));
    }

    [Fact]
    public void The_balance_line_follows_the_running_balance()
    {
        var rows = Sample();
        var c = CashflowAnalyzer.Analyze(rows, [Main], null, null, null, "NGN");
        Assert.Equal(rows.OrderBy(r => r.PostedOn).ThenBy(r => r.Id).Last().Balance, c.Balance[^1].Value);
        Assert.Equal(c.Months.Count, c.Months.Select(m => m.Month).Distinct().Count());
    }

    [Fact]
    public void No_data_gives_a_helpful_empty_state()
    {
        var c = CashflowAnalyzer.Analyze([], [Main], null, null, null, "NGN");
        Assert.Equal("No transactions yet", Assert.Single(c.Insights).Title);
    }
}
