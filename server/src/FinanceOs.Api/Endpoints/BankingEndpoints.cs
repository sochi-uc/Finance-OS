using System.Security.Claims;
using FinanceOs.Api.Security;
using FinanceOs.Application;
using FinanceOs.Application.Banking;
using FinanceOs.Application.Common;
using Microsoft.AspNetCore.Http.Features;

namespace FinanceOs.Api.Endpoints;

/// <summary>
/// Accounts, statement imports and the Card view. Same rules as the portfolio API: the owner always comes from
/// the authenticated principal, reads need any identity, writes need the write policy. Statement passwords
/// arrive in the multipart body, are used once to open the file, and are never stored or logged.
/// </summary>
internal static class BankingEndpoints
{
    public static void MapBankingEndpoints(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api").RequireAuthorization().WithTags("Banking");
        var write = app.MapGroup("/api").RequireAuthorization(PortfolioEndpoints.WritePolicy).WithTags("Banking");

        read.MapGet("/accounts", (ClaimsPrincipal u, BankingService s, CancellationToken ct) => s.ListAccountsAsync(u.OwnerId(), ct));
        // Browser session only: a key may set a number but never read one back.
        app.MapGroup("/api").RequireAuthorization(PortfolioEndpoints.KeysPolicy).WithTags("Banking")
            .MapGet("/accounts/{id:guid}/number", async (Guid id, ClaimsPrincipal u, BankingService s, CancellationToken ct) =>
                ToHttp(await s.GetNumberAsync(u.OwnerId(), id, ct)));
        write.MapPost("/accounts", async (AccountRequest body, ClaimsPrincipal u, BankingService s, CancellationToken ct) =>
            ToHttp(await s.CreateAccountAsync(Actor(u), body, ct)));
        write.MapPut("/accounts/{id:guid}", async (Guid id, AccountRequest body, ClaimsPrincipal u, BankingService s, CancellationToken ct) =>
            ToHttp(await s.UpdateAccountAsync(Actor(u), id, body, ct)));
        write.MapDelete("/accounts/{id:guid}", async (Guid id, ClaimsPrincipal u, BankingService s, CancellationToken ct) =>
            ToHttp(await s.DeleteAccountAsync(Actor(u), id, ct)));

        // Multipart upload. The app-wide body limit is 2 MB; statements get up to 10 MB on this route only.
        // CSRF is enforced by CsrfGuardMiddleware (custom header + Origin check), so the framework's
        // form antiforgery token is not needed here.
        write.MapPost("/accounts/{id:guid}/statements", async (Guid id, HttpContext ctx, ClaimsPrincipal u, BankingService s, CancellationToken ct) =>
        {
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = BankingService.MaxFileBytes + 64 * 1024;
            if (!ctx.Request.HasFormContentType) return (IResult)Invalid("file", "Send the statement as a file upload.");

            IFormCollection form;
            try
            {
                form = await ctx.Request.ReadFormAsync(ct);
            }
            catch (BadHttpRequestException)
            {
                return Invalid("file", "Statements must be under 10 MB.");
            }
            catch (InvalidDataException)
            {
                return Invalid("file", "The upload was malformed.");
            }

            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0) return Invalid("file", "Choose a statement file.");
            if (file.Length > BankingService.MaxFileBytes) return Invalid("file", "Statements must be under 10 MB.");

            var buffer = new byte[file.Length];
            await using (var stream = file.OpenReadStream())
            {
                await stream.ReadExactlyAsync(buffer, ct);
            }

            var password = form["password"].ToString();
            return ToHttp(await s.ImportStatementAsync(Actor(u), id, Path.GetFileName(file.FileName), buffer,
                string.IsNullOrEmpty(password) ? null : password, ct));
        })
        .DisableAntiforgery();

        read.MapGet("/transactions", async ([AsParameters] TransactionQuery q, ClaimsPrincipal u, BankingService s, CancellationToken ct) =>
            ToHttp(await s.QueryAsync(u.OwnerId(), q, ct)));
        write.MapPut("/transactions/{id:long}/category", async (long id, CategoryRequest body, ClaimsPrincipal u, BankingService s, CancellationToken ct) =>
            ToHttp(await s.RecategoriseAsync(Actor(u), id, body, ct)));

        read.MapGet("/repayments", (ClaimsPrincipal u, RepaymentService s, CancellationToken ct) => s.ListAsync(u.OwnerId(), ct));
        write.MapPost("/repayments", async (RepaymentRequest body, ClaimsPrincipal u, RepaymentService s, CancellationToken ct) =>
            ToHttp(await s.AddAsync(Actor(u), body, ct)));
        write.MapPut("/repayments/{id:guid}", async (Guid id, RepaymentRequest body, ClaimsPrincipal u, RepaymentService s, CancellationToken ct) =>
            ToHttp(await s.UpdateAsync(Actor(u), id, body, ct)));
        write.MapPut("/repayments/{id:guid}/paid", async (Guid id, RepaymentPaidRequest body, ClaimsPrincipal u, RepaymentService s, CancellationToken ct) =>
            ToHttp(await s.MarkAsync(Actor(u), id, body.Paid, ct)));
        write.MapDelete("/repayments/{id:guid}", async (Guid id, ClaimsPrincipal u, RepaymentService s, CancellationToken ct) =>
            ToHttp(await s.RemoveAsync(Actor(u), id, ct)));

        write.MapPost("/transactions/reclassify", async (ClaimsPrincipal u, BankingService s, CancellationToken ct) =>
            ToHttp(await s.ReclassifyAsync(Actor(u), ct)));

        read.MapGet("/cashflow", async (Guid? account, DateOnly? from, DateOnly? to, ClaimsPrincipal u, BankingService s, CancellationToken ct) =>
            ToHttp(await s.GetCashflowAsync(u.OwnerId(), account, from, to, ct)));
        read.MapGet("/reconcile", (ClaimsPrincipal u, BankingService s, CancellationToken ct) => s.GetReconcileAsync(u.OwnerId(), ct));
    }

    private static Actor Actor(ClaimsPrincipal u) => new(u.OwnerId(), u.ActorName());

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static IResult ToHttp<T>(Result<T> r) => r.Error switch
    {
        ErrorKind.None when r.Value is bool => TypedResults.NoContent(),
        ErrorKind.None => TypedResults.Ok(r.Value),
        ErrorKind.NotFound => TypedResults.NotFound(),
        ErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: r.Detail),
        _ => TypedResults.ValidationProblem(r.Errors!),
    };
}
