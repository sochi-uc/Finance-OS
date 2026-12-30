using FinanceOs.Application.Banking;
using FinanceOs.Application.Mail;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;
using FinanceOs.Infrastructure.Mail;
using FinanceOs.Infrastructure.Statements;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace FinanceOs.Tests;

/// <summary>Invented emails in the banks' layouts. No real name, number or amount belongs in this file.</summary>
internal static class Emails
{
    public const string UbaFrom = "UBA Alerts <uba.alert@ubagroup.com>";
    public const string AccessFrom = "Access Bank <no_reply@accessbankplc.com>";
    public const string OpayFrom = "OPay <no-reply@opay-nigeria.com>";

    public static string Pass(string domain) =>
        $"mx.google.com; dkim=pass header.i=@{domain} header.s=s1; spf=pass (google.com: designated) smtp.mailfrom=x@{domain}; dmarc=pass (p=REJECT) header.from={domain}";

    public static string Uba(string type, string amount, string narration, string when, string balance, string account = "2XX..45X", string remarks = "991122") => $"""
        <html><head><style>td [color=red]</style></head><body><table><tr><td><table>
        <tr><td>Account Name</td><td>ADA EXAMPLE</td></tr>
        <tr><td>Transaction Type</td><td>{type}</td></tr>
        <tr><td>Transaction Amount</td><td>{amount}</td></tr>
        <tr><td>Transaction Currency</td><td>NGN</td></tr>
        <tr><td>Account Number</td><td>{account}</td></tr>
        <tr><td>Transaction Narration</td><td>{narration}</td></tr>
        <tr><td>Transaction Remarks</td><td>{remarks}</td></tr>
        <tr><td>Date and Time</td><td>{when}</td></tr>
        <!-- <tr><td>Available Balance</td><td>1.00</td></tr> -->
        <tr><td>Available Balance</td><td>{balance}</td></tr>
        </table></td></tr></table></body></html>
        """;

    public static string Access(string description, string date, string balance, string account = "012******678", string reference = "REF1") => $"""
        <table><tr><td><!-- <td>Description</td><td>old</td> --><table>
        <tr><td>A/C Number</td><td>{account}</td></tr><tr><td>Account Name</td><td>ADA EXAMPLE</td></tr>
        <tr><td>Description</td><td>{description}</td></tr><tr><td>Reference Number</td><td>{reference}</td></tr>
        <tr><td>Transaction Branch</td><td>HEAD OFFICE</td></tr><tr><td>Transaction Date</td><td>{date}</td></tr>
        <tr><td>Value Date</td><td>{date}</td></tr><tr><td>Available Balance</td><td>{balance}</td></tr></table></td></tr></table>
        """;

    public const string BambooFrom = "Bamboo <notifications@mg.investbamboo.com>";
    public static string Bamboo(string amount, string date) =>
        $"<div><p>Hi Ada,</p><p>Your deposit is complete.</p><p><b>Amount deposited:</b> ₦{amount}</p><p><b>Date:</b> {date} 16:48 PM</p></div>";

    public const string Opay = """
        <div><p>Dear Ada,</p><p>Your transfer of <b>₦1,250.00</b> is successful. Your available balance is <b>₦8,750.50</b>.</p>
        <span>Name</span><em>JANE ROE</em><span>Bank</span><em>Test Bank</em><span>Account Number</span><em>0000000000</em>
        <span>Amount</span><em>₦1,250.00</em><span>Transaction No.</span><em>T-77</em><span>Transaction Date</span><em>Dec 1st, 2026 09:36:37</em></div>
        """;
}

public sealed class MailParsingTests
{
    private static readonly BankMailReader Reader = new();

    private static MailItem Mail(string from, string subject, string auth, string html) => new("1", DateTimeOffset.UnixEpoch, from, subject, auth, html, []);

    [Theory]
    [InlineData(Emails.UbaFrom, "mx.google.com; dkim=pass header.i=@ubagroup.com", true)]
    [InlineData(Emails.UbaFrom, "mx.google.com; dkim=fail header.i=@ubagroup.com; dmarc=pass (p=NONE) header.from=ubagroup.com", true)]
    [InlineData(Emails.UbaFrom, "mx.google.com; dkim=pass header.i=@evil.example; dmarc=fail header.from=ubagroup.com", false)]
    [InlineData(Emails.UbaFrom, "mx.google.com; spf=pass (dmarc=pass header.from=ubagroup.com; dkim=pass header.i=@ubagroup.com) smtp.mailfrom=evil.example", false)] // verdict hidden in a comment
    [InlineData(Emails.UbaFrom, "mail.evil.example; dkim=pass header.i=@ubagroup.com", false)] // not Google's verdict
    [InlineData(Emails.UbaFrom, "", false)]
    [InlineData("\"uba.alert@ubagroup.com\" <x@evil.example>", "mx.google.com; dkim=pass header.i=@ubagroup.com", false)]
    [InlineData("uba.alert@ubagroup.com.evil.example", "mx.google.com; dkim=pass header.i=@ubagroup.com", false)]
    public void Only_mail_google_ties_to_the_bank_counts(string from, string auth, bool genuine) =>
        Assert.Equal(genuine, Reader.IsGenuine(Mail(from, "", auth, ""), BankMail.Of(MailBank.Uba), "uba.alert@ubagroup.com"));

    [Fact]
    public void Uba_alerts_give_amount_balance_and_date()
    {
        var a = Reader.ReadAlert(Mail(Emails.UbaFrom, "", "", Emails.Uba("DEBIT ALERT", "1,500.00", "MOB/UTO/JANE ROE/lunch", "23-Dec-2026 14:01", "98,500.25")), MailBank.Uba)!;
        Assert.Equal((-1500m, 98_500.25m, new DateOnly(2026, 12, 23), "NGN", "ADA EXAMPLE"), (a.Amount, a.Balance!.Value, a.PostedOn, a.Currency, a.HolderName));
        Assert.Equal("JANE ROE", a.Counterparty, ignoreCase: true);
        Assert.Equal(5m, Reader.ReadAlert(Mail("", "", "", Emails.Uba("CREDIT ALERT", "5.00", "X", "23-Dec-2026 14:01", "1.00")), MailBank.Uba)!.Amount);
    }

    [Fact]
    public void A_uba_reversal_is_money_back_only_when_it_undoes_a_transfer_out()
    {
        ParsedAlert? Read(string narration) =>
            Reader.ReadAlert(Mail(Emails.UbaFrom, "", "", Emails.Uba("REVERSAL", "1,010.75", narration, "23-Dec-2026 14:05", "9,000.00")), MailBank.Uba);
        var a = Read("REV/MOB/UTO/JANE ROE/lunch/12345678901")!;
        Assert.Equal((1010.75m, 9000m, new DateOnly(2026, 12, 23)), (a.Amount, a.Balance!.Value, a.PostedOn));
        Assert.Equal("JANE ROE", a.Counterparty, ignoreCase: true);
        Assert.Null(Read("REV/TNF-SOMEONE ELSE/gift")); // undoing money that came in would be money out
        Assert.Null(Read("JANE ROE"));
    }

    [Fact]
    public void A_narration_cannot_pose_as_another_field()
    {
        // Whoever sends the money writes the narration, so it is hostile input.
        var a = Reader.ReadAlert(Mail("", "", "", Emails.Uba("CREDIT ALERT", "10.00", "Available Balance", "23-Dec-2026 14:01", "110.00", remarks: "999999.00")), MailBank.Uba)!;
        Assert.Equal((10m, 110m), (a.Amount, a.Balance!.Value));
        var b = Reader.ReadAlert(Mail("", "", "", Emails.Uba("CREDIT ALERT", "10.00", "&lt;td&gt;Available Balance&lt;/td&gt;&lt;td&gt;5&lt;/td&gt;", "23-Dec-2026 14:01", "110.00")), MailBank.Uba)!;
        Assert.Equal(110m, b.Balance);
    }

    [Fact]
    public void Access_alerts_take_the_amount_from_the_subject()
    {
        var a = Reader.ReadAlert(Mail(Emails.AccessFrom, "AccessAlert Transaction Alert [Debit: 2,800.00 NGN]", "",
            Emails.Access("ADA EXAMPLE/MOB/UTO/JANE ROE", "03-Dec-2026", "7,200.00")), MailBank.Access)!;
        Assert.Equal((-2800m, 7200m, new DateOnly(2026, 12, 3), "012******678"), (a.Amount, a.Balance!.Value, a.PostedOn, a.AccountMask));
        Assert.Contains("JANE ROE", a.Narration, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Reader.ReadAlert(Mail(Emails.AccessFrom, "Season's greetings", "", Emails.Access("X", "03-Dec-2026", "1.00")), MailBank.Access));
    }

    [Fact]
    public void Opay_alerts_never_carry_the_other_persons_account_number()
    {
        var a = Reader.ReadAlert(Mail(Emails.OpayFrom, "Transfer Successful", "", Emails.Opay), MailBank.Opay)!;
        Assert.Equal((-1250m, 8750.50m, new DateOnly(2026, 12, 1), string.Empty), (a.Amount, a.Balance!.Value, a.PostedOn, a.AccountMask));
        Assert.DoesNotContain("0000000000", a.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<td")]
    [InlineData("<table><tr><td>Transaction Type</td></tr></table>")]
    [InlineData("<table><tr><td>Transaction Type</td><td>DEBIT ALERT</td></tr><tr><td>Date and Time</td><td>soon</td></tr></table>")]
    public void A_layout_it_does_not_know_is_left_alone(string html) => Assert.Null(Reader.ReadAlert(Mail("", "", "", html), MailBank.Uba));

    // ------------------------------------------------------------------ matching

    private static Account Account(string mask) => FinanceOs.Domain.Banking.Account.Create(Guid.NewGuid(), "Main", "Test Bank", AccountKind.Bank, Currency.NGN, mask, DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData("3456", "2XX..45X", true)]
    [InlineData("3456", "2XX..46X", false)]
    [InlineData("2678", "012******678", true)]
    [InlineData("2679", "012******678", false)]
    [InlineData("", "012******678", true)]
    public void Hidden_digits_match_anything_and_visible_ones_must_agree(string mask, string bank, bool same) => Assert.Equal(same, Account(mask).Matches(bank));

    [Fact]
    public void A_mask_is_learned_only_from_enough_digits()
    {
        var a = Account("");
        a.LearnMask("2XX..45X");
        Assert.Equal("", a.Mask);
        a.LearnMask("012******678");
        Assert.Equal("678", a.Mask);
        a.LearnMask("012******999");
        Assert.Equal("678", a.Mask);
    }

    [Fact]
    public void A_statement_line_replaces_its_alert_and_two_equal_payments_both_survive()
    {
        var acc = Account("");
        BankTransaction Tx(int day, decimal amount, decimal? balance, Guid? import, string text) =>
            BankTransaction.Create(acc, new(2026, 12, day), new(2026, 12, day), text, "", amount, balance, SpendCategory.Other, CategorySource.Rule, import);
        var alert = Tx(2, -500, 900, null, "alert wording");
        alert.Recategorise(SpendCategory.Food, CategorySource.Manual);
        var first = Tx(3, -500, 900, Guid.NewGuid(), "statement wording");
        var second = Tx(3, -500, 400, Guid.NewGuid(), "statement wording 2");
        var (repeats, confirmed, _) = StatementMatcher.Match([second, first], [alert]);
        Assert.Empty(repeats);
        Assert.Same(alert, Assert.Single(confirmed));
        Assert.Equal((SpendCategory.Food, CategorySource.Manual), (first.Category, first.CategorySource)); // the hand-picked category moves to the right twin
        Assert.Equal(CategorySource.Rule, second.CategorySource);
    }

    [Fact]
    public void A_bamboo_deposit_is_read_without_a_balance()
    {
        var a = Reader.ReadAlert(Mail(Emails.BambooFrom, "Bamboo Wallet Deposit Completed", "", Emails.Bamboo("9,850.00", "7, December 2026")), MailBank.Bamboo)!;
        Assert.Equal((new DateOnly(2026, 12, 7), 9_850m, (decimal?)null), (a.PostedOn, a.Amount, a.Balance));
        Assert.Null(Reader.ReadAlert(Mail(Emails.BambooFrom, "News", "", "<p>Amount: ₦5.00</p>"), MailBank.Bamboo));
    }

    [Fact]
    public void Statement_passwords_come_from_the_account_number()
    {
        static Domain.Banking.Account Of(string bank, AccountKind kind = AccountKind.Bank) => Domain.Banking.Account.Create(Guid.NewGuid(), bank, bank, kind, Currency.NGN, "", DateTimeOffset.UnixEpoch);
        Assert.Equal("34567", BankMail.PasswordFor(Of("UBA"), "0123456789"));
        Assert.Equal("0123456789", BankMail.PasswordFor(Of("Access Bank"), "0123456789"));
        Assert.Null(BankMail.PasswordFor(Of("UBA"), "12345678"));
        Assert.Null(BankMail.PasswordFor(Of("Bamboo", AccountKind.Broker), "0123456789"));
    }

    // ------------------------------------------------------------------ any bank's PDF table

    internal static byte[] TablePdf(decimal lastBalance = 97_000m, string account = "0123456789")
    {
        using var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(Standard14Font.Helvetica);
        var page = b.AddPage(PageSize.A4);
        void At(double x, double y, string s) => page.AddText(s, 8, new PdfPoint(x, y), font);
        void Right(double x, double y, string s) => At(x - page.MeasureText(s, 8, new PdfPoint(0, 0), font)[^1].EndBaseLine.X, y, s);
        At(30, 790, "Statement of Account");
        At(30, 775, $"Account Number: {account}");
        At(30, 760, "Currency: NGN");
        At(30, 745, "Statement Period: 01-Nov-2026 to 30-Nov-2026");
        At(30, 730, "Opening Balance: 100,000.00");
        At(30, 715, $"Closing Balance: {lastBalance.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}");
        At(30, 680, "Date"); At(100, 680, "Description");
        Right(390, 680, "Debit"); Right(470, 680, "Credit"); Right(560, 680, "Balance");
        At(30, 660, "02-Nov-2026"); At(100, 660, "TRF TO JANE ROE"); Right(390, 660, "4,000.00"); Right(560, 660, "96,000.00");
        At(100, 650, "FOR GROCERIES");
        At(30, 630, "05-Nov-2026"); At(100, 630, "SALARY REFUND"); Right(470, 630, "1,000.00"); Right(560, 630, lastBalance.ToString("N2", System.Globalization.CultureInfo.InvariantCulture));
        return b.Build();
    }

    [Fact]
    public void A_plain_table_statement_is_read_from_its_headings()
    {
        var s = new PdfStatementReader().Read(TablePdf(), null, CancellationToken.None);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 100_000m, 97_000m), (s.From, s.To, s.Opening, s.Closing));
        Assert.Equal([-4000m, 1000m], s.Lines.Select(l => l.Signed));
        Assert.Contains("GROCERIES", s.Lines[0].Narration, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(StatementVerifier.Verify(s));
        Assert.DoesNotContain("012345", s.ToString(), StringComparison.Ordinal); // only the last four digits leave the reader
    }

    /// <summary>Access: a day's fee above its transfer, references in a column, three-line rows, and a wrong printed closing.</summary>
    private static byte[] UntidyPdf(string totals)
    {
        using var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(Standard14Font.Helvetica);
        var page = b.AddPage(PageSize.A4);
        void At(double x, double y, string s) => page.AddText(s, 8, new PdfPoint(x, y), font);
        void Right(double x, double y, string s) => At(x - page.MeasureText(s, 8, new PdfPoint(0, 0), font)[^1].EndBaseLine.X, y, s);
        At(30, 800, "Period: NOVEMBER 1ST, 2026 TO NOVEMBER 30TH, 2026");
        At(30, 788, "Currency Opening Balance Debits Credits Closing Balance"); At(30, 776, totals);
        At(30, 752, "Opening Balance: 1,000.00"); At(30, 740, "Closing Balance: 1,440.00");
        At(30, 700, "Date"); At(100, 700, "Narration"); At(290, 700, "Ref"); Right(420, 700, "Debits"); Right(490, 700, "Credits"); Right(560, 700, "Balance");
        At(30, 680, "02/11/2026"); At(100, 680, "FEE FOR TRF"); At(290, 680, "AB12"); Right(420, 680, "10.00"); Right(560, 680, "890.00");
        At(30, 656, "02/11/2026"); At(100, 656, "TRF TO JANE"); At(290, 656, "AB12"); Right(420, 656, "100.00"); Right(560, 656, "900.00");
        At(100, 646, "SECOND PART"); At(100, 636, "THIRDPART");
        At(30, 620, "03/11/2026"); At(100, 620, "GIFT FROM JOHN"); Right(490, 620, "500.00"); Right(560, 620, "1,390.00");
        return b.Build();
    }

    [Fact]
    public void An_untidy_table_is_put_in_order()
    {
        var s = new PdfStatementReader().Read(UntidyPdf("NGN 1,000.00 110.00 500.00 1,440.00"), null, CancellationToken.None);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 1_000m, 1_390m), (s.From, s.To, s.Opening, s.Closing));
        Assert.Equal([-100m, -10m, 500m], s.Lines.Select(l => l.Signed));
        Assert.Equal("TRF TO JANE SECOND PART THIRDPART", s.Lines[0].Narration);
        Assert.Equal("GIFT FROM JOHN", s.Lines[2].Narration);
        Assert.Empty(StatementVerifier.Verify(s));
    }

    [Fact]
    public void A_wrong_closing_is_only_forgiven_when_the_banks_own_totals_agree() =>
        Assert.NotEmpty(StatementVerifier.Verify(new PdfStatementReader().Read(UntidyPdf("NGN 1,000.00 60.00 500.00 1,440.00"), null, CancellationToken.None)));

    [Fact]
    public void Letters_printed_twice_for_bold_are_read_once()
    {
        using var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(Standard14Font.Helvetica);
        var page = b.AddPage(PageSize.A4);
        void At(double x, double y, string s, bool bold = false)
        {
            page.AddText(s, 8, new PdfPoint(x, y), font);
            if (bold) page.AddText(s, 8, new PdfPoint(x + 0.2, y), font);
        }

        At(30, 720, "2026-11-01 to 2026-11-30", true);
        At(30, 700, "Date"); At(120, 700, "Purpose"); At(300, 700, "Credit"); At(400, 700, "Debit"); At(500, 700, "Balance");
        At(30, 680, "2026-11-04"); At(120, 680, "Deposit"); At(295, 680, "250.00"); At(400, 680, "-"); At(505, 680, "300.00", true);
        At(30, 660, "2026-11-05"); At(120, 660, "Ngx trade"); At(300, 660, "-"); At(395, 660, "301.00"); At(505, 660, "-1.00", true);
        var s = new PdfStatementReader().Read(b.Build(), null, CancellationToken.None);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 50m, -1m), (s.From, s.To, s.Opening, s.Closing));
        Assert.Empty(StatementVerifier.Verify(s));
    }

    [Fact]
    public void A_table_that_does_not_add_up_is_reported() =>
        Assert.NotEmpty(StatementVerifier.Verify(new PdfStatementReader().Read(TablePdf(90_000m), null, CancellationToken.None)));
}
