using System.Security.Claims;
using FinanceOs.Api.Security;
using FinanceOs.Application;
using FinanceOs.Application.Common;
using FinanceOs.Application.Mail;

namespace FinanceOs.Api.Endpoints;

/// <summary>
/// The "Bank email" screen. Browser session only: an API key can neither see nor change the link to the inbox.
/// Secrets go in and never come back out; replies only say whether one is saved.
/// </summary>
internal static class MailEndpoints
{
    private const string CallbackPath = "/api/mail/google/callback";

    public static void MapMailEndpoints(this IEndpointRouteBuilder app)
    {
        var mail = app.MapGroup("/api/mail").RequireAuthorization(PortfolioEndpoints.KeysPolicy).WithTags("Bank email");

        mail.MapGet("/", async (HttpRequest req, ClaimsPrincipal u, MailService s, CancellationToken ct) =>
            new MailView(await s.GetAsync(u.OwnerId(), ct), CallbackUrl(req)));
        mail.MapPut("/google", async (MailClientRequest body, HttpRequest req, ClaimsPrincipal u, MailService s, CancellationToken ct) =>
            ToHttp(await s.SetClientAsync(Actor(u), body, ct), req));
        mail.MapDelete("/google", async (HttpRequest req, ClaimsPrincipal u, MailService s, CancellationToken ct) =>
            ToHttp(await s.DisconnectAsync(Actor(u), ct), req));
        mail.MapPut("/banks/{key}", async (string key, MailBankRequest body, HttpRequest req, ClaimsPrincipal u, MailService s, CancellationToken ct) =>
            ToHttp(await s.SetBankAsync(Actor(u), key, body, ct), req));
        mail.MapPut("/options", async (MailOptionsRequest body, HttpRequest req, ClaimsPrincipal u, MailService s, CancellationToken ct) =>
            ToHttp(await s.SetOptionsAsync(Actor(u), body, ct), req));
        mail.MapPost("/check", (ClaimsPrincipal u, IMailChecker checker) => TypedResults.Ok(new CheckDto(checker.RequestCheck(u.OwnerId()))));

        mail.MapPost("/google/connect", async (HttpContext http, ClaimsPrincipal u, MailService s, CancellationToken ct) =>
        {
            var r = await s.StartAsync(u.OwnerId(), CallbackUrl(http.Request), ct);
            if (r.Value is not { } start) return (IResult)TypedResults.ValidationProblem(r.Errors!);
            // Ties Google's answer to this browser. Lax, because the answer arrives as a link from Google.
            http.Response.Cookies.Append(CookieName(http.Request), start.BrowserKey, Cookie(http.Request, TimeSpan.FromMinutes(10)));
            return TypedResults.Ok(new ConnectDto(start.Url));
        });

        // Google sends the browser back here. The session cookie is SameSite=Strict, so it isn't on this request; the
        // single-use state and the cookie set above say whose sign-in it is.
        app.MapGet(CallbackPath, async (string? state, string? code, HttpContext http, MailService s, CancellationToken ct) =>
        {
            var name = CookieName(http.Request);
            var connected = await s.FinishAsync(state, http.Request.Cookies[name], code, ct);
            http.Response.Cookies.Delete(name, Cookie(http.Request, null));
            return TypedResults.Redirect(connected ? "/#/settings/email?connected" : "/#/settings/email?problem");
        }).AllowAnonymous().RequireRateLimiting(AuthEndpoints.RateLimitPolicy).WithTags("Bank email");
    }

    public sealed record MailView(MailDto Mail, string CallbackUrl);
    private sealed record ConnectDto(Uri Url);
    private sealed record CheckDto(bool Started);

    /// <summary>The host was already checked against AllowedHosts, so this can only be one of the server's own addresses.</summary>
    private static string CallbackUrl(HttpRequest r) => $"{r.Scheme}://{r.Host}{CallbackPath}";

    private static string CookieName(HttpRequest r) => r.IsHttps ? "__Host-fos-google" : "fos-google";

    private static CookieOptions Cookie(HttpRequest r, TimeSpan? life) =>
        new() { HttpOnly = true, Secure = r.IsHttps, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = life, IsEssential = true };

    private static Actor Actor(ClaimsPrincipal u) => new(u.OwnerId(), u.ActorName());

    private static IResult ToHttp(Result<MailDto> r, HttpRequest req) => r.Error switch
    {
        ErrorKind.None => TypedResults.Ok(new MailView(r.Value!, CallbackUrl(req))),
        ErrorKind.NotFound => TypedResults.NotFound(),
        ErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: r.Detail),
        _ => TypedResults.ValidationProblem(r.Errors!),
    };
}
