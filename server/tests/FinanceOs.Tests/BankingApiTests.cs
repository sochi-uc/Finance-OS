using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FinanceOs.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceOs.Tests;

/// <summary>End-to-end through the real pipeline: auth, CSRF guard, upload limits, import, analysis.</summary>
public sealed class BankingApiTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private const string Csv = "Date,Description,Debit,Credit,Balance\n" +
                               "2026-11-02,TNF-EMPLOYER LTD/salary,,100000.00,100000.00\n" +
                               "2026-11-03,MOB/UTO/JANE ROE/smoothie,1500.00,,98500.00\n" +
                               "2026-11-03,FGN STAMP DUTY/S1 ON 02-NOV-26 FOR ACCOUNT,50.00,,98450.00\n" +
                               "2026-11-10,MOB/UTO/JANE ROE/smoothie,1500.00,,96950.00\n";

    private static async Task<JsonElement> Json(HttpResponseMessage res)
    {
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string> CreateAccount(HttpClient c, string mask = "") =>
        (await Json(await c.PostAsJsonAsync("/api/accounts", new { name = "Main", institution = "Test Bank", kind = "bank", currency = "NGN", mask })))
        .GetProperty("id").GetString()!;

    private static MultipartFormDataContent Upload(string content, string name = "statement.csv", string? password = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", name);
        if (password is not null) form.Add(new StringContent(password), "password");
        return form;
    }

    [Fact]
    public async Task Import_categorises_and_reimport_adds_nothing()
    {
        var c = await factory.SignedInAsync();
        var id = await CreateAccount(c);

        var first = await Json(await c.PostAsync($"/api/accounts/{id}/statements", Upload(Csv)));
        Assert.Equal(4, first.GetProperty("added").GetInt32());
        Assert.True(first.GetProperty("verified").GetBoolean());

        var again = await Json(await c.PostAsync($"/api/accounts/{id}/statements", Upload(Csv)));
        Assert.Equal(0, again.GetProperty("added").GetInt32());
        Assert.Equal(4, again.GetProperty("skipped").GetInt32());

        var page = await Json(await c.GetAsync($"/api/transactions?account={id}&category=fees"));
        Assert.Equal(1, page.GetProperty("total").GetInt32());

        var accounts = await Json(await c.GetAsync("/api/accounts"));
        Assert.Equal(96_950m, accounts[0].GetProperty("balance").GetDecimal());
        Assert.Equal(4, accounts[0].GetProperty("transactions").GetInt32());
    }

    [Fact]
    public async Task Cashflow_and_reconcile_describe_the_imported_money()
    {
        var c = await factory.SignedInAsync();
        var id = await CreateAccount(c);
        await Json(await c.PostAsync($"/api/accounts/{id}/statements", Upload(Csv)));

        var flow = await Json(await c.GetAsync("/api/cashflow"));
        Assert.Equal(100_000m, flow.GetProperty("totals").GetProperty("in").GetDecimal());
        Assert.Equal(3_050m, flow.GetProperty("totals").GetProperty("spending").GetDecimal());
        Assert.Equal(50m, flow.GetProperty("fees").GetProperty("total").GetDecimal());
        Assert.True(flow.GetProperty("insights").GetArrayLength() > 0);

        var rec = await Json(await c.GetAsync("/api/reconcile"));
        Assert.Equal(96_950m, rec.GetProperty("ngn").GetProperty("inAccounts").GetDecimal());
        Assert.Equal(96_950m, rec.GetProperty("ngn").GetProperty("difference").GetDecimal());
        Assert.Contains(rec.GetProperty("checks").EnumerateArray(), x => x.GetProperty("status").GetString() == "fail");
    }

    [Fact]
    public async Task Remembering_a_category_refiles_every_matching_transaction()
    {
        var c = await factory.SignedInAsync();
        var id = await CreateAccount(c);
        await Json(await c.PostAsync($"/api/accounts/{id}/statements", Upload(Csv)));

        var page = await Json(await c.GetAsync($"/api/transactions?account={id}&q=smoothie"));
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        var txId = page.GetProperty("items")[0].GetProperty("id").GetInt64();

        var res = await Json(await c.PutAsJsonAsync($"/api/transactions/{txId}/category", new { category = "giving", remember = true }));
        Assert.Equal(1, res.GetProperty("alsoUpdated").GetInt32());

        var giving = await Json(await c.GetAsync($"/api/transactions?category=giving"));
        Assert.Equal(2, giving.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Resorting_keeps_manual_choices_and_reports_what_it_checked()
    {
        var c = await factory.SignedInAsync();
        var id = await CreateAccount(c);
        await Json(await c.PostAsync($"/api/accounts/{id}/statements", Upload(Csv)));
        var stamp = (await Json(await c.GetAsync($"/api/transactions?account={id}&category=fees"))).GetProperty("items")[0].GetProperty("id").GetInt64();
        await Json(await c.PutAsJsonAsync($"/api/transactions/{stamp}/category", new { category = "bills", remember = false }));

        var r = await Json(await c.PostAsJsonAsync("/api/transactions/reclassify", new { }));
        Assert.Equal(4, r.GetProperty("checked").GetInt32());
        Assert.Equal(0, r.GetProperty("changed").GetInt32());
        var bills = await Json(await c.GetAsync($"/api/transactions?account={id}&category=bills"));
        Assert.Equal(1, bills.GetProperty("total").GetInt32()); // the manual choice survived the re-sort
    }

    [Fact]
    public async Task Another_users_account_is_invisible_and_untouchable()
    {
        var alice = await factory.SignedInAsync();
        var bob = await factory.SignedInAsync();
        var id = await CreateAccount(alice);

        Assert.Equal(0, (await Json(await bob.GetAsync("/api/accounts"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/accounts/{id}/statements", Upload(Csv))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/accounts/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/cashflow?account={id}")).StatusCode);
    }

    [Fact]
    public async Task Read_only_keys_cannot_import()
    {
        var owner = await factory.SignedInAsync();
        var id = await CreateAccount(owner);
        var reader = await factory.KeyClientAsync(owner, readOnly: true);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync($"/api/accounts/{id}/statements", Upload(Csv))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/cashflow")).StatusCode);
    }

    [Fact]
    public async Task Uploads_need_the_csrf_header()
    {
        var c = await factory.SignedInAsync();
        var id = await CreateAccount(c);
        c.DefaultRequestHeaders.Remove("X-Finance-Client");
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/api/accounts/{id}/statements", Upload(Csv))).StatusCode);
    }

    [Fact]
    public async Task Wrong_files_and_wrong_accounts_are_refused_with_field_errors()
    {
        var c = await factory.SignedInAsync();
        var id = await CreateAccount(c, mask: "1234");

        var txt = await c.PostAsync($"/api/accounts/{id}/statements", Upload("hello", "notes.txt"));
        Assert.Equal(HttpStatusCode.BadRequest, txt.StatusCode);
        Assert.Contains("file", await txt.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var fakePdf = await c.PostAsync($"/api/accounts/{id}/statements", Upload("%PDF-1.4 not really", "s.pdf"));
        Assert.Equal(HttpStatusCode.BadRequest, fakePdf.StatusCode);
    }

    [Fact]
    public async Task Oversized_uploads_are_rejected()
    {
        var c = await factory.SignedInAsync();
        var id = await CreateAccount(c);
        var big = "Date,Description,Debit,Credit,Balance\n" + new string('x', 11 * 1024 * 1024);
        var res = await c.PostAsync($"/api/accounts/{id}/statements", Upload(big));
        Assert.True(res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge, res.StatusCode.ToString());
    }

    [Fact]
    public async Task Bad_queries_are_validation_errors_not_crashes()
    {
        var c = await factory.SignedInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/transactions?category=nonsense")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/transactions?direction=sideways")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/cashflow?from=2026-12-01&to=2026-01-01")).StatusCode);
        var page = await Json(await c.GetAsync("/api/transactions?limit=100000"));
        Assert.Equal(200, page.GetProperty("limit").GetInt32());
    }

    [Fact]
    public async Task Readiness_reports_each_dependency()
    {
        var res = await factory.Browser().GetAsync("/healthz/ready");
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Healthy", body.GetProperty("checks").GetProperty("database").GetProperty("status").GetString());
    }

    // ------------------------------------------------------------------ account numbers

    [Fact]
    public async Task An_account_number_is_sealed_and_only_a_browser_reads_it_back()
    {
        const string number = "0123456789";
        var c = await factory.SignedInAsync();
        var saved = await c.PostAsJsonAsync("/api/accounts", new { name = "Broker", institution = "Test", kind = "broker", currency = "NGN", number = "0123 456-789", chn = "c000 111222ab", depositNumber = "98765 43210", depositBank = "Test Bank" });
        Assert.DoesNotContain(number, await saved.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var account = await Json(saved);
        var id = account.GetProperty("id").GetString();
        Assert.Equal(("6789", true), (account.GetProperty("mask").GetString(), account.GetProperty("hasNumber").GetBoolean()));
        var read = await Json(await c.GetAsync($"/api/accounts/{id}/number"));
        Assert.Equal((number, "C000111222AB"), (read.GetProperty("number").GetString(), read.GetProperty("chn").GetString()));
        Assert.Equal(("9876543210", "Test Bank"), (read.GetProperty("depositNumber").GetString(), read.GetProperty("depositBank").GetString()));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var row = scope.ServiceProvider.GetRequiredService<FinanceDbContext>().Accounts.Single(a => a.Id == Guid.Parse(id!));
            Assert.DoesNotContain(number, row.SealedNumber, StringComparison.Ordinal);
            Assert.DoesNotContain("111222", row.SealedChn, StringComparison.Ordinal);
            Assert.DoesNotContain("9876543210", row.SealedDeposit, StringComparison.Ordinal);
        }

        var secret = (await Json(await c.PostAsJsonAsync("/api/keys", new { name = "bot", readOnly = false }))).GetProperty("secret").GetString();
        using var bot = factory.CreateClient();
        bot.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        Assert.Equal(HttpStatusCode.OK, (await bot.GetAsync("/api/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bot.GetAsync($"/api/accounts/{id}/number")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await factory.SignedInAsync()).GetAsync($"/api/accounts/{id}/number")).StatusCode);

        var body = new { name = "Broker", institution = "Test", kind = "broker", currency = "NGN" };
        Assert.True((await Json(await c.PutAsJsonAsync($"/api/accounts/{id}", body))).GetProperty("hasNumber").GetBoolean()); // left out keeps it
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"/api/accounts/{id}", new { body.name, body.institution, body.kind, number = "12ab" })).StatusCode);
        Assert.False((await Json(await c.PutAsJsonAsync($"/api/accounts/{id}", new { body.name, body.institution, body.kind, number = "", depositNumber = "" }))).GetProperty("hasNumber").GetBoolean());
    }

    // ------------------------------------------------------------------ to be paid back

    [Fact]
    public async Task A_payment_can_be_owed_paid_and_outlives_its_account()
    {
        var c = await factory.SignedInAsync();
        var id = await CreateAccount(c);
        await Json(await c.PostAsync($"/api/accounts/{id}/statements", Upload(Csv)));
        var rows = (await Json(await c.GetAsync("/api/transactions"))).GetProperty("items").EnumerateArray().ToList();
        var lunch = rows.First(r => r.GetProperty("amount").GetDecimal() == -1500m).GetProperty("id").GetInt64();
        var salary = rows.First(r => r.GetProperty("amount").GetDecimal() > 0).GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/repayments", new { transactionId = salary, person = "Mum" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/repayments", new { transactionId = lunch, person = "Mum", amount = 1501 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/repayments", new { transactionId = lunch, person = " " })).StatusCode);
        var owed = await Json(await c.PostAsJsonAsync("/api/repayments", new { transactionId = lunch, person = " Mum " }));
        Assert.Equal(("Mum", 1500m), (owed.GetProperty("person").GetString(), owed.GetProperty("amount").GetDecimal()));
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/api/repayments", new { transactionId = lunch, person = "Dad" })).StatusCode);
        await Json(await c.PostAsJsonAsync("/api/repayments", new { person = "Dad", what = "Fuel", amount = 200 }));

        var stranger = await factory.SignedInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync("/api/repayments", new { transactionId = lunch, person = "Mum" })).StatusCode);
        var key = owed.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsJsonAsync($"/api/repayments/{key}/paid", new { paid = true })).StatusCode);

        Assert.NotEqual(JsonValueKind.Null, (await Json(await c.PutAsJsonAsync($"/api/repayments/{key}/paid", new { paid = true }))).GetProperty("paidOn").ValueKind);
        (await c.DeleteAsync($"/api/accounts/{id}")).EnsureSuccessStatusCode();
        var list = (await Json(await c.GetAsync("/api/repayments"))).EnumerateArray().ToList();
        Assert.Equal(["Dad", "Mum"], list.Select(r => r.GetProperty("person").GetString()!)); // still owed first
        Assert.Equal(JsonValueKind.Null, list[1].GetProperty("transactionId").ValueKind);
    }
}
