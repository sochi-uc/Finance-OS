using System.Security.Claims;
using FinanceOs.Api.Security;
using FinanceOs.Application.Notices;

namespace FinanceOs.Api.Endpoints;

/// <summary>What the owner should know today, and the dividends that arrived.</summary>
internal static class NoticeEndpoints
{
    public static void MapNoticeEndpoints(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api").RequireAuthorization().WithTags("Notices");
        var write = app.MapGroup("/api").RequireAuthorization(PortfolioEndpoints.WritePolicy).WithTags("Notices");

        read.MapGet("/notices", (ClaimsPrincipal u, NoticeService s, CancellationToken ct) => s.GetAsync(u.OwnerId(), ct));
        read.MapGet("/dividends", (ClaimsPrincipal u, NoticeService s, CancellationToken ct) => s.GetDividendsAsync(u.OwnerId(), ct));
        write.MapPost("/notices/seen", async (NoticeKeysRequest body, ClaimsPrincipal u, NoticeService s, CancellationToken ct) =>
        {
            await s.MarkAsync(u.OwnerId(), body.Keys, dismiss: false, ct);
            return TypedResults.NoContent();
        });
        write.MapPost("/notices/dismiss", async (NoticeKeysRequest body, ClaimsPrincipal u, NoticeService s, CancellationToken ct) =>
        {
            await s.MarkAsync(u.OwnerId(), body.Keys, dismiss: true, ct);
            return TypedResults.NoContent();
        });
    }
}
