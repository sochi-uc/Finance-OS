using FinanceOs.Application.Banking;
using FinanceOs.Domain;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;
using FinanceOs.Infrastructure.Statements;

namespace FinanceOs.Tests;

/// <summary>Banking rules with hand-made data. Names and amounts are synthetic.</summary>
public sealed class BankingDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly string[] Holder = ["ADA OBIOMA NWOSU"];

    private static Account Acct() => Account.Create(Guid.NewGuid(), "Main", "Test Bank", AccountKind.Bank, Currency.NGN, "1234567890", Now);

    private static SpendCategory Cat(string narration, decimal amount, string counterparty = "") =>
        Categoriser.Classify(narration, counterparty, amount, Holder, []).Category;

    // ------------------------------------------------------------------ accounts

    [Fact]
    public void Only_the_last_four_digits_of_an_account_number_are_kept() =>
        Assert.Equal("7890", Acct().Mask);

    [Theory]
    [InlineData("123xxxxx90", true)]
    [InlineData("123xxxxx91", false)]
    [InlineData("", true)]
    public void Statement_mask_must_match_the_account(string mask, bool matches) =>
        Assert.Equal(matches, Acct().Matches(mask));

    [Fact]
    public void An_older_statement_never_overwrites_a_newer_balance()
    {
        var a = Acct();
        a.Observe(500m, new DateOnly(2026, 11, 30));
        a.Observe(100m, new DateOnly(2026, 10, 31));
        Assert.Equal(500m, a.Balance);
        Assert.Equal(new DateOnly(2026, 11, 30), a.BalanceAsOf);
    }

    // ------------------------------------------------------------------ categories

    [Theory]
    [InlineData("FGN STAMP DUTY/S123 ON 02-NOV-26 FOR ACCOUNT", -50, SpendCategory.Fees)]
    [InlineData("SMS/SMS CHARGES OCT 26TH 2026 - NOV 1ST 2026", -54, SpendCategory.Fees)]
    [InlineData("POS Pur @ 60444KLM-SAMPLE CAMPUS CAFE1 G", -950, SpendCategory.Food)]
    [InlineData("MOB/UTO/JOHN DOE/smoothie", -1010.75, SpendCategory.Food)]
    [InlineData("MOB/UTO/JANE ROE/shuttle", -1010.75, SpendCategory.Transport)]
    [InlineData("MOB/UTO/JANE ROE/haze", -7026.88, SpendCategory.Transfer)]
    [InlineData("WEB PUR SPOTIFY P12345", -800, SpendCategory.Bills)]
    [InlineData("TRF TO BAMBOO SYSTEMS", -70000, SpendCategory.Investing)]
    [InlineData("MTN AIRTIME VTU", -1000, SpendCategory.Airtime)]
    [InlineData("ATM WDL GTB LEKKI", -20000, SpendCategory.Cash)]
    [InlineData("POS Trf @ 5QRT82M3-T AGENT NAME 5QR", -5000, SpendCategory.Cash)]
    [InlineData("POS Pur @ 4KX7Q912-T CAMPUS BUTTERY HALL 307", -800, SpendCategory.Food)]
    [InlineData("MOB TOPUP XXTU000001 100", -500, SpendCategory.Airtime)]
    [InlineData("WHT ON Interest:01-01-2026to 31-01-2026 Interest run", -0.85, SpendCategory.Fees)]
    [InlineData("NFT SAMPLE REG/ACME BANK INTERIM DIV 2", 120.50, SpendCategory.Dividends)]
    [InlineData("TNF-SOME RESOURCES LIMITED/School Upkeep", 25000, SpendCategory.Transfer)]
    [InlineData("REVERSAL OF FAILED TRANSFER", 5000, SpendCategory.Refund)]
    [InlineData("REV/MOB/UTO/JANE ROE/food", 1010.75, SpendCategory.Refund)]
    [InlineData("TNF-PREV/MOB LTD", 1010.75, SpendCategory.Transfer)]
    [InlineData("INDIVIDUAL SAVINGS ACCOUNT", 10, SpendCategory.Transfer)] // "DIV" inside a word is not a dividend
    public void Narrations_are_categorised(string narration, double amount, SpendCategory expected) =>
        Assert.Equal(expected, Cat(narration, (decimal)amount));

    [Fact]
    public void Transfers_naming_the_owner_are_moves_between_own_accounts() =>
        Assert.Equal(SpendCategory.Self, Cat("MOB/UTO/ADA NWOSU/for the week", -30_026.88m));

    [Fact]
    public void A_relative_sharing_only_the_surname_is_not_the_owner() =>
        Assert.Equal(SpendCategory.Transfer, Cat("TNF-NWOSU PETER EMEKA/Upkeep", 2_000m));

    [Fact]
    public void Remembered_rules_win_over_keywords()
    {
        var pid = Guid.NewGuid();
        var rule = CategoryRule.Create(pid, "Jane Roe", SpendCategory.Food);
        var (c, s) = Categoriser.Classify("MOB/UTO/JANE ROE/haze", "Jane Roe", -500, Holder, [rule]);
        Assert.Equal(SpendCategory.Food, c);
        Assert.Equal(CategorySource.Learned, s);
    }

    [Fact]
    public void A_manual_category_is_never_overwritten_by_a_rule()
    {
        var t = BankTransaction.Create(Acct(), new(2026, 11, 2), new(2026, 11, 2), "MOB/UTO/X/y", "X", -10, null, SpendCategory.Other, CategorySource.Rule, null);
        Assert.True(t.Recategorise(SpendCategory.Food, CategorySource.Manual));
        Assert.False(t.Recategorise(SpendCategory.Bills, CategorySource.Learned));
        Assert.Equal(SpendCategory.Food, t.Category);
    }

    [Fact]
    public void Fingerprints_are_stable_and_separate_identical_lines()
    {
        var a = BankTransaction.FingerprintOf(new(2026, 11, 2), -50m, 100m, "FGN STAMP DUTY", 0);
        Assert.Equal(a, BankTransaction.FingerprintOf(new(2026, 11, 2), -50m, 100m, "fgn  stamp duty", 0));
        Assert.NotEqual(a, BankTransaction.FingerprintOf(new(2026, 11, 2), -50m, 100m, "FGN STAMP DUTY", 1));
    }

    [Fact]
    public void Zero_amount_lines_are_rejected() =>
        Assert.Throws<DomainException>(() =>
            BankTransaction.Create(Acct(), new(2026, 11, 2), new(2026, 11, 2), "x", "", 0, null, SpendCategory.Other, CategorySource.Rule, null));

    // ------------------------------------------------------------------ verification

    private static ParsedStatement Statement(decimal opening, decimal closing, decimal? td, decimal? tc, params ParsedLine[] lines) =>
        new("test", "", "", "NGN", new(2026, 11, 1), new(2026, 11, 30), opening, closing, td, tc, lines);

    private static ParsedLine L(int day, decimal debit, decimal credit, decimal? balance) =>
        new(new(2026, 11, day), new(2026, 11, day), "line", "", debit, credit, balance);

    [Fact]
    public void A_consistent_statement_verifies() =>
        Assert.Empty(StatementVerifier.Verify(Statement(1000, 1150, 50, 200, L(2, 50, 0, 950), L(3, 0, 200, 1150))));

    [Fact]
    public void A_broken_running_balance_is_reported_on_its_date_and_not_repeated()
    {
        // A ₦10 gap on 2 Nov: reported once there (later lines are not blamed), and again in the closing check.
        var issues = StatementVerifier.Verify(Statement(1000, 1140, 50, 200, L(2, 50, 0, 940), L(3, 0, 200, 1140)));
        Assert.Equal(2, issues.Count);
        Assert.Contains("2 Nov 2026", issues[0], StringComparison.Ordinal);
        Assert.StartsWith("Opening", issues[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Totals_that_disagree_with_the_lines_are_reported()
    {
        var issues = StatementVerifier.Verify(Statement(1000, 1150, 60, 200, L(2, 50, 0, 950), L(3, 0, 200, 1150)));
        Assert.Contains(issues, i => i.StartsWith("Debits add up", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ narrations (UBA formats)

    [Theory]
    [InlineData("MOB/UTO/JOHN AY/smoothie", "John Ay")]
    [InlineData("TNF-SOME RESOURCES LIMITED/School Upkeep", "Some Resources Limited")]
    [InlineData("Transfer from JOHN PAUL DOE", "John Paul Doe")]
    [InlineData("NFT SAMPLE REG/ACME BANK INTERIM DIV 2", "Acme Bank")]
    [InlineData("POS Pur @ 60444KLM- SAMPLE CAMPUS CAFE1 G", "Sample Campus Cafe1")]
    [InlineData("FGN STAMP DUTY/S10000001 ON 02-NOV-26 FOR ACCOUNT", "Stamp duty")]
    [InlineData("POS Pur @ 4KX7Q912-T GREEN LEAF CU OT 305", "Green Leaf")]
    [InlineData("POS Pur @ 30551HKE- ACME STORES LIMITED PLOT 4,", "Acme Stores Limited")]
    [InlineData("POS Pur @ 3TEXKQ7B-118 3TEXKQ7B 118 3TE", "Card payment")]
    [InlineData("Web Pur @ -DLO*Streamly P7731 Lagos N", "Streamly")]
    [InlineData("Web Pur @ -NIMBUS* CLOUD SUB SAN FRANCISCO U", "Nimbus")]
    [InlineData("Web Pur @ -0000000 00N", "Online payment")]
    [InlineData("POS Trf @ 5QRT82M3-T JANE ROE 5QR", "Jane Roe")]
    [InlineData("MOB TOPUP XXTU000000000000000000001 100", "Mobile top-up")]
    [InlineData("REV/MOB/UTO/JANE ROE/shuttle", "Jane Roe")]
    [InlineData("MOB/UTU/ACME VENTURES/drink/ MOB/UTU/From ADA OBIOMA", "Acme Ventures")]
    [InlineData("MOB2/UTU/From JANE ROE/Pocket Money abcDEF1234", "Jane Roe")]
    [InlineData("TRFGift to AdaFRM JOHN PAUL DOE TO ADA OBIOMA NW", "John Paul Doe")]
    [InlineData("TRFFRM JANE ROE TO ADA OBIOMA", "Jane Roe")]
    [InlineData("USSD/From J. ROE To ADA O./23480XXXX0000", "J. Roe")]
    [InlineData("jane roe8000000001", "jane roe")]
    [InlineData("10001:TRANSFER", "Bank transfer")]
    [InlineData("AT100TRF0ABCd1ef0000000001 1000000000AT100TRF0ABCd1", "Bank transfer")]
    [InlineData("TNF-/NXG :MOBILE TRF TO BANK/ Lunch money", "Bank transfer")]
    [InlineData("Interest Paid 01-01-2026 to 31-01-2026 Interest run", "Interest")]
    [InlineData("POS Pur @ 5091KQWE-LA LA", "Card payment")]
    [InlineData("POS Pur @ 6170PZ24- SAMPLE UNIVERSITY KM1", "Sample University")]
    public void Counterparties_are_extracted(string narration, string expected) =>
        Assert.Equal(expected, Narration.Counterparty(narration));

    [Fact]
    public void Reference_numbers_are_stripped() =>
        Assert.Equal("MOB/UTO/JOHN AY/smoothie", Narration.Clean("MOB/UTO/JOHN AY/smoothie/10000000001 000000000000000000000000000001"));

    // ------------------------------------------------------------------ CSV

    [Fact]
    public void Csv_exports_are_read_newest_first_or_oldest_first()
    {
        const string csv = "Account statement\nDate,Description,Debit,Credit,Balance\n" +
                           "03/11/2026,\"Transfer to JOHN, DOE\",500.00,,9500.00\n" +
                           "02/11/2026,SALARY NOV,,\"10,000.00\",10000.00\n" +
                           "Total,,500.00,10000.00,\n";
        var s = new CsvStatementReader().Read(System.Text.Encoding.UTF8.GetBytes(csv), null, CancellationToken.None);
        Assert.Equal(2, s.Lines.Count);
        Assert.Equal(new DateOnly(2026, 11, 2), s.Lines[0].PostedOn);
        Assert.Equal(0m, s.Opening);
        Assert.Equal(9500m, s.Closing);
        Assert.Equal("Transfer to JOHN, DOE", s.Lines[1].Narration);
        Assert.Empty(StatementVerifier.Verify(s));
    }

    [Fact]
    public void Csv_without_amount_columns_is_refused() =>
        Assert.Throws<StatementFormatException>(() =>
            new CsvStatementReader().Read("Date,Note\n2026-11-02,hello\n"u8.ToArray(), null, CancellationToken.None));
}
