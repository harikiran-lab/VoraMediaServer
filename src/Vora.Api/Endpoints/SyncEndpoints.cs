using System.Security.Claims;
using Vora.Api.Extensions;
using Vora.Application.Sync;
using Vora.Application.Sync.ViewModels;

namespace Vora.Api.Endpoints;

public static class SyncEndpoints
{
    public static RouteGroupBuilder MapSyncEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/sync").WithTags("Sync & State").RequireAuthorization()
            .AddEndpointFilter<AccountOwnershipFilter>();

        group.MapGet("/profiles/{profileId:guid}/continue-watching", GetContinueWatchingAsync)
            .WithName("ListContinueWatching")
            .Produces<IEnumerable<ContinueWatchingVM>>(StatusCodes.Status200OK);

        group.MapPut("/profiles/{profileId:guid}/continue-watching/{mediaItemId:guid}/hide", HideFromContinueWatchingAsync)
            .RequireOpenableMedia("mediaItemId")
            .WithName("HideFromContinueWatching");

        return group;
    }

    private static async Task<IResult> GetContinueWatchingAsync(Guid profileId, ClaimsPrincipal user, ISyncAndStateManager manager, int limit = 10)
    {
        var feed = await manager.GetContinueWatchingFeedAsync(profileId, user.GetMediaAccessFilter(), limit);
        return Results.Ok(feed);
    }

    private static async Task<IResult> HideFromContinueWatchingAsync(Guid profileId, Guid mediaItemId, ISyncAndStateManager manager)
    {
        await manager.HideFromContinueWatchingAsync(profileId, mediaItemId);
        return Results.NoContent();
    }
}
