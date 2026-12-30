using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FinanceOs.Application.Banking;
using FinanceOs.Application.Mail;
using FinanceOs.Infrastructure.Identity;
using FinanceOs.Infrastructure.Mail;
using FinanceOs.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceOs.Tests;

/// <summary>The Gmail import end to end, with a pretend inbox in place of Google.</summary>
public abstract class MailRig(AppFactory factory)
{
    protected AppFactory Factory { get; } = factory;

    protected const string ClientId = "123456789012-abcdefghijklmnop.apps.googleusercontent.com";
    protected const string ClientSecret = "invented-client-secret-1234";
    protected const string Token = "invented-refresh-token";
    protected const string PdfPassword = "invented-pdf-password";
    protected const string NumberPassword = "0123456789";

    protected static DateOnly Day(int ago) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-ago);
    protected static string Stamp(int ago) => Day(ago).ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);

    protected sealed class FakeInbox : IMailbox
    {
        public List<MailItem> Items { get; } = [];
        public Exception? Fails { get; set; }
        public int Opened { get; private set; }
        public string? Revoked { get; private set; }
        public string? Verifier { get; private set; }

        public void Add(string id, int ago, string from, string subject, string domain, string html, params MailAttachment[] files) =>
            Items.Add(new MailItem(id, DateTimeOffset.UtcNow.AddDays(-ago), from, subject, Emails.Pass(domain), html, files));

        public Uri SignInUrl(string clientId, string redirectUri, string state, string codeChallenge) => new($"https://accounts.google.com/?state={state}&redirect_uri={Uri.EscapeDataString(redirectUri)}");

        public Task<MailGrant> ExchangeAsync(MailApp app, string code, string redirectUri, string codeVerifier, CancellationToken ct)
        {
            Assert.Equal(new MailApp(ClientId, ClientSecret), app);
            Verifier = codeVerifier;
            return Task.FromResult(new MailGrant(Token, "ada@example.test"));
        }

        public Task<string> OpenAsync(MailApp app, string refreshToken, CancellationToken ct)
        {
            Assert.Equal(Token, refreshToken);
            return Fails is null ? Task.FromResult("access") : throw Fails;
        }

        public Task<IReadOnlyList<string>> SearchAsync(string accessToken, string query, CancellationToken ct)
        {
            long? Bound(string key) => Regex.Match(query, key + @":(\d+)") is { Success: true } m ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
            var from = query.Split(' ')[0]["from:".Length..];
            return Task.FromResult<IReadOnlyList<string>>(Items
                .Where(i => i.From.Contains(from, StringComparison.Ordinal))
                .Where(i => (Bound("after") ?? 0) <= i.ReceivedAt.ToUnixTimeSeconds() && i.ReceivedAt.ToUnixTimeSeconds() < (Bound("before") ?? long.MaxValue))
                .OrderBy(i => i.ReceivedAt).Select(i => i.Id).ToList());
        }

        public Task<MailItem?> GetAsync(string accessToken, string id, CancellationToken ct)
        {
            lock (Items) Opened++;
            return Task.FromResult(Items.FirstOrDefault(i => i.Id == id));
        }

        public Task<byte[]> DownloadAsync(string accessToken, string messageId, MailAttachment attachment, CancellationToken ct) =>
            Task.FromResult(Convert.FromBase64String(attachment.InlineData));

        public Task RevokeAsync(string refreshToken, CancellationToken ct)
        {
            Revoked = refreshToken;
            return Task.CompletedTask;
        }
    }

    /// <summary>Stands in for an encrypted PDF: "LOCKED" and then CSV text.</summary>
    private sealed class LockedReader : IStatementReader
    {
        public string Name => "Locked";
        public bool CanRead(string fileName, ReadOnlySpan<byte> head) => head.StartsWith("LOCKED"u8);
        public ParsedStatement Read(ReadOnlyMemory<byte> content, string? password, CancellationToken ct) =>
            password is PdfPassword or NumberPassword ? CsvLike.Read(Encoding.UTF8.GetString(content.Span[6..])) : throw new StatementPasswordException("Password needed.");
    }

    /// <summary>date|narration|signed amount|balance per line.</summary>
    private static class CsvLike
    {
        public static ParsedStatement Read(string text)
        {
            var lines = text.Split('\n').Select(l => l.Split('|')).Select(p =>
            {
                var (day, amount) = (DateOnly.Parse(p[0], CultureInfo.InvariantCulture), decimal.Parse(p[2], CultureInfo.InvariantCulture));
                return new ParsedLine(day, day, p[1], "", amount < 0 ? -amount : 0, amount > 0 ? amount : 0, decimal.Parse(p[3], CultureInfo.InvariantCulture));
            }).ToList();
            return new ParsedStatement("PDF", "", "", "NGN", lines[0].PostedOn, lines[^1].PostedOn, lines[0].Balance!.Value - lines[0].Signed, lines[^1].Balance!.Value, null, null, lines);
        }
    }

    protected sealed record Rig(WebApplicationFactory<Program> App, FakeInbox Inbox, HttpClient Client, string Email)
    {
        public async Task CheckAsync()
        {
            await using var scope = App.Services.CreateAsyncScope();
            var user = await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(Email);
            await App.Services.GetRequiredService<MailWorker>().RunAsync([user!.Id], CancellationToken.None);
        }

        public async Task<JsonElement> Mail() => (await Json(await Client.GetAsync("/api/mail"))).GetProperty("mail");
        public async Task<JsonElement> Bank(string key) => (await Mail()).GetProperty("banks").EnumerateArray().Single(b => b.GetProperty("key").GetString() == key);
        public async Task<List<JsonElement>> Rows() => (await Json(await Client.GetAsync("/api/transactions"))).GetProperty("items").EnumerateArray().ToList();
        public async Task<JsonElement> Account(string name) =>
            (await Json(await Client.GetAsync("/api/accounts"))).EnumerateArray().Single(a => a.GetProperty("name").GetString() == name);
    }

    protected static async Task<JsonElement> Json(HttpResponseMessage res)
    {
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    protected async Task<Rig> SetUpAsync(bool connect = true, params string[] accounts)
    {
        var inbox = new FakeInbox();
        var app = Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton<IMailbox>(inbox);
            s.AddSingleton<IStatementReader, LockedReader>();
        }));
        var email = $"mail-{Guid.NewGuid():N}@example.test";
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Finance-Client", "web");
        (await client.PostAsJsonAsync("/api/auth/register", new { email, password = "correct horse battery staple", displayName = "Ada" })).EnsureSuccessStatusCode();
        foreach (var name in accounts)
            await Json(await client.PostAsJsonAsync("/api/accounts", new { name, institution = name, kind = name == "OPay" ? "wallet" : name == "Bamboo" ? "broker" : "bank", currency = "NGN", mask = "" }));
        var rig = new Rig(app, inbox, client, email);
        if (connect) Assert.Equal("/#/settings/email?connected", await ConnectAsync(rig));
        return rig;
    }

    protected static async Task<string> StartAsync(Rig rig)
    {
        await Json(await rig.Client.PutAsJsonAsync("/api/mail/google", new { clientId = ClientId, clientSecret = ClientSecret }));
        var url = (await Json(await rig.Client.PostAsync("/api/mail/google/connect", null))).GetProperty("url").GetString()!;
        return Regex.Match(url, "state=([^&]+)").Groups[1].Value;
    }

    protected static async Task<string> ConnectAsync(Rig rig)
    {
        var state = await StartAsync(rig);
        var back = await rig.Client.GetAsync($"/api/mail/google/callback?state={state}&code=abc");
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        return back.Headers.Location!.ToString();
    }

    protected static MailAttachment Statement(string rows, bool locked = true) =>
        new("Statement.pdf", "", Convert.ToBase64String(Encoding.UTF8.GetBytes((locked ? "LOCKED" : "") + rows)), 100);
}

public sealed class MailConnectApiTests(AppFactory factory) : MailRig(factory), IClassFixture<AppFactory>
{
    // ------------------------------------------------------------------ connecting

    [Fact]
    public async Task Saved_secrets_are_never_sent_back_and_never_readable_in_the_database()
    {
        var rig = await SetUpAsync(accounts: "UBA");
        var res = await rig.Client.PutAsJsonAsync("/api/mail/banks/uba", new { alerts = true, statements = true, password = PdfPassword });
        var body = await res.Content.ReadAsStringAsync() + await (await rig.Client.GetAsync("/api/mail")).Content.ReadAsStringAsync();
        foreach (var secret in new[] { ClientSecret, Token, PdfPassword }) Assert.DoesNotContain(secret, body, StringComparison.Ordinal);
        Assert.True((await rig.Bank("uba")).GetProperty("hasPassword").GetBoolean());

        await using var scope = rig.App.Services.CreateAsyncScope();
        var links = await scope.ServiceProvider.GetRequiredService<FinanceDbContext>().MailLinks.AsNoTracking().ToListAsync();
        foreach (var l in links)
        {
            Assert.DoesNotContain(ClientSecret, l.ClientSecret, StringComparison.Ordinal);
            Assert.DoesNotContain(Token, l.RefreshToken, StringComparison.Ordinal);
            Assert.All(l.Banks, b => Assert.DoesNotContain(PdfPassword, b.StatementPassword, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Googles_answer_works_once_and_only_in_the_browser_that_asked()
    {
        var rig = await SetUpAsync(connect: false);
        var state = await StartAsync(rig);
        var stranger = rig.App.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
        var stolen = await stranger.GetAsync($"/api/mail/google/callback?state={state}&code=abc");
        Assert.Contains("?problem", stolen.Headers.Location!.ToString(), StringComparison.Ordinal);
        var late = await rig.Client.GetAsync($"/api/mail/google/callback?state={state}&code=abc"); // the stranger's try used it up
        Assert.Contains("?problem", late.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal("off", (await rig.Mail()).GetProperty("status").GetString());

        Assert.Equal("/#/settings/email?connected", await ConnectAsync(rig));
        Assert.True(rig.Inbox.Verifier!.Length >= 43);
        var mail = await rig.Mail();
        Assert.Equal(("connected", "ada@example.test"), (mail.GetProperty("status").GetString(), mail.GetProperty("address").GetString()));
    }

    [Fact]
    public async Task Refusing_at_google_changes_nothing()
    {
        var rig = await SetUpAsync(connect: false);
        var state = await StartAsync(rig);
        var back = await rig.Client.GetAsync($"/api/mail/google/callback?state={state}&error=access_denied");
        Assert.Contains("?problem", back.Headers.Location!.ToString(), StringComparison.Ordinal);
        var mail = await rig.Mail();
        Assert.Equal("off", mail.GetProperty("status").GetString());
        Assert.Contains("permission", mail.GetProperty("problem").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nope", ClientSecret, "clientId")]
    [InlineData(ClientId, "short", "clientSecret")]
    [InlineData(ClientId, null, "clientSecret")]
    public async Task Bad_google_details_are_pointed_out_beside_the_field(string id, string? secret, string field)
    {
        var rig = await SetUpAsync(connect: false);
        var res = await rig.Client.PutAsJsonAsync("/api/mail/google", new { clientId = id, clientSecret = secret });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True((await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task The_inbox_screen_is_for_the_signed_in_browser_only()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.Browser().GetAsync("/api/mail")).StatusCode);
        var key = await Factory.KeyClientAsync(await Factory.SignedInAsync(), readOnly: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await key.GetAsync("/api/mail")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await key.PostAsync("/api/mail/check", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await key.PutAsJsonAsync("/api/mail/banks/uba", new { password = "x" })).StatusCode);
    }

    [Fact]
    public async Task Disconnecting_revokes_the_permission_and_keeps_what_was_imported()
    {
        var rig = await SetUpAsync(accounts: "UBA");
        rig.Inbox.Add("a", 2, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("CREDIT ALERT", "10.00", "GIFT", $"{Stamp(2)} 10:00", "10.00"));
        await rig.CheckAsync();
        var mail = (await Json(await rig.Client.DeleteAsync("/api/mail/google"))).GetProperty("mail");
        Assert.Equal(("off", "", false), (mail.GetProperty("status").GetString(), mail.GetProperty("clientId").GetString(), mail.GetProperty("hasSecret").GetBoolean()));
        Assert.Equal(Token, rig.Inbox.Revoked);
        Assert.Single(await rig.Rows());
    }
}

public sealed class MailImportApiTests(AppFactory factory) : MailRig(factory), IClassFixture<AppFactory>
{
    // ------------------------------------------------------------------ alerts

    [Fact]
    public async Task Alerts_become_transactions_once_and_move_the_balance_and_cash()
    {
        var rig = await SetUpAsync(true, "UBA", "Access Bank", "OPay");
        rig.Inbox.Add("u1", 3, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("CREDIT ALERT", "50,000.00", "TNF-EMPLOYER LTD/salary", $"{Stamp(3)} 09:00", "50,000.00"));
        rig.Inbox.Add("u2", 2, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("DEBIT ALERT", "1,500.00", "MOB/UTO/JANE ROE/lunch", $"{Stamp(2)} 14:01", "48,500.00"));
        rig.Inbox.Add("a1", 2, Emails.AccessFrom, "AccessAlert Transaction Alert [Debit: 2,800.00 NGN]", "accessbankplc.com", Emails.Access("POS PURCHASE", Stamp(2), "7,200.00"));

        await rig.CheckAsync();
        await rig.CheckAsync(); // the overlap finds the same messages again

        var rows = await rig.Rows();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.True(r.GetProperty("fromAlert").GetBoolean()));
        Assert.Equal(48_500m, (await rig.Account("UBA")).GetProperty("balance").GetDecimal());
        Assert.Equal("678", (await rig.Account("Access Bank")).GetProperty("mask").GetString()); // learned from the bank's own mask
        Assert.Equal("", (await rig.Account("UBA")).GetProperty("mask").GetString()); // two visible digits aren't enough
        Assert.Equal(3, rig.Inbox.Opened); // each message is opened once
        var mail = await rig.Mail();
        Assert.Equal(55_700m, mail.GetProperty("cashInAccounts").GetDecimal());
        Assert.Equal(55_700m, mail.GetProperty("cashInApp").GetDecimal());
        Assert.NotEqual(JsonValueKind.Null, mail.GetProperty("checkedAt").ValueKind);
    }

    [Fact]
    public async Task Typed_cash_is_left_alone_when_following_is_off()
    {
        var rig = await SetUpAsync(accounts: "UBA");
        await Json(await rig.Client.PutAsJsonAsync("/api/mail/options", new { followCash = false }));
        rig.Inbox.Add("u1", 1, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("CREDIT ALERT", "9.00", "GIFT", $"{Stamp(1)} 09:00", "9.00"));
        await rig.CheckAsync();
        var mail = await rig.Mail();
        Assert.Equal((0m, 9m), (mail.GetProperty("cashInApp").GetDecimal(), mail.GetProperty("cashInAccounts").GetDecimal()));
    }

    [Fact]
    public async Task Forged_and_foreign_alerts_change_nothing()
    {
        var rig = await SetUpAsync(accounts: "UBA");
        await Json(await rig.Client.PutAsJsonAsync($"/api/accounts/{(await rig.Account("UBA")).GetProperty("id").GetString()}",
            new { name = "UBA", institution = "UBA", kind = "bank", currency = "NGN", mask = "3456" }));
        rig.Inbox.Add("forged", 1, Emails.UbaFrom, "", "evil.example", Emails.Uba("CREDIT ALERT", "1,000,000.00", "GIFT", $"{Stamp(1)} 09:00", "1,000,000.00"));
        rig.Inbox.Add("other", 1, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("CREDIT ALERT", "10.00", "GIFT", $"{Stamp(1)} 09:00", "10.00", account: "2XX..99X"));
        await rig.CheckAsync();
        Assert.Empty(await rig.Rows());
        Assert.Equal(["notTrusted", "otherAccount"], (await rig.Mail()).GetProperty("recent").EnumerateArray().Select(r => r.GetProperty("outcome").GetString()!).Order(StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Without_an_account_to_file_into_nothing_is_opened()
    {
        var rig = await SetUpAsync(true, "Savings");
        rig.Inbox.Add("u1", 1, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("CREDIT ALERT", "10.00", "GIFT", $"{Stamp(1)} 09:00", "10.00"));
        await rig.CheckAsync();
        Assert.Equal(0, rig.Inbox.Opened);
        var id = (await rig.Account("Savings")).GetProperty("id").GetString();
        await Json(await rig.Client.PutAsJsonAsync("/api/mail/banks/uba", new { alerts = true, statements = false, accountId = id }));
        await rig.CheckAsync();
        Assert.Single(await rig.Rows());
    }

    [Fact]
    public async Task A_withdrawn_permission_asks_to_reconnect_and_a_hiccup_does_not()
    {
        var rig = await SetUpAsync(accounts: "UBA");
        rig.Inbox.Fails = new HttpRequestException("down");
        await rig.CheckAsync();
        var mail = await rig.Mail();
        Assert.Equal("connected", mail.GetProperty("status").GetString());
        Assert.NotEqual("", mail.GetProperty("problem").GetString());
        rig.Inbox.Fails = new MailAccessException("Google ended the permission.", reconnect: true);
        await rig.CheckAsync();
        Assert.Equal("reconnect", (await rig.Mail()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Bamboo_deposits_credit_the_card_and_a_statement_settles_it()
    {
        var rig = await SetUpAsync(accounts: "Bamboo");
        string Said(int ago) => Day(ago).ToString("d, MMMM yyyy", CultureInfo.InvariantCulture);
        rig.Inbox.Add("b1", 5, Emails.BambooFrom, "Bamboo Wallet Deposit Completed", "mg.investbamboo.com", Emails.Bamboo("9,850.00", Said(5)));
        rig.Inbox.Add("b2", 1, Emails.BambooFrom, "Bamboo Wallet Deposit Completed", "mg.investbamboo.com", Emails.Bamboo("4,850.00", Said(1)));
        rig.Inbox.Add("b3", 1, Emails.BambooFrom, "Bamboo Wallet Deposit Completed", "evil.example", Emails.Bamboo("1,000,000.00", Said(1)));
        await rig.CheckAsync();
        await rig.CheckAsync();
        Assert.Equal(14_700m, (await rig.Account("Bamboo")).GetProperty("balance").GetDecimal());

        // The statement has the first deposit and a trade. The second deposit came after it and still counts.
        var id = (await rig.Account("Bamboo")).GetProperty("id").GetString();
        var csv = $"Date,Description,Debit,Credit,Balance\n{Day(5):yyyy-MM-dd},Deposit,,9850.00,10000.00\n{Day(3):yyyy-MM-dd},Ngx trade,8000.00,,2000.00\n";
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "file", "bamboo.csv" } };
        await Json(await rig.Client.PostAsync($"/api/accounts/{id}/statements", form));
        Assert.Equal(6_850m, (await rig.Account("Bamboo")).GetProperty("balance").GetDecimal());
        var rows = await rig.Rows();
        Assert.Equal(3, rows.Count);
        Assert.Equal(["investing", "self", "self"], rows.Select(r => r.GetProperty("category").GetString()!).Order(StringComparer.Ordinal));
        var flow = await Json(await rig.Client.GetAsync("/api/cashflow"));
        Assert.Equal(0, flow.GetProperty("totals").GetProperty("transactions").GetInt32()); // counted when it left the bank
    }

    // ------------------------------------------------------------------ statements

    [Fact]
    public async Task A_locked_statement_waits_for_its_password_then_replaces_the_alerts()
    {
        var rig = await SetUpAsync(accounts: "UBA");
        rig.Inbox.Add("u1", 5, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("DEBIT ALERT", "1,500.00", "MOB/UTO/JANE ROE/lunch", $"{Stamp(5)} 14:01", "8,500.00"));
        await rig.CheckAsync();
        Assert.True((await rig.Rows())[0].GetProperty("fromAlert").GetBoolean());

        var rows = $"{Day(6):yyyy-MM-dd}|OPENING GIFT|10000|10000\n{Day(5):yyyy-MM-dd}|MOB UTO JANE ROE|-1500|8500\n{Day(4):yyyy-MM-dd}|CHARGE|-50|8450";
        rig.Inbox.Add("s1", 1, "uba.estatement@ubagroup.com", "MY Bank Statement", "ubagroup.com", "", Statement(rows));
        rig.Inbox.Add("s2", 1, "uba.estatement@ubagroup.com", "MY Bank Statement", "ubagroup.com", "", Statement(rows)); // the bank sends it twice
        await rig.CheckAsync();
        Assert.Equal(2, (await rig.Bank("uba")).GetProperty("locked").GetInt32());
        Assert.Single(await rig.Rows());

        await Json(await rig.Client.PutAsJsonAsync("/api/mail/banks/uba", new { password = "wrong" }));
        await rig.CheckAsync();
        Assert.Equal(2, (await rig.Bank("uba")).GetProperty("locked").GetInt32());

        await Json(await rig.Client.PutAsJsonAsync("/api/mail/banks/uba", new { password = PdfPassword }));
        await rig.CheckAsync();
        var all = await rig.Rows();
        Assert.Equal(3, all.Count);
        Assert.All(all, r => Assert.False(r.GetProperty("fromAlert").GetBoolean()));
        Assert.Equal(0, (await rig.Bank("uba")).GetProperty("locked").GetInt32());
        Assert.Equal(8_450m, (await rig.Account("UBA")).GetProperty("balance").GetDecimal());

        // An alert that turns up late, for days the statement already covers, adds nothing.
        rig.Inbox.Add("u9", 0, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("DEBIT ALERT", "50.00", "SMS CHARGE", $"{Stamp(4)} 18:00", "8,450.00"));
        await rig.CheckAsync();
        Assert.Equal(3, (await rig.Rows()).Count);
    }

    [Fact]
    public async Task Someone_who_owes_you_still_does_when_the_statement_replaces_the_alert()
    {
        var rig = await SetUpAsync(accounts: "UBA");
        rig.Inbox.Add("u1", 5, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("DEBIT ALERT", "1,500.00", "MOB/UTO/JANE ROE/lunch", $"{Stamp(5)} 14:01", "8,500.00"));
        await rig.CheckAsync();
        var alert = (await rig.Rows())[0].GetProperty("id").GetInt64();
        await Json(await rig.Client.PostAsJsonAsync("/api/repayments", new { transactionId = alert, person = "Jane" }));

        await Json(await rig.Client.PutAsJsonAsync("/api/mail/banks/uba", new { password = PdfPassword }));
        rig.Inbox.Add("s1", 1, "uba.estatement@ubagroup.com", "MY Bank Statement", "ubagroup.com", "", Statement($"{Day(6):yyyy-MM-dd}|GIFT|10000|10000\n{Day(5):yyyy-MM-dd}|MOB UTO JANE ROE|-1500|8500"));
        await rig.CheckAsync();
        var line = (await rig.Rows()).Single(r => r.GetProperty("amount").GetDecimal() == -1500m);
        Assert.False(line.GetProperty("fromAlert").GetBoolean());
        var owed = Assert.Single((await Json(await rig.Client.GetAsync("/api/repayments"))).EnumerateArray());
        Assert.Equal(line.GetProperty("id").GetInt64(), owed.GetProperty("transactionId").GetInt64());
    }

    [Fact]
    public async Task Saving_the_account_number_opens_the_statements_that_were_waiting()
    {
        var rig = await SetUpAsync(accounts: "Access Bank");
        rig.Inbox.Add("s1", 1, BankMail.All.First(b => b.Key == "access").StatementFrom!, "Statement", "accessbankplc.com", "", Statement($"{Day(6):yyyy-MM-dd}|GIFT|10000|10000"));
        await rig.CheckAsync();
        Assert.Equal(1, (await rig.Bank("access")).GetProperty("locked").GetInt32());

        var id = (await rig.Account("Access Bank")).GetProperty("id").GetString();
        await Json(await rig.Client.PutAsJsonAsync($"/api/accounts/{id}", new { name = "Access Bank", institution = "Access Bank", kind = "bank", currency = "NGN", number = NumberPassword }));
        Assert.True((await rig.Bank("access")).GetProperty("passwordFromNumber").GetBoolean());
        await rig.CheckAsync();
        Assert.Equal(0, (await rig.Bank("access")).GetProperty("locked").GetInt32());
        Assert.Equal(10_000m, (await rig.Account("Access Bank")).GetProperty("balance").GetDecimal());
    }

    [Fact]
    public async Task A_statement_that_does_not_add_up_is_not_filed_unattended()
    {
        var rig = await SetUpAsync(true, "Access Bank");
        rig.Inbox.Add("s1", 1, "noreply@accessbankplc.com", "November Statement", "accessbankplc.com", "",
            new MailAttachment("s.pdf", "", Convert.ToBase64String(MailParsingTests.TablePdf(90_000m)), 100));
        await rig.CheckAsync();
        Assert.Empty(await rig.Rows());
        Assert.Equal(1, (await rig.Bank("access")).GetProperty("unread").GetInt32());
        rig.Inbox.Add("s2", 0, "noreply@accessbankplc.com", "November Statement", "accessbankplc.com", "",
            new MailAttachment("s.pdf", "", Convert.ToBase64String(MailParsingTests.TablePdf()), 100));
        await rig.CheckAsync();
        Assert.Equal(2, (await rig.Rows()).Count);
        Assert.Equal("6789", (await rig.Account("Access Bank")).GetProperty("mask").GetString());
    }

    [Fact]
    public async Task One_owner_never_sees_anothers_inbox()
    {
        var rig = await SetUpAsync(accounts: "UBA");
        rig.Inbox.Add("u1", 1, Emails.UbaFrom, "", "ubagroup.com", Emails.Uba("CREDIT ALERT", "10.00", "GIFT", $"{Stamp(1)} 09:00", "10.00"));
        await rig.CheckAsync();
        var other = await Factory.SignedInAsync();
        var mail = (await Json(await other.GetAsync("/api/mail"))).GetProperty("mail");
        Assert.Equal(("off", "", 0), (mail.GetProperty("status").GetString(), mail.GetProperty("address").GetString(), mail.GetProperty("recent").GetArrayLength()));
        var foreign = await other.PutAsJsonAsync("/api/mail/banks/uba", new { accountId = (await rig.Account("UBA")).GetProperty("id").GetString() });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
    }
}

public sealed class AccountSettingsApiTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private const string Old = "correct horse battery staple";
    private const string New = "a different long passphrase";

    [Fact]
    public async Task Changing_the_password_needs_the_old_one_and_ends_the_old_one()
    {
        var email = $"p-{Guid.NewGuid():N}@example.test";
        var c = await factory.SignedInAsync(email);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/auth/password", new { current = "wrong", next = New })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/auth/password", new { current = Old, next = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/auth/password", new { current = Old, next = Old })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/api/auth/password", new { current = Old, next = New })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/me")).StatusCode); // this browser stays in
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Browser().PostAsJsonAsync("/api/auth/login", new { email, password = Old })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.Browser().PostAsJsonAsync("/api/auth/login", new { email, password = New })).StatusCode);
    }

    [Fact]
    public async Task An_api_key_cannot_take_the_account_over()
    {
        var key = await factory.KeyClientAsync(await factory.SignedInAsync(), readOnly: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await key.PostAsJsonAsync("/api/auth/password", new { current = Old, next = New })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await key.PutAsJsonAsync("/api/auth/profile", new { displayName = "Eve" })).StatusCode);
    }

    [Fact]
    public async Task A_new_name_shows_at_once()
    {
        var c = await factory.SignedInAsync();
        (await c.PutAsJsonAsync("/api/auth/profile", new { displayName = " Grace " })).EnsureSuccessStatusCode();
        Assert.Equal("Grace", (await (await c.GetAsync("/api/auth/me")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayName").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/auth/profile", new { displayName = " " })).StatusCode);
    }

    [Fact]
    public async Task News_topics_and_hidden_sources_are_kept_and_checked()
    {
        var c = await factory.SignedInAsync();
        var ok = await (await c.PutAsJsonAsync("/api/settings", new { newsTopics = new[] { " Interest  rates ", "interest rates" }, newsMuted = new[] { "Some Site" } })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Interest rates", Assert.Single(ok.GetProperty("settings").GetProperty("newsTopics").EnumerateArray()).GetString());
        Assert.Equal("Some Site", ok.GetProperty("settings").GetProperty("newsMuted")[0].GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/settings", new { newsTopics = new[] { "\" OR site:evil" } })).StatusCode);
    }
}
