using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Text.Json;
using Vora.Api.Extensions;
using Vora.Application.Iptv;
using Vora.Application.Media;
using Vora.Application.Media.Requests;
using Vora.Application.Media.ViewModels;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Requests;
using Vora.Application.Streaming.ViewModels;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Api.Endpoints;

public class ShowtimesLocationDto
{
    public string? Location { get; set; }
}

public class CreateProfileDto
{
    public required string Name { get; set; }
    public string? ProfileImageUrl { get; set; }
    public string? Pin { get; set; }
    public bool HasAllLibraryAccess { get; set; } = true;
    public bool BlockUnratedContent { get; set; } = false;
    public List<Guid> AllowedLibraryIds { get; set; } = new();
    public List<string> AllowedMovieRatings { get; set; } = new();
    public List<string> AllowedTvRatings { get; set; } = new();
    public List<string> AllowedMusicRatings { get; set; } = new();
    public List<ProfileScheduleVM> AccessSchedules { get; set; } = new();
    public bool HasAllIptvAccess { get; set; } = true;
    public List<Guid> AllowedIptvPlaylistIds { get; set; } = new();
    public bool CanAddCustomPodcastFeeds { get; set; } = true;
    public bool? CanRecordLiveTv { get; set; }
    public string? ShowtimesLocation { get; set; }
}

public class UpdateProfileDto : CreateProfileDto
{
}

public class ValidatePinDto
{
    public required string Pin { get; set; }
}

public class ValidatePinResponse
{
    public bool Valid { get; set; }
}

public class UpdateClientSettingsDto
{
    public string? PlaybackPrefs { get; set; }
    public string? IptvPrefsJson { get; set; }
}

public class UpdateIptvPrefsDto
{
    public required string IptvPrefsJson { get; set; }
}

public class IptvPrefsResponse
{
    public string? IptvPrefsJson { get; set; }
}

public class UpdateRadioPrefsDto
{
    public required string RadioPrefsJson { get; set; }
}

public class RadioPrefsResponse
{
    public string? RadioPrefsJson { get; set; }
}

public class NavPrefsResponse
{
    public string? NavPrefsJson { get; set; }
}

public class ClientPlaybackSettingsDto
{
    public int Bitrate { get; set; }
    public int MaxResolution { get; set; }
    public int MaxAudioChannels { get; set; }
    public int SeekStepSeconds { get; set; } = 10;
    public int SkipBackSeconds { get; set; } = 10;
    public int SkipForwardSeconds { get; set; } = 30;
    public int VolumeStepPercent { get; set; } = 5;

    // Each defaults to true so a profile whose stored blob predates the field
    // keeps that sound on: System.Text.Json leaves an absent property at its
    // initializer, and the empty-blob path returns a fresh instance. That holds
    // per field, so a blob written when only the first two existed still gets
    // the third switched on.
    public bool SoundOnClick { get; set; } = true;
    public bool SoundOnNavOpen { get; set; } = true;
    public bool SoundOnMove { get; set; } = true;

    // Ask before Back on the home screen closes the app. Defaults to true for
    // the same reason as the sounds: a blob from before the field reads as on.
    public bool ConfirmExit { get; set; } = true;
    public bool AutoPlayTrailers { get; set; } = true;
    public ContinueWatchingTiles ContinueWatchingTiles { get; set; }
    public bool TitleLogos { get; set; } = true;
}

public class UpdateNavPrefsDto
{
    public required string NavPrefsJson { get; set; }
}

public class UpdateDiscoveryLayoutDto
{
    public required string DiscoveryLayoutJson { get; set; }
}

public class DiscoveryLayoutResponse
{
    public string? DiscoveryLayoutJson { get; set; }
}

public class UpdateHomeLayoutDto
{
    public string LayoutJson { get; set; } = string.Empty;
}

public class HomeLayoutResponse
{
    public string? HomeLayoutJson { get; set; }
}

public static class ProfileEndpoints
{
    public static IEndpointRouteBuilder MapProfileEndpoints(this IEndpointRouteBuilder routes)
    {
        MapManagedProfileEndpoints(routes);
        MapDevicePreferenceEndpoints(routes);
        return routes;
    }

    private static void MapManagedProfileEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/users").WithTags("Profiles").RequireAuthorization()
            .AddEndpointFilter<AccountOwnershipFilter>();

        group.MapPost("/{userId:guid}/profiles", CreateProfileAsync)
            .WithName("CreateProfile")
            .Produces(StatusCodes.Status201Created);

        group.MapPost("/profiles/{profileId:guid}/validate-pin", ValidatePinAsync)
            .WithName("ValidateProfilePin")
            .RequireRateLimiting(VoraRateLimitPolicies.AuthStrict)
            .Produces<ValidatePinResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPut("/profiles/{profileId:guid}", UpdateProfileAsync)
            .WithName("UpdateProfile")
            .Produces(StatusCodes.Status204NoContent);
        group.MapDelete("/profiles/{profileId:guid}", DeleteProfileAsync)
            .WithName("DeleteProfile")
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/profiles/me/live-tv-permissions", GetMyLiveTvPermissionsAsync)
            .WithName("GetMyLiveTvPermissions")
            .Produces<LiveTvPermissionsVM>(StatusCodes.Status200OK);
        group.MapGet("/profiles/me/showtimes-location", GetMyShowtimesLocationAsync)
            .WithName("GetMyShowtimesLocation")
            .Produces<ShowtimesLocationDto>(StatusCodes.Status200OK);
        group.MapPut("/profiles/me/showtimes-location", SaveMyShowtimesLocationAsync)
            .WithName("SaveMyShowtimesLocation")
            .Produces<ShowtimesLocationDto>(StatusCodes.Status200OK);

        group.MapPut("/profiles/{profileId:guid}/showtimes-location", AdminSetShowtimesLocationAsync)
            .RequireAuthorization("AdminOnly")
            .Produces<ShowtimesLocationDto>(StatusCodes.Status200OK);

        group.MapGet("/profiles/{profileId:guid}/client-settings", GetProfileClientSettingsAsync)
            .RequireAuthorization("AdminOnly")
            .WithName("GetProfileClientSettings")
            .Produces<ClientSettingsVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapPut("/profiles/{profileId:guid}/client-settings", SaveProfileClientSettingsAsync)
            .RequireAuthorization("AdminOnly")
            .WithName("SaveProfileClientSettings")
            .Produces<ClientSettingsVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/profiles/{profileId:guid}/device-settings", GetProfileDeviceSettingsAsync)
            .RequireAuthorization("AdminOnly")
            .WithName("GetProfileDeviceSettings")
            .Produces<List<ProfileDeviceVM>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapPut("/profiles/{profileId:guid}/device-settings", SaveProfileDeviceSettingsAsync)
            .RequireAuthorization("AdminOnly")
            .WithName("SaveProfileDeviceSettings")
            .Produces<List<ProfileDeviceVM>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/profiles/{profileId:guid}/viewing-history", GetViewingHistoryAsync)
            .RequireAuthorization("AdminOnly")
            .WithName("GetProfileViewingHistory")
            .Produces<ViewingHistoryVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapPost("/profiles/{profileId:guid}/viewing-history/clear", ClearViewingHistoryAsync)
            .RequireAuthorization("AdminOnly")
            .WithName("ClearProfileViewingHistory")
            .Produces<ClearedViewingHistoryVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        // The account that owns the profile (AccountOwnershipFilter), so a parent
        // can switch it off for a child's profile.
        group.MapPut("/profiles/{profileId:guid}/ai-playlists", SetAiPlaylistsAsync)
            .WithName("SetProfileAiPlaylists")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/profiles/me/playback-preferences", GetMyPlaybackPreferencesAsync)
            .WithName("GetMyPlaybackPreferences")
            .Produces<PlaybackPreferencesVM>(StatusCodes.Status200OK);
        group.MapPut("/profiles/me/playback-preferences", SaveMyPlaybackPreferencesAsync)
            .WithName("SaveMyPlaybackPreferences")
            .Produces<PlaybackPreferencesVM>(StatusCodes.Status200OK);

        group.MapGet("/profiles/me/library-sort", GetMyLibrarySortAsync)
            .WithName("GetMyLibrarySort")
            .Produces<LibrarySortVM>(StatusCodes.Status200OK);
        group.MapPut("/profiles/me/library-sort", SaveMyLibrarySortAsync)
            .WithName("SaveMyLibrarySort")
            .Produces<LibrarySortVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/profiles/me/track-preferences", GetMyTrackPreferencesAsync)
            .WithName("GetMyTrackPreferences")
            .Produces<TrackPreferencesVM>(StatusCodes.Status200OK);
        group.MapPut("/profiles/me/track-preferences", SaveMyTrackPreferencesAsync)
            .WithName("SaveMyTrackPreferences")
            .Produces<TrackPreferencesVM>(StatusCodes.Status200OK);

        group.MapGet("/profiles/{profileId:guid}/radio-prefs", GetProfileRadioPrefsAsync)
            .WithName("GetProfileRadioPrefs")
            .Produces<RadioPrefsResponse>(StatusCodes.Status200OK);
        group.MapPut("/profiles/{profileId:guid}/radio-prefs", SaveProfileRadioPrefsAsync)
            .WithName("SaveProfileRadioPrefs")
            .Produces(StatusCodes.Status204NoContent);
    }

    private static void MapDevicePreferenceEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/users/profiles/{profileId:guid}/devices/{deviceId}")
            .WithTags("Profile Device Preferences")
            .RequireAuthorization()
            .AddEndpointFilter<AccountOwnershipFilter>();

        group.MapGet("/nav", GetNavPrefsAsync)
            .WithName("GetNavPrefs")
            .Produces<NavPrefsResponse>(StatusCodes.Status200OK);
        group.MapPut("/nav", SaveNavPrefsAsync)
            .WithName("SaveNavPrefs")
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/iptv", GetIptvPrefsAsync)
            .WithName("GetIptvPrefs")
            .Produces<IptvPrefsResponse>(StatusCodes.Status200OK);
        group.MapPut("/iptv", SaveIptvPrefsAsync)
            .WithName("SaveIptvPrefs")
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/radio", GetRadioPrefsAsync)
            .WithName("GetRadioPrefs")
            .Produces<RadioPrefsResponse>(StatusCodes.Status200OK);
        group.MapPut("/radio", SaveRadioPrefsAsync)
            .WithName("SaveRadioPrefs")
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/playback", GetPlaybackPrefsAsync)
            .WithName("GetPlaybackPrefs")
            .Produces<ClientPlaybackSettingsDto>(StatusCodes.Status200OK);

        group.MapGet("/discovery-layout", GetDiscoveryLayoutAsync)
            .WithName("GetDiscoveryLayout")
            .Produces<DiscoveryLayoutResponse>(StatusCodes.Status200OK);
        group.MapPut("/discovery-layout", SaveDiscoveryLayoutAsync)
            .WithName("SaveDiscoveryLayout")
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/home-layout", GetHomeLayoutAsync)
            .WithName("GetHomeLayout")
            .Produces<HomeLayoutResponse>(StatusCodes.Status200OK);
        group.MapPut("/home-layout", SaveHomeLayoutAsync)
            .WithName("SaveHomeLayout")
            .Produces(StatusCodes.Status204NoContent);

        group.MapPut("/settings", SaveClientSettingsAsync)
            .WithName("SaveClientSettings");
    }

    private static async Task<bool> ManagesProfilesAsync(ClaimsPrincipal user, Guid accountId, IUserManager manager) =>
        user.IsAdmin()
        || user.GetProfileId() is Guid profileId && await manager.IsMainProfileAsync(accountId, profileId);

    private static async Task<IResult> CreateProfileAsync(Guid userId, [FromBody] CreateProfileDto request, ClaimsPrincipal user, IUserManager manager)
    {
        if (!await ManagesProfilesAsync(user, userId, manager)) return Results.Forbid();

        var profileId = await manager.CreateManagedProfileAsync(
            userId,
            request.Name,
            request.ProfileImageUrl,
            request.Pin,
            request.AllowedMovieRatings,
            request.AllowedTvRatings,
            request.AllowedMusicRatings,
            request.HasAllLibraryAccess,
            request.BlockUnratedContent,
            request.AllowedLibraryIds,
            request.HasAllIptvAccess,
            request.AllowedIptvPlaylistIds,
            request.AccessSchedules,
            request.CanAddCustomPodcastFeeds,
            request.CanRecordLiveTv ?? false,
            request.ShowtimesLocation);

        return Results.Created($"/api/users/{userId}", new { ProfileId = profileId });
    }

    private static async Task<IResult> ValidatePinAsync(Guid profileId, [FromBody] ValidatePinDto request, IUserManager manager)
    {
        var isValid = await manager.ValidateProfilePinAsync(profileId, request.Pin);
        return isValid
            ? Results.Ok(new ValidatePinResponse { Valid = true })
            : Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Incorrect PIN", detail: "That PIN does not match this profile.");
    }

    private static async Task<IResult> UpdateProfileAsync(Guid profileId, [FromBody] UpdateProfileDto request, ClaimsPrincipal user, IUserManager manager)
    {
        if (user.GetAccountId() is not Guid accountId) return Results.Unauthorized();
        if (!await ManagesProfilesAsync(user, accountId, manager))
        {
            if (user.GetProfileId() != profileId) return Results.Forbid();
            await manager.UpdateOwnProfileDetailsAsync(profileId, request.Name, request.ProfileImageUrl, request.Pin);
            return Results.NoContent();
        }

        await manager.UpdateManagedProfileAsync(
            profileId,
            request.Name,
            request.ProfileImageUrl,
            request.Pin,
            request.AllowedMovieRatings,
            request.AllowedTvRatings,
            request.AllowedMusicRatings,
            request.HasAllLibraryAccess,
            request.BlockUnratedContent,
            request.AllowedLibraryIds,
            request.HasAllIptvAccess,
            request.AllowedIptvPlaylistIds,
            request.AccessSchedules,
            request.CanAddCustomPodcastFeeds,
            request.CanRecordLiveTv,
            request.ShowtimesLocation);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteProfileAsync(Guid profileId, ClaimsPrincipal user, IUserManager manager)
    {
        if (user.GetAccountId() is not Guid accountId) return Results.Unauthorized();
        if (!await ManagesProfilesAsync(user, accountId, manager)) return Results.Forbid();

        await manager.DeleteManagedProfileAsync(profileId);
        return Results.NoContent();
    }

    private static async Task<IResult> GetMyShowtimesLocationAsync(HttpContext ctx, IUserManager manager)
    {
        var profileId = ctx.User.GetProfileId();
        if (!profileId.HasValue) return Results.Unauthorized();
        var location = await manager.GetShowtimesLocationAsync(profileId.Value);
        return Results.Ok(new ShowtimesLocationDto { Location = location });
    }

    private static async Task<IResult> GetMyLiveTvPermissionsAsync(HttpContext ctx, IDvrManager dvr)
    {
        var profileId = ctx.User.GetProfileId();
        if (!profileId.HasValue) return Results.Unauthorized();
        return Results.Ok(await dvr.GetPermissionsAsync(profileId.Value));
    }

    private static async Task<IResult> SaveMyShowtimesLocationAsync(HttpContext ctx, [FromBody] ShowtimesLocationDto body, IUserManager manager)
    {
        var profileId = ctx.User.GetProfileId();
        if (!profileId.HasValue) return Results.Unauthorized();
        await manager.SaveShowtimesLocationAsync(profileId.Value, body.Location);
        return Results.Ok(new ShowtimesLocationDto { Location = string.IsNullOrWhiteSpace(body.Location) ? null : body.Location.Trim() });
    }

    private static async Task<IResult> GetViewingHistoryAsync(Guid profileId, IUserMediaStateManager manager)
    {
        var history = await manager.GetViewingHistoryAsync(profileId);
        return history is null ? Results.NotFound() : Results.Ok(history);
    }

    private static async Task<IResult> ClearViewingHistoryAsync(Guid profileId, [FromBody] ClearViewingHistoryRequest body, IUserMediaStateManager manager)
    {
        try
        {
            var cleared = await manager.ClearViewingHistoryAsync(profileId, body);
            return cleared is null ? Results.NotFound() : Results.Ok(cleared);
        }
        catch (ArgumentException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static async Task<IResult> AdminSetShowtimesLocationAsync(Guid profileId, [FromBody] ShowtimesLocationDto body, IUserManager manager)
    {
        try
        {
            await manager.SaveShowtimesLocationAsync(profileId, body.Location);
            return Results.Ok(new ShowtimesLocationDto { Location = string.IsNullOrWhiteSpace(body.Location) ? null : body.Location.Trim() });
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { Message = ex.Message });
        }
    }

    private static async Task<IResult> SetAiPlaylistsAsync(Guid profileId, [FromBody] AiPlaylistsSettingRequest request, ClaimsPrincipal user, IUserManager manager)
    {
        if (user.GetAccountId() is not Guid accountId) return Results.Unauthorized();
        if (user.GetProfileId() != profileId && !await ManagesProfilesAsync(user, accountId, manager)) return Results.Forbid();

        try
        {
            await manager.SetAiMusicPlaylistsEnabledAsync(profileId, request.Enabled);
            return Results.NoContent();
        }
        catch (InvalidOperationException)
        {
            return Results.NotFound();
        }
    }

    private static async Task<IResult> GetMyPlaybackPreferencesAsync(HttpContext ctx, IUserManager manager)
    {
        var profileId = ctx.User.GetProfileId();
        if (!profileId.HasValue) return Results.Unauthorized();
        var prefs = await manager.GetPlaybackPreferencesAsync(profileId.Value);
        return Results.Ok(prefs);
    }

    private static async Task<IResult> SaveMyPlaybackPreferencesAsync(HttpContext ctx, [FromBody] PlaybackPreferencesVM body, IUserManager manager)
    {
        var profileId = ctx.User.GetProfileId();
        if (!profileId.HasValue) return Results.Unauthorized();
        var saved = await manager.SavePlaybackPreferencesAsync(profileId.Value, body);
        return Results.Ok(saved);
    }

    private static async Task<IResult> GetMyLibrarySortAsync(HttpContext ctx, IUserManager manager)
    {
        var profileId = ctx.User.GetProfileId();
        if (!profileId.HasValue) return Results.Unauthorized();
        return Results.Ok(await manager.GetLibrarySortAsync(profileId.Value));
    }

    private static async Task<IResult> SaveMyLibrarySortAsync(HttpContext ctx, [FromBody] LibrarySortVM body, IUserManager manager)
    {
        var profileId = ctx.User.GetProfileId();
        if (!profileId.HasValue) return Results.Unauthorized();
        return Results.Ok(await manager.SaveLibrarySortAsync(profileId.Value, body));
    }

    private static async Task<IResult> GetProfileClientSettingsAsync(Guid profileId, IProfileClientSettingsManager manager) =>
        Results.Ok(await manager.GetAsync(profileId));

    private static async Task<IResult> SaveProfileClientSettingsAsync(Guid profileId, [FromBody] SaveClientSettingsRequest body, IProfileClientSettingsManager manager) =>
        Results.Ok(await manager.SaveAsync(profileId, body));

    private static async Task<IResult> GetProfileDeviceSettingsAsync(Guid profileId, IProfileDeviceSettingsManager manager) =>
        Results.Ok(await manager.ListAsync(profileId));

    private static async Task<IResult> SaveProfileDeviceSettingsAsync(Guid profileId, [FromBody] SaveProfileDeviceSettingsRequest body, IProfileDeviceSettingsManager manager) =>
        Results.Ok(await manager.SaveAsync(profileId, body));

    private static async Task<IResult> GetMyTrackPreferencesAsync(HttpContext ctx, ITrackPreferenceManager manager)
    {
        var profileId = ctx.User.GetProfileId();
        if (!profileId.HasValue) return Results.Unauthorized();
        return Results.Ok(await manager.GetAsync(profileId.Value));
    }

    private static async Task<IResult> SaveMyTrackPreferencesAsync(HttpContext ctx, [FromBody] SaveTrackPreferencesRequest body, ITrackPreferenceManager manager)
    {
        var profileId = ctx.User.GetProfileId();
        if (!profileId.HasValue) return Results.Unauthorized();
        return Results.Ok(await manager.SaveAsync(profileId.Value, body));
    }

    private static async Task<IResult> GetNavPrefsAsync(Guid profileId, string deviceId, IUserManager manager)
    {
        var json = await manager.GetProfileDeviceNavPrefsAsync(profileId, deviceId);
        return Results.Ok(new NavPrefsResponse { NavPrefsJson = json });
    }

    private static async Task<IResult> SaveNavPrefsAsync(Guid profileId, string deviceId, [FromBody] UpdateNavPrefsDto request, IUserManager manager)
    {
        await manager.SaveProfileDeviceNavPrefsAsync(profileId, deviceId, request.NavPrefsJson);
        return Results.NoContent();
    }

    private static async Task<IResult> GetIptvPrefsAsync(Guid profileId, string deviceId, IUserManager manager, IChannelFavoritesManager favorites)
    {
        var json = await manager.GetProfileDeviceIptvPrefsAsync(profileId, deviceId);
        return Results.Ok(new IptvPrefsResponse { IptvPrefsJson = await favorites.MergeTvFavoritesAsync(profileId, json) });
    }

    private static async Task<IResult> SaveIptvPrefsAsync(Guid profileId, string deviceId, [FromBody] UpdateIptvPrefsDto request, IUserManager manager, IChannelFavoritesManager favorites)
    {
        var prefs = await favorites.SyncTvFavoritesAsync(profileId, request.IptvPrefsJson);
        var existingPlayback = await manager.GetProfileDevicePlaybackPrefsAsync(profileId, deviceId) ?? string.Empty;
        await manager.SaveProfileDeviceSettingsAsync(profileId, deviceId, existingPlayback, prefs);
        return Results.NoContent();
    }

    private static async Task<IResult> GetRadioPrefsAsync(Guid profileId, string deviceId, IUserManager manager, IChannelFavoritesManager favorites)
    {
        var json = await manager.GetProfileDeviceRadioPrefsAsync(profileId, deviceId);
        return Results.Ok(new RadioPrefsResponse { RadioPrefsJson = await favorites.MergeRadioFavoritesAsync(profileId, json) });
    }

    private static async Task<IResult> GetProfileRadioPrefsAsync(Guid profileId, IUserManager manager, IChannelFavoritesManager favorites)
    {
        var json = await manager.GetProfileRadioPrefsAsync(profileId);
        return Results.Ok(new RadioPrefsResponse { RadioPrefsJson = await favorites.MergeRadioFavoritesAsync(profileId, json) });
    }

    private static async Task<IResult> SaveProfileRadioPrefsAsync(Guid profileId, [FromBody] UpdateRadioPrefsDto request, IUserManager manager, IChannelFavoritesManager favorites)
    {
        try
        {
            var prefs = await favorites.SyncRadioFavoritesAsync(profileId, request.RadioPrefsJson);
            await manager.SaveProfileRadioPrefsAsync(profileId, prefs);
            return Results.NoContent();
        }
        catch (InvalidOperationException)
        {
            return Results.NotFound();
        }
    }

    private static async Task<IResult> SaveRadioPrefsAsync(Guid profileId, string deviceId, [FromBody] UpdateRadioPrefsDto request, IUserManager manager, IChannelFavoritesManager favorites)
    {
        var prefs = await favorites.SyncRadioFavoritesAsync(profileId, request.RadioPrefsJson);
        await manager.SaveProfileDeviceRadioPrefsAsync(profileId, deviceId, prefs);
        return Results.NoContent();
    }

    private static async Task<IResult> GetPlaybackPrefsAsync(Guid profileId, string deviceId, IProfileDeviceSettingsManager manager)
    {
        var playback = await manager.GetPlaybackAsync(profileId, deviceId);
        return Results.Ok(new ClientPlaybackSettingsDto
        {
            Bitrate = playback.Settings.Bitrate,
            MaxResolution = playback.Settings.MaxResolution,
            MaxAudioChannels = playback.MaxAudioChannels,
            SeekStepSeconds = playback.Settings.SkipBackSeconds,
            SkipBackSeconds = playback.Settings.SkipBackSeconds,
            SkipForwardSeconds = playback.Settings.SkipForwardSeconds,
            VolumeStepPercent = playback.Settings.VolumeStepPercent,
            SoundOnClick = playback.Settings.SoundOnClick,
            SoundOnNavOpen = playback.Settings.SoundOnNavOpen,
            SoundOnMove = playback.Settings.SoundOnMove,
            ConfirmExit = playback.Settings.ConfirmExit,
            AutoPlayTrailers = playback.Settings.AutoPlayTrailers,
            ContinueWatchingTiles = playback.Settings.ContinueWatchingTiles,
            TitleLogos = playback.Settings.TitleLogos
        });
    }

    private static async Task<IResult> GetDiscoveryLayoutAsync(Guid profileId, string deviceId, IUserManager manager)
    {
        var json = await manager.GetProfileDeviceDiscoveryLayoutAsync(profileId, deviceId);
        return Results.Ok(new DiscoveryLayoutResponse { DiscoveryLayoutJson = json });
    }

    private static async Task<IResult> SaveDiscoveryLayoutAsync(Guid profileId, string deviceId, [FromBody] UpdateDiscoveryLayoutDto request, IUserManager manager)
    {
        await manager.SaveProfileDeviceDiscoveryLayoutAsync(profileId, deviceId, request.DiscoveryLayoutJson);
        return Results.NoContent();
    }

    private static async Task<IResult> GetHomeLayoutAsync(Guid profileId, string deviceId, IUserManager manager)
    {
        var layout = await manager.GetProfileDeviceHomeLayoutAsync(profileId, deviceId);
        return Results.Ok(new HomeLayoutResponse { HomeLayoutJson = layout });
    }

    private static async Task<IResult> SaveHomeLayoutAsync(Guid profileId, string deviceId, [FromBody] UpdateHomeLayoutDto request, IUserManager manager)
    {
        await manager.SaveProfileDeviceHomeLayoutAsync(profileId, deviceId, request.LayoutJson);
        return Results.NoContent();
    }

    private static async Task<IResult> SaveClientSettingsAsync(Guid profileId, string deviceId, [FromBody] UpdateClientSettingsDto request, IUserManager manager, IChannelFavoritesManager favorites)
    {
        var iptvPrefs = request.IptvPrefsJson == null ? null : await favorites.SyncTvFavoritesAsync(profileId, request.IptvPrefsJson);
        await manager.SaveProfileDeviceSettingsAsync(profileId, deviceId, request.PlaybackPrefs, iptvPrefs);
        return Results.NoContent();
    }
}
