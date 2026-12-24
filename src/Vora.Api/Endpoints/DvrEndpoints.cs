using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Iptv;
using Vora.Application.Iptv.ViewModels;
using Vora.Domain.Entities.Iptv;

namespace Vora.Api.Endpoints;

public class ScheduleRecordingDto
{
    public Guid ProfileId { get; set; }
    public Guid ChannelId { get; set; }
    public required string Title { get; set; }
    public string? ProgramId { get; set; }
    public bool IsSeries { get; set; }
    public int KeepMaxEpisodes { get; set; }
}

public static class DvrEndpoints
{
    public static RouteGroupBuilder MapDvrEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/iptv/dvr").WithTags("DVR").RequireAuthorization().RequireFeature(FeatureGate.Dvr)
            .AddEndpointFilter<AccountOwnershipFilter>();

        group.MapGet("/sessions/{profileId:guid}", GetSessionsAsync)
            .WithName("GetDvrSessions")
            .Produces<IEnumerable<IptvRecordingSessionVM>>(StatusCodes.Status200OK);
        group.MapPost("/schedule", ScheduleRecordingAsync)
            .WithName("ScheduleDvrRecording")
            .Produces<ScheduleRecordingResponse>(StatusCodes.Status200OK);
        group.MapDelete("/sessions/{sessionId:guid}", DeleteSessionAsync)
            .WithName("DeleteDvrSession");
        group.MapPost("/sessions/{sessionId:guid}/stop", StopSessionAsync)
            .WithName("StopDvrSession");
        group.MapDelete("/series/{sessionId:guid}", CancelSeriesAsync)
            .WithName("CancelDvrSeries");

        return group;
    }

    private static async Task<IResult> GetSessionsAsync(Guid profileId, ClaimsPrincipal user, IIptvRepository repo)
    {
        if (!user.IsAdmin() && user.GetProfileId() != profileId) return Results.Forbid();
        if (!await LiveTvPermissions.CanRecordAsync(repo, profileId)) return Results.Ok(Array.Empty<IptvRecordingSessionVM>());

        var sessions = await repo.GetSessionsForProfileAsync(profileId);

        var viewModels = sessions.Select(IptvRecordingSessionVM.FromEntity);

        return Results.Ok(viewModels);
    }

    private static async Task<IResult> ScheduleRecordingAsync(
        [FromBody] ScheduleRecordingDto request,
        ClaimsPrincipal user,
        IDvrManager dvrManager,
        IIptvRepository repo)
    {
        var profileId = user.GetProfileId();
        if (profileId == null)
        {
            return Results.Unauthorized();
        }

        try
        {
            if (!await HasDvrQuotaCapacityAsync(profileId.Value, repo))
            {
                return Results.BadRequest("DVR storage quota exceeded. Please delete older recordings to free up space.");
            }

            var schedule = await dvrManager.ScheduleRecordingAsync(
                profileId.Value,
                request.ChannelId,
                request.Title,
                request.ProgramId,
                request.IsSeries,
                request.KeepMaxEpisodes);

            return Results.Ok(new ScheduleRecordingResponse
            {
                Id = schedule.Id,
                Title = schedule.Title,
                ChannelId = schedule.ChannelId,
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Forbid();
        }
        catch (NothingToRecordException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    private static async Task<IResult> DeleteSessionAsync(Guid sessionId, ClaimsPrincipal user, IIptvRepository repo, IDvrManager dvrManager)
    {
        if (!await CallerOwnsSessionAsync(user, sessionId, repo)) return Results.Forbid();
        await dvrManager.DeleteRecordingAsync(sessionId);
        return Results.NoContent();
    }

    private static async Task<IResult> StopSessionAsync(Guid sessionId, ClaimsPrincipal user, IIptvRepository repo, IDvrManager dvrManager)
    {
        if (!await CallerOwnsSessionAsync(user, sessionId, repo)) return Results.Forbid();
        await dvrManager.StopRecordingAsync(sessionId);
        return Results.NoContent();
    }

    private static async Task<IResult> CancelSeriesAsync(Guid sessionId, ClaimsPrincipal user, IIptvRepository repo, IDvrManager dvrManager)
    {
        if (!await CallerOwnsSessionAsync(user, sessionId, repo)) return Results.Forbid();
        await dvrManager.CancelSeriesAsync(sessionId);
        return Results.NoContent();
    }

    private static async Task<bool> CallerOwnsSessionAsync(ClaimsPrincipal user, Guid sessionId, IIptvRepository repo)
    {
        if (user.IsAdmin()) return true;
        var session = await repo.GetSessionByIdAsync(sessionId);
        return session != null && CallerOwnsSession(user, session);
    }

    internal static bool CallerOwnsSession(ClaimsPrincipal user, IptvRecordingSession session)
    {
        if (user.IsAdmin()) return true;
        var profileId = user.GetProfileId();
        return profileId != null && session.Schedule?.ProfileId == profileId.Value;
    }

    private static async Task<bool> HasDvrQuotaCapacityAsync(Guid profileId, IIptvRepository repo)
    {
        var profile = await repo.GetUserProfileAsync(profileId);
        if (profile == null)
        {
            return true;
        }

        var owner = await repo.GetUserWithQuotaAsync(profile.UserId);
        if (owner.DvrStorageQuotaBytes <= 0)
        {
            return true;
        }

        var currentUsage = await repo.GetDvrUsageBytesAsync(owner.Id);
        return currentUsage < owner.DvrStorageQuotaBytes;
    }
}
