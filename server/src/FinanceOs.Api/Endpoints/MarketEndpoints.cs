using System.Security.Claims;
using FinanceOs.Api.Security;
using FinanceOs.Application.Markets;

namespace FinanceOs.Api.Endpoints;

/// <summary>Prices, the NGX index and headlines, kept fresh by the background worker; requests only read memory and the database.</summary>
internal static class MarketEndpoints
{
    public static void MapMarketEndpoints(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api").RequireAuthorization().WithTags("Market");
        read.MapGet("/market", (ClaimsPrincipal u, MarketService s, CancellationToken ct) => s.GetAsync(u.OwnerId(), ct));
        read.MapGet("/market/listed", (MarketService s) => s.GetListed());
        read.MapGet("/news", (ClaimsPrincipal u, MarketService s, CancellationToken ct) => s.GetNewsAsync(u.OwnerId(), ct));

        // Starts a refresh in the background; open sessions hear "market" on the stream when it lands.
        app.MapGroup("/api").RequireAuthorization(PortfolioEndpoints.WritePolicy).WithTags("Market")
            .MapPost("/market/refresh", (IMarketRefresher worker) => TypedResults.Accepted((string?)null, new RefreshDto(worker.RequestRefresh())));
    }

    private sealed record RefreshDto(bool Started);
}
