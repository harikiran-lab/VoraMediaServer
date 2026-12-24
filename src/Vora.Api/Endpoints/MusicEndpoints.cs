using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Extensions;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Application.Media.Requests;
using Vora.Application.Media.ViewModels;
using Vora.Application.Search.ViewModels;
using Vora.Application.Settings;
using Vora.Application.SmartLists.ViewModels;
using Vora.Application.Streaming;
using Vora.Application.Tasks;
using Vora.Plugins.Dtos;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Api.Endpoints;

public static class MusicEndpoints
{
    private const int DefaultTopTracks = 10;

    private const string StreamTokenScope = "music";
    private static readonly TimeSpan StreamTokenTtl = TimeSpan.FromHours(6);

    public static IEndpointRouteBuilder MapMusicEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/music").WithTags("Music");

        group.MapGet("/artists", GetArtistsAsync)
            .RequireAuthorization()
            .WithName("ListArtists")
            .Produces<IEnumerable<ArtistVM>>(StatusCodes.Status200OK);
        group.MapGet("/artists/{artistId:guid}", GetArtistDetailAsync)
            .RequireAuthorization()
            .WithName("GetArtistDetail")
            .Produces<ArtistDetailVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/artists/{artistId:guid}/tracks", GetArtistTracksAsync)
            .RequireAuthorization()
            .WithName("ListArtistTracks")
            .Produces<IEnumerable<ArtistTrackVM>>(StatusCodes.Status200OK);
        // The flat, immediately playable list at the top of an artist page.
        // Separate from /tracks, which stays the whole discography in album order
        // because Play Artist and Shuffle Artist need exactly that.
        //
        // limit defaults to 10 and is CLAMPED to 50. Saying so here because the
        // clamp is otherwise invisible: asking for 500 returns 50 with nothing in
        // the response to explain the difference.
        group.MapGet("/artists/{artistId:guid}/top-tracks", GetArtistTopTracksAsync)
            .RequireAuthorization()
            .WithName("ListArtistTopTracks")
            .Produces<IEnumerable<ArtistTrackVM>>(StatusCodes.Status200OK);
        group.MapGet("/albums/{albumId:guid}", GetAlbumDetailAsync)
            .RequireAuthorization()
            .WithName("GetAlbumDetail")
            .Produces<AlbumDetailVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPut("/artists/{artistId:guid}", UpdateArtistAsync).RequireAuthorization();
        group.MapPut("/albums/{albumId:guid}", UpdateAlbumAsync).RequireAuthorization();
        group.MapPut("/tracks/{trackId:guid}", UpdateTrackAsync).RequireAuthorization();

        // Sets every track on the album and locks each, as a hand edit of one
        // track does. Explicit, Clean, or none; anything else is refused.
        group.MapPut("/albums/{albumId:guid}/content-rating", SetAlbumContentRatingAsync)
            .RequireAuthorization()
            .WithName("SetAlbumContentRating")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/artists/{artistId:guid}/artwork/upload", UploadArtistArtworkAsync).RequireAuthorization("AdminOnly").DisableAntiforgery()
            .Produces<UploadedImageResponse>(StatusCodes.Status200OK);
        group.MapPost("/albums/{albumId:guid}/artwork/upload", UploadAlbumArtworkAsync).RequireAuthorization("AdminOnly").DisableAntiforgery()
            .Produces<UploadedImageResponse>(StatusCodes.Status200OK);
        group.MapPost("/artists/{artistId:guid}/background/upload", UploadArtistBackgroundAsync).RequireAuthorization("AdminOnly").DisableAntiforgery()
            .Produces<UploadedImageResponse>(StatusCodes.Status200OK);
        group.MapPost("/albums/{albumId:guid}/background/upload", UploadAlbumBackgroundAsync).RequireAuthorization("AdminOnly").DisableAntiforgery()
            .Produces<UploadedImageResponse>(StatusCodes.Status200OK);
        group.MapPost("/artists/{artistId:guid}/banner/upload", UploadArtistBannerAsync).RequireAuthorization("AdminOnly").DisableAntiforgery()
            .Produces<UploadedImageResponse>(StatusCodes.Status200OK);
        group.MapPost("/artists/{artistId:guid}/clearlogo/upload", UploadArtistClearLogoAsync).RequireAuthorization("AdminOnly").DisableAntiforgery()
            .Produces<UploadedImageResponse>(StatusCodes.Status200OK);
        group.MapPost("/albums/{albumId:guid}/discart/upload", UploadAlbumDiscArtAsync).RequireAuthorization("AdminOnly").DisableAntiforgery()
            .Produces<UploadedImageResponse>(StatusCodes.Status200OK);

        group.MapGet("/artists/{artistId:guid}/artwork/suggestions", GetArtistArtworkSuggestionsAsync).RequireAuthorization()
            .Produces<IEnumerable<MusicArtworkResult>>(StatusCodes.Status200OK);
        group.MapGet("/albums/{albumId:guid}/artwork/suggestions", GetAlbumArtworkSuggestionsAsync).RequireAuthorization()
            .Produces<IEnumerable<MusicArtworkResult>>(StatusCodes.Status200OK);

        group.MapPost("/artists/{artistId:guid}/artwork/refresh", RefreshArtistArtworkAsync).RequireAuthorization()
            .Produces<ArtworkRefreshResponse>(StatusCodes.Status200OK);
        group.MapPost("/albums/{albumId:guid}/artwork/refresh", RefreshAlbumArtworkAsync).RequireAuthorization()
            .Produces<ArtworkRefreshResponse>(StatusCodes.Status200OK);

        group.MapPost("/tracks/{trackId:guid}/play", GetMusicStreamUrlAsync)
            .RequireAuthorization()
            .WithName("GetMusicStreamUrl")
            .Produces<MusicStreamUrlResponse>(StatusCodes.Status200OK);

        group.MapGet("/tracks/{trackId:guid}/stream", StreamTrackAsync).AllowAnonymous();

        group.MapGet("/search", SearchMusicAsync)
            .RequireAuthorization()
            .WithName("SearchMusic")
            .Produces<IEnumerable<MusicSearchResultVM>>(StatusCodes.Status200OK);

        group.MapPost("/tracks/{trackId:guid}/like", LikeTrackAsync)
            .RequireAuthorization()
            .WithName("LikeTrack")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);
        group.MapDelete("/tracks/{trackId:guid}/like", UnlikeTrackAsync)
            .RequireAuthorization()
            .WithName("UnlikeTrack")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/likes", GetLikedTracksAsync)
            .RequireAuthorization()
            .WithName("GetLikedTracks")
            .Produces<LikedTracksVM>(StatusCodes.Status200OK);

        group.MapPut("/albums/{albumId:guid}/rating", SetAlbumRatingAsync)
            .RequireAuthorization()
            .WithName("SetAlbumRating")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        group.MapPut("/artists/{artistId:guid}/rating", SetArtistRatingAsync)
            .RequireAuthorization()
            .WithName("SetArtistRating")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/tracks/{trackId:guid}/info", GetTrackInfoAsync)
            .RequireAuthorization()
            .WithName("GetTrackInfo")
            .Produces<TrackInfoVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/tracks/{trackId:guid}/lyrics", GetTrackLyricsAsync)
            .RequireAuthorization()
            .WithName("GetTrackLyrics")
            .Produces<TrackLyricsVM>(StatusCodes.Status200OK);

        group.MapPost("/tracks/{trackId:guid}/played", RecordTrackPlayAsync).RequireAuthorization()
            .Produces<RecordPlayResponse>(StatusCodes.Status200OK);
        group.MapPost("/tracks/{trackId:guid}/now-playing", UpdateNowPlayingAsync).RequireAuthorization();
        group.MapGet("/history/recent", GetRecentlyPlayedAsync)
            .RequireAuthorization()
            .WithName("ListRecentlyPlayedTracks")
            .Produces<IEnumerable<ArtistTrackVM>>(StatusCodes.Status200OK);
        group.MapGet("/history/recently-played", GetRecentlyPlayedItemsAsync)
            .RequireAuthorization()
            .WithName("ListRecentlyPlayedItems")
            .Produces<IEnumerable<RecentlyPlayedItemVM>>(StatusCodes.Status200OK);
        group.MapPut("/resume", SaveResumeAsync)
            .RequireAuthorization()
            .WithName("SaveMusicResumePoint")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/resume", GetResumeItemsAsync)
            .RequireAuthorization()
            .WithName("ListMusicResumeItems")
            .Produces<IEnumerable<MusicResumeItemVM>>(StatusCodes.Status200OK);
        group.MapGet("/continue-listening", GetContinueListeningAsync)
            .RequireAuthorization()
            .WithName("ListContinueListening")
            .Produces<IEnumerable<SmartListEntryVM>>(StatusCodes.Status200OK);
        group.MapGet("/resume/queue", GetResumeQueueAsync)
            .RequireAuthorization()
            .WithName("GetMusicResumeQueue")
            .Produces<MusicResumeQueueVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/history/top-tracks", GetTopTracksAsync)
            .RequireAuthorization()
            .WithName("ListTopTracks")
            .Produces<IEnumerable<ArtistTrackVM>>(StatusCodes.Status200OK);
        group.MapGet("/history/top-artists", GetTopArtistsAsync)
            .RequireAuthorization()
            .WithName("ListTopArtists")
            .Produces<IEnumerable<ArtistVM>>(StatusCodes.Status200OK);
        group.MapGet("/albums/recent", GetRecentlyAddedAlbumsAsync)
            .RequireAuthorization()
            .WithName("ListRecentAlbums")
            .Produces<IEnumerable<AlbumVM>>(StatusCodes.Status200OK);
        group.MapGet("/albums", GetAlbumsAsync)
            .RequireAuthorization()
            .WithName("ListAlbums")
            .Produces<AlbumPageVM>(StatusCodes.Status200OK);

        group.MapGet("/scrobbling", GetScrobblingStatusAsync).RequireAuthorization()
            .WithName("GetScrobblingStatus")
            .Produces<ScrobblingStatusVM>(StatusCodes.Status200OK);
        group.MapPut("/listenbrainz/link", LinkListenBrainzAsync).RequireAuthorization()
            .WithName("LinkListenBrainz")
            .Produces<ListenBrainzLinkVM>(StatusCodes.Status200OK);
        group.MapDelete("/listenbrainz/link", UnlinkListenBrainzAsync).RequireAuthorization()
            .WithName("UnlinkListenBrainz");
        group.MapPost("/lastfm/auth/start", StartLastFmAuthAsync).RequireAuthorization()
            .Produces<LastFmAuthStartVM>(StatusCodes.Status200OK);
        group.MapPost("/lastfm/auth/complete", CompleteLastFmAuthAsync).RequireAuthorization()
            .Produces<LastFmAuthCompleteResponse>(StatusCodes.Status200OK);
        group.MapDelete("/lastfm/auth", DisconnectLastFmAsync).RequireAuthorization();

        group.MapGet("/recommendations/mixes", GetMixesAsync)
            .RequireAuthorization()
            .WithName("ListProfileMixes")
            .Produces<IEnumerable<GeneratedMixSummaryVM>>(StatusCodes.Status200OK);
        group.MapGet("/recommendations/mixes/{mixId:guid}", GetMixDetailAsync)
            .RequireAuthorization()
            .WithName("GetMixDetail")
            .Produces<GeneratedMixDetailVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        // Keep a mix: a new playlist of its songs, in order, that the profile owns
        // and that no refresh will change. Only songs the profile may hear.
        group.MapPost("/recommendations/mixes/{mixId:guid}/save", SaveMixAsPlaylistAsync)
            .RequireAuthorization()
            .WithName("SaveMixAsPlaylist")
            .Produces<Vora.Application.Playlists.ViewModels.CreatePlaylistResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/recommendations/because-you-played", GetBecauseYouPlayedAsync)
            .RequireAuthorization()
            .WithName("ListBecauseYouPlayed")
            .Produces<IEnumerable<BecauseYouPlayedRowVM>>(StatusCodes.Status200OK);
        group.MapPost("/recommendations/refresh", RefreshRecommendationsAsync).RequireAuthorization();

        group.MapPost("/recommendations/radio", StartRadioAsync).RequireAuthorization()
            .Produces<RadioQueueVM>(StatusCodes.Status200OK);
        group.MapPost("/recommendations/radio/extend", ExtendRadioAsync).RequireAuthorization()
            .Produces<RadioQueueVM>(StatusCodes.Status200OK);

        group.MapGet("/stations", GetStationsAsync).RequireAuthorization()
            .Produces<IEnumerable<StationVM>>(StatusCodes.Status200OK);
        group.MapPost("/stations", CreateStationAsync).RequireAuthorization()
            .Produces<StationVM>(StatusCodes.Status200OK);
        group.MapDelete("/stations/{stationId:guid}", DeleteStationAsync).RequireAuthorization();
        group.MapPost("/stations/{stationId:guid}/play", TouchStationAsync).RequireAuthorization();

        group.MapGet("/recommendations/year-recap", GetYearRecapAsync)
            .RequireAuthorization()
            .WithName("GetYearRecap")
            .Produces<YearRecapVM>(StatusCodes.Status200OK);
        group.MapGet("/recommendations/years", GetYearsWithHistoryAsync)
            .RequireAuthorization()
            .WithName("ListYearsWithHistory")
            .Produces<IEnumerable<int>>(StatusCodes.Status200OK);

        group.MapGet("/artists/{artistId:guid}/similar", GetSimilarArtistsAsync).RequireAuthorization()
            .Produces<IEnumerable<ArtistVM>>(StatusCodes.Status200OK);
        group.MapGet("/artists/{artistId:guid}/also-played", GetCoPlayedArtistsAsync).RequireAuthorization()
            .Produces<IEnumerable<ArtistVM>>(StatusCodes.Status200OK);

        group.MapGet("/genres", GetGenresAsync)
            .RequireAuthorization()
            .WithName("ListGenres")
            .Produces<IEnumerable<GenreSummaryVM>>(StatusCodes.Status200OK);
        group.MapGet("/genres/{genre}", GetGenreContentAsync)
            .RequireAuthorization()
            .WithName("GetGenreContent")
            .Produces<GenreContentVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/moods", GetMoodsAsync)
            .RequireAuthorization()
            .WithName("ListMoods")
            .Produces<IEnumerable<MoodSummaryVM>>(StatusCodes.Status200OK);
        group.MapGet("/moods/{mood}/tracks", GetMoodTracksAsync)
            .RequireAuthorization()
            .WithName("GetMoodTracks")
            .Produces<MoodTracksVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/moods/{mood}/shuffle", GetMoodShuffleAsync)
            .RequireAuthorization()
            .WithName("ShuffleMood")
            .Produces<IEnumerable<ArtistTrackVM>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/folders", GetMusicFolderAsync)
            .RequireAuthorization()
            .WithName("GetMusicFolder")
            .Produces<MusicFolderVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/folders/tracks", GetMusicFolderTracksAsync)
            .RequireAuthorization()
            .WithName("ListMusicFolderTracks")
            .Produces<IEnumerable<ArtistTrackVM>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/playback/heartbeat", HeartbeatAsync).RequireAuthorization();
        group.MapPost("/playback/stop", StopPlaybackAsync).RequireAuthorization();
        group.MapGet("/playback/active", GetActivePlaybackAsync).RequireAuthorization()
            .Produces<IEnumerable<ServerPlaybackSessionVM>>(StatusCodes.Status200OK);

        var adminGroup = routes.MapGroup("/api/admin/music").WithTags("AdminMusic").RequireAuthorization("AdminOnly");
        adminGroup.MapGet("/history", GetAdminMusicHistoryAsync)
            .Produces<AdminMusicHistoryVM>(StatusCodes.Status200OK);
        adminGroup.MapGet("/summary", GetAdminMusicSummaryAsync)
            .Produces<AdminMusicSummaryVM>(StatusCodes.Status200OK);

        return routes;
    }

    private static async Task<IResult> GetAdminMusicHistoryAsync(
        [FromQuery] Guid? profileId,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] string? search,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        ClaimsPrincipal user,
        IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        var result = await manager.GetAdminMusicHistoryAsync(
            profileId,
            from.AsUtc(),
            to.AsUtc(),
            string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            page ?? 1,
            pageSize ?? 50);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetAdminMusicSummaryAsync(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        ClaimsPrincipal user,
        IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        var summary = await manager.GetAdminMusicSummaryAsync(from.AsUtc(), to.AsUtc());
        return Results.Ok(summary);
    }

    private static async Task<IResult> SearchMusicAsync([FromQuery] string? q, [FromQuery] int? limit, ClaimsPrincipal user, IMusicManager manager)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2)
        {
            return Results.Ok(Array.Empty<object>());
        }
        var results = await manager.SearchAsync(q.Trim(), user.GetMusicAccessFilter(), limit ?? 30);
        return Results.Ok(results);
    }

    private static async Task<IResult> RefreshArtistArtworkAsync(Guid artistId, [FromQuery] bool? force, ClaimsPrincipal user, IMusicManager manager, CancellationToken cancellationToken)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        var url = await manager.RefreshArtistArtworkFromProvidersAsync(artistId, force ?? true, cancellationToken);
        return Results.Ok(new ArtworkRefreshResponse { Updated = url != null, ArtworkUrl = url });
    }

    private static async Task<IResult> RefreshAlbumArtworkAsync(Guid albumId, [FromQuery] bool? force, ClaimsPrincipal user, IMusicManager manager, CancellationToken cancellationToken)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        var url = await manager.RefreshAlbumArtworkFromProvidersAsync(albumId, force ?? true, cancellationToken);
        return Results.Ok(new ArtworkRefreshResponse { Updated = url != null, ArtworkUrl = url });
    }

    private static async Task<IResult> UpdateArtistAsync(Guid artistId, [FromBody] UpdateArtistRequest request, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        var ok = await manager.UpdateArtistAsync(artistId, request);
        return ok ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> UpdateAlbumAsync(Guid albumId, [FromBody] UpdateAlbumRequest request, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        var ok = await manager.UpdateAlbumAsync(albumId, request);
        return ok ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> UpdateTrackAsync(Guid trackId, [FromBody] UpdateTrackRequest request, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        if (!MusicContentRating.TryNormalize(request.ContentRating, out _)) return InvalidMusicRating();
        var ok = await manager.UpdateTrackAsync(trackId, request);
        return ok ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> SetAlbumContentRatingAsync(Guid albumId, [FromBody] SetAlbumContentRatingRequest request, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        if (!MusicContentRating.TryNormalize(request.ContentRating, out var rating)) return InvalidMusicRating();
        var ok = await manager.SetAlbumContentRatingAsync(albumId, rating);
        return ok ? Results.NoContent() : Results.NotFound();
    }

    private static IResult InvalidMusicRating() => Results.ValidationProblem(new Dictionary<string, string[]>
    {
        ["contentRating"] = new[] { "A music rating is Explicit, Clean, or empty for none." }
    });

    private static async Task<IResult> UploadArtistArtworkAsync(Guid artistId, IFormFile file, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        if (file == null || file.Length == 0) return Results.BadRequest(new { error = "No file uploaded." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var url = await manager.SaveArtistArtworkAsync(artistId, ms.ToArray(), file.FileName);
        return url == null ? Results.NotFound() : Results.Ok(new UploadedImageResponse { Url = url });
    }

    private static async Task<IResult> UploadAlbumArtworkAsync(Guid albumId, IFormFile file, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        if (file == null || file.Length == 0) return Results.BadRequest(new { error = "No file uploaded." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var url = await manager.SaveAlbumArtworkAsync(albumId, ms.ToArray(), file.FileName);
        return url == null ? Results.NotFound() : Results.Ok(new UploadedImageResponse { Url = url });
    }

    private static async Task<IResult> UploadArtistBackgroundAsync(Guid artistId, IFormFile file, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        if (file == null || file.Length == 0) return Results.BadRequest(new { error = "No file uploaded." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var url = await manager.SaveArtistBackgroundAsync(artistId, ms.ToArray(), file.FileName);
        return url == null ? Results.NotFound() : Results.Ok(new UploadedImageResponse { Url = url });
    }

    private static async Task<IResult> UploadAlbumBackgroundAsync(Guid albumId, IFormFile file, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        if (file == null || file.Length == 0) return Results.BadRequest(new { error = "No file uploaded." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var url = await manager.SaveAlbumBackgroundAsync(albumId, ms.ToArray(), file.FileName);
        return url == null ? Results.NotFound() : Results.Ok(new UploadedImageResponse { Url = url });
    }

    private static async Task<IResult> UploadArtistBannerAsync(Guid artistId, IFormFile file, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        if (file == null || file.Length == 0) return Results.BadRequest(new { error = "No file uploaded." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var url = await manager.SaveArtistBannerAsync(artistId, ms.ToArray(), file.FileName);
        return url == null ? Results.NotFound() : Results.Ok(new UploadedImageResponse { Url = url });
    }

    private static async Task<IResult> UploadArtistClearLogoAsync(Guid artistId, IFormFile file, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        if (file == null || file.Length == 0) return Results.BadRequest(new { error = "No file uploaded." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var url = await manager.SaveArtistClearLogoAsync(artistId, ms.ToArray(), file.FileName);
        return url == null ? Results.NotFound() : Results.Ok(new UploadedImageResponse { Url = url });
    }

    private static async Task<IResult> UploadAlbumDiscArtAsync(Guid albumId, IFormFile file, ClaimsPrincipal user, IMusicManager manager)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        if (file == null || file.Length == 0) return Results.BadRequest(new { error = "No file uploaded." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var url = await manager.SaveAlbumDiscArtAsync(albumId, ms.ToArray(), file.FileName);
        return url == null ? Results.NotFound() : Results.Ok(new UploadedImageResponse { Url = url });
    }

    private static async Task<IResult> GetAlbumArtworkSuggestionsAsync(Guid albumId, ClaimsPrincipal user, IMusicManager manager, CancellationToken cancellationToken)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        var results = await manager.GetAlbumArtworkSuggestionsAsync(albumId, cancellationToken);
        return Results.Ok(results);
    }

    private static async Task<IResult> GetArtistArtworkSuggestionsAsync(Guid artistId, ClaimsPrincipal user, IMusicManager manager, CancellationToken cancellationToken)
    {
        if (!user.IsAdmin()) return Results.Forbid();
        var results = await manager.GetArtistArtworkSuggestionsAsync(artistId, cancellationToken);
        return Results.Ok(results);
    }


    private static async Task<IResult> GetArtistsAsync([FromQuery] Guid? libraryId, [FromQuery] int? limit, ClaimsPrincipal user, IMusicManager manager)
    {
        var artists = await manager.GetArtistsAsync(libraryId, user.GetMusicAccessFilter(), limit);
        return Results.Ok(artists);
    }

    private static async Task<IResult> GetArtistDetailAsync(Guid artistId, ClaimsPrincipal user, IMusicManager manager)
    {
        var detail = await manager.GetArtistDetailAsync(artistId, user.GetProfileId(), user.GetMusicAccessFilter());
        return detail == null ? Results.NotFound() : Results.Ok(detail);
    }

    private static async Task<IResult> GetTrackInfoAsync(Guid trackId, ClaimsPrincipal user, IMusicManager manager)
    {
        var info = await manager.GetTrackInfoAsync(trackId, user.GetMusicAccessFilter());
        return info == null ? Results.NotFound() : Results.Ok(info);
    }

    private static async Task<IResult> GetAlbumDetailAsync(Guid albumId, ClaimsPrincipal user, IMusicManager manager)
    {
        var detail = await manager.GetAlbumDetailAsync(albumId, user.GetProfileId(), user.GetMusicAccessFilter());
        return detail == null ? Results.NotFound() : Results.Ok(detail);
    }

    private static async Task<IResult> GetArtistTracksAsync(Guid artistId, ClaimsPrincipal user, IMusicManager manager)
    {
        var tracks = await manager.GetTracksForArtistAsync(artistId, user.GetProfileId(), user.GetMusicAccessFilter());
        return Results.Ok(tracks);
    }

    private static async Task<IResult> GetArtistTopTracksAsync(Guid artistId, [FromQuery] int? limit, ClaimsPrincipal user, IMusicManager manager)
    {
        var tracks = await manager.GetTopTracksForArtistAsync(artistId, user.GetProfileId(), user.GetMusicAccessFilter(), limit ?? DefaultTopTracks);
        return Results.Ok(tracks);
    }

    private static async Task<IResult> LikeTrackAsync(Guid trackId, ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var found = await manager.SetTrackLikedAsync(profileId.Value, trackId, liked: true, user.GetMusicAccessFilter());
        return found ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> UnlikeTrackAsync(Guid trackId, ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var found = await manager.SetTrackLikedAsync(profileId.Value, trackId, liked: false, user.GetMusicAccessFilter());
        return found ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> GetLikedTracksAsync(ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var tracks = await manager.GetLikedTracksAsync(profileId.Value, user.GetMusicAccessFilter());
        return Results.Ok(new LikedTracksVM { Count = tracks.Count, Tracks = tracks });
    }

    public sealed class SetMusicRatingRequest
    {
        public decimal? Rating { get; set; }
    }

    private static async Task<IResult> SetAlbumRatingAsync(Guid albumId, [FromBody] SetMusicRatingRequest request, ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        try
        {
            var result = await manager.SetAlbumRatingAsync(profileId.Value, albumId, request.Rating, user.IsAdmin(), user.GetMusicAccessFilter());
            if (!result.Found) return Results.NotFound(new { Message = "Album not found." });
            return Results.NoContent();
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> SetArtistRatingAsync(Guid artistId, [FromBody] SetMusicRatingRequest request, ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        try
        {
            var result = await manager.SetArtistRatingAsync(profileId.Value, artistId, request.Rating, user.IsAdmin(), user.GetMusicAccessFilter());
            if (!result.Found) return Results.NotFound(new { Message = "Artist not found." });
            return Results.NoContent();
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static async Task<IResult> GetTrackLyricsAsync(Guid trackId, ClaimsPrincipal user, ILyricsManager lyricsManager, CancellationToken cancellationToken)
    {
        var lyrics = await lyricsManager.GetTrackLyricsAsync(trackId, user.GetMusicAccessFilter(), cancellationToken);
        if (lyrics == null) return Results.NotFound();
        return Results.Ok(new TrackLyricsVM
        {
            PlainLyrics = lyrics.PlainLyrics,
            SyncedLyrics = lyrics.SyncedLyrics,
            IsSynced = lyrics.IsSynced,
            ProviderName = lyrics.ProviderName,
            SourceUrl = lyrics.SourceUrl
        });
    }

    public class RecordPlayRequest
    {
        public int DurationListenedSeconds { get; set; }
        public bool Completed { get; set; }

        // What the song was played from: Album, Playlist, SmartPlaylist or Mix
        // (AI playlists are mixes), with its id. Both optional; Recently
        // Played shows a playlist or mix once, and any other play as its song.
        public MusicPlaySource? Source { get; set; }
        public Guid? SourceId { get; set; }
    }

    private static async Task<IResult> RecordTrackPlayAsync(Guid trackId, [FromBody] RecordPlayRequest request, ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();

        // 200 with the outcome rather than 204. A listen below the threshold is
        // discarded on purpose, which is a correct result and not a client error,
        // so it cannot be a 4xx — but saying nothing meant a client posting at the
        // wrong moment saw success and no history, with nothing on either side to
        // connect the two.
        var outcome = await manager.RecordTrackPlayAsync(profileId.Value, trackId, request.DurationListenedSeconds, request.Completed,
            user.GetMusicAccessFilter(), request.Source ?? MusicPlaySource.None, request.SourceId);
        return Results.Ok(new RecordPlayResponse
        {
            Recorded = outcome == RecordPlayOutcome.Recorded,
            Outcome = outcome
        });
    }

    private static async Task<IResult> UpdateNowPlayingAsync(Guid trackId, ClaimsPrincipal user, IMusicManager manager, CancellationToken cancellationToken)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        await manager.UpdateNowPlayingAsync(profileId.Value, trackId, user.GetMusicAccessFilter(), cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> GetScrobblingStatusAsync(ClaimsPrincipal user, IMusicManager manager, CancellationToken cancellationToken)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var status = await manager.GetScrobblingStatusAsync(profileId.Value, cancellationToken);
        return status == null ? Results.NotFound() : Results.Ok(status);
    }

    private static async Task<IResult> LinkListenBrainzAsync([FromBody] LinkListenBrainzRequest request, ClaimsPrincipal user, IMusicManager manager, CancellationToken cancellationToken)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.Token)) return Results.BadRequest(new { error = "Paste your ListenBrainz user token." });
        var result = await manager.LinkListenBrainzAsync(profileId.Value, request.Token, cancellationToken);
        return result.Outcome switch
        {
            ListenBrainzLinkOutcome.Linked => Results.Ok(new ListenBrainzLinkVM { Username = result.UserName ?? string.Empty }),
            ListenBrainzLinkOutcome.Rejected => Results.BadRequest(new { error = "ListenBrainz did not accept that token. Copy it again from your ListenBrainz settings page." }),
            ListenBrainzLinkOutcome.Unreachable => Results.Json(new { error = "Could not reach ListenBrainz. Try again in a minute." }, statusCode: StatusCodes.Status502BadGateway),
            ListenBrainzLinkOutcome.ServiceOff => Results.BadRequest(new { error = "ListenBrainz is turned off on this server." }),
            _ => Results.NotFound()
        };
    }

    private static async Task<IResult> UnlinkListenBrainzAsync(ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        await manager.UnlinkListenBrainzAsync(profileId.Value);
        return Results.NoContent();
    }

    private static async Task<IResult> StartLastFmAuthAsync(ClaimsPrincipal user, IMusicManager manager, CancellationToken cancellationToken)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var result = await manager.StartLastFmAuthAsync(cancellationToken);
        if (result == null) return Results.BadRequest(new { error = "Last.fm is not configured. An admin needs to set the API key + secret in the plugin settings." });
        return Results.Ok(new LastFmAuthStartVM(result.Token, result.AuthUrl));
    }

    private static async Task<IResult> CompleteLastFmAuthAsync([FromBody] CompleteLastFmAuthRequest request, ClaimsPrincipal user, IMusicManager manager, CancellationToken cancellationToken)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.Token)) return Results.BadRequest();
        var username = await manager.CompleteLastFmAuthAsync(profileId.Value, request.Token, cancellationToken);
        if (username == null) return Results.BadRequest(new { error = "Authorization failed. Make sure you clicked Allow on Last.fm before completing." });
        return Results.Ok(new LastFmAuthCompleteResponse { Username = username });
    }

    private static async Task<IResult> DisconnectLastFmAsync(ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        await manager.DisconnectLastFmAsync(profileId.Value);
        return Results.NoContent();
    }

    public sealed record CompleteLastFmAuthRequest(string Token);

    public sealed record LastFmAuthStartVM(string Token, string AuthUrl);

    private static async Task<IResult> GetRecentlyPlayedAsync([FromQuery] int? limit, ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var tracks = await manager.GetRecentlyPlayedAsync(profileId.Value, user.GetMusicAccessFilter(), limit ?? 20);
        return Results.Ok(tracks);
    }

    // For You's Recently Played row: playlists and mixes as themselves, other
    // plays as their songs. Up to RecentlyPlayedManager.MaxLimit tiles.
    private static async Task<IResult> GetRecentlyPlayedItemsAsync([FromQuery] int? limit, ClaimsPrincipal user, IRecentlyPlayedManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var items = await manager.GetAsync(profileId.Value, user.GetPlaylistAccessFilter(), limit ?? RecentlyPlayedManager.DefaultLimit);
        return Results.Ok(items);
    }

    public class SaveMusicResumeRequest
    {
        public MusicPlaySource? Source { get; set; }
        public Guid? SourceId { get; set; }
        public string? SourceName { get; set; }
        public List<Guid>? TrackIds { get; set; }
        public int Index { get; set; }
        public double? PositionSeconds { get; set; }
    }

    private static async Task<IResult> SaveResumeAsync([FromBody] SaveMusicResumeRequest request, ClaimsPrincipal user, IMusicResumeManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        if (request.Source == null || request.TrackIds == null) return Results.BadRequest();

        var outcome = await manager.SaveAsync(profileId.Value, user.GetMusicAccessFilter(), request.Source.Value, request.SourceId, request.SourceName, request.TrackIds, request.Index, request.PositionSeconds ?? 0);
        return outcome switch
        {
            MusicResumeSaveOutcome.Invalid => Results.BadRequest(),
            MusicResumeSaveOutcome.NotFound => Results.NotFound(),
            _ => Results.NoContent()
        };
    }

    private static async Task<IResult> GetResumeItemsAsync([FromQuery] int? limit, ClaimsPrincipal user, IMusicResumeManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var items = await manager.GetItemsAsync(profileId.Value, user.GetPlaylistAccessFilter(), limit ?? MusicResumeManager.DefaultLimit);
        return Results.Ok(items);
    }

    private static async Task<IResult> GetContinueListeningAsync([FromQuery] int? limit, [FromQuery] bool? podcasts, ClaimsPrincipal user, IContinueListeningManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var entries = await manager.GetEntriesAsync(profileId.Value, user.GetPlaylistAccessFilter(), limit ?? MusicResumeManager.DefaultLimit, podcasts ?? true);
        return Results.Ok(entries);
    }

    private static async Task<IResult> GetResumeQueueAsync([FromQuery] MusicPlaySource source, [FromQuery] Guid? sourceId, [FromQuery] string? sourceName, ClaimsPrincipal user, IMusicResumeManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var queue = await manager.GetQueueAsync(profileId.Value, user.GetMusicAccessFilter(), source, sourceId, sourceName);
        return queue == null ? Results.NotFound() : Results.Ok(queue);
    }

    private static async Task<IResult> GetTopTracksAsync([FromQuery] int? limit, ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var tracks = await manager.GetTopPlayedTracksAsync(profileId.Value, user.GetMusicAccessFilter(), limit ?? 50);
        return Results.Ok(tracks);
    }

    private static async Task<IResult> GetTopArtistsAsync([FromQuery] int? limit, ClaimsPrincipal user, IMusicManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var artists = await manager.GetTopPlayedArtistsAsync(profileId.Value, user.GetMusicAccessFilter(), limit ?? 12);
        return Results.Ok(artists);
    }

    // q, not "search" or "query", because GET /api/music/search already calls it
    // q and a second convention for the same idea is one the caller has to learn.
    private static async Task<IResult> GetAlbumsAsync([FromQuery] Guid? libraryId, [FromQuery] AlbumSortOrder? sort, [FromQuery] int? offset, [FromQuery] int? limit, [FromQuery] string? q, [FromQuery] string? genre, ClaimsPrincipal user, IMusicManager manager)
    {
        var page = await manager.GetAlbumsAsync(libraryId, user.GetMusicAccessFilter(), sort ?? AlbumSortOrder.RecentlyAdded, offset ?? 0, limit ?? MusicManager.DefaultAlbumPageSize, q, genre);
        return Results.Ok(page);
    }

    private static async Task<IResult> GetRecentlyAddedAlbumsAsync([FromQuery] int? limit, ClaimsPrincipal user, IMusicManager manager)
    {
        var albums = await manager.GetRecentlyAddedAlbumsAsync(user.GetMusicAccessFilter(), limit ?? 12);
        return Results.Ok(albums);
    }

    private static async Task<IResult> GetMixesAsync(ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var mixes = await manager.GetMixesForProfileAsync(profileId.Value, user.GetMusicAccessFilter());
        return Results.Ok(mixes);
    }

    private static async Task<IResult> SaveMixAsPlaylistAsync(Guid mixId, ClaimsPrincipal user, IMusicRecommendationManager manager, Vora.Application.Playlists.IPlaylistManager playlists)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var detail = await manager.GetMixDetailAsync(mixId, profileId.Value, user.GetMusicAccessFilter());
        if (detail == null) return Results.NotFound();

        var id = await playlists.CreatePlaylistFromMediaAsync(
            profileId.Value, detail.Name, null, Vora.Domain.Entities.Playlists.PlaylistMediaType.Music, detail.Tracks.Select(t => t.Id).ToList());
        return Results.Ok(new Vora.Application.Playlists.ViewModels.CreatePlaylistResponse { Id = id });
    }

    private static async Task<IResult> GetMixDetailAsync(Guid mixId, ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var detail = await manager.GetMixDetailAsync(mixId, profileId.Value, user.GetMusicAccessFilter());
        if (detail == null) return Results.NotFound();
        return Results.Ok(detail);
    }

    private static async Task<IResult> GetBecauseYouPlayedAsync(ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var rows = await manager.GetBecauseYouPlayedRowsAsync(profileId.Value, user.GetMusicAccessFilter());
        return Results.Ok(rows);
    }

    private static IResult RefreshRecommendationsAsync(ClaimsPrincipal user, ITaskQueueManager taskQueue)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();

        if (user.IsAdmin())
        {
            taskQueue.EnqueueTask("Refresh Music Recommendations (All Profiles)", async (ct, sp) =>
            {
                var manager = sp.GetRequiredService<IMusicRecommendationManager>();
                await manager.RefreshAllActiveProfilesAsync(ct);
            });
            return Results.Accepted();
        }

        var pid = profileId.Value;
        taskQueue.EnqueueTask($"Refresh Music Recommendations: {pid}", async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<IMusicRecommendationManager>();
            await manager.RefreshMixesForProfileAsync(pid);
        });
        return Results.Accepted();
    }

    private static async Task<IResult> StartRadioAsync([FromBody] StartRadioRequest request, ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var seed = ParseSeed(request);
        if (seed == null) return Results.BadRequest(new { error = "Invalid radio seed." });
        var queue = await manager.StartRadioAsync(profileId.Value, user.GetMusicAccessFilter(), seed, request.Size ?? 50);
        return Results.Ok(queue);
    }

    private static async Task<IResult> ExtendRadioAsync([FromBody] ExtendRadioRequest request, ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var seed = ParseSeed(request);
        if (seed == null) return Results.BadRequest(new { error = "Invalid radio seed." });
        var excludeIds = request.ExcludeTrackIds ?? new List<Guid>();
        var queue = await manager.ExtendRadioAsync(profileId.Value, user.GetMusicAccessFilter(), seed, excludeIds, request.Size ?? 25);
        return Results.Ok(queue);
    }

    private static async Task<IResult> GetStationsAsync(ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var stations = await manager.GetStationsForProfileAsync(profileId.Value, user.GetMusicAccessFilter());
        return Results.Ok(stations);
    }

    private static async Task<IResult> CreateStationAsync([FromBody] CreateStationRequest request, ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var seed = ParseSeed(request);
        if (seed == null) return Results.BadRequest(new { error = "Invalid station seed." });
        var station = await manager.SaveStationAsync(profileId.Value, user.GetMusicAccessFilter(), request.Name ?? string.Empty, seed);
        if (station == null) return Results.BadRequest(new { error = "Could not save station." });
        return Results.Ok(station);
    }

    private static async Task<IResult> DeleteStationAsync(Guid stationId, ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        await manager.DeleteStationAsync(profileId.Value, stationId);
        return Results.NoContent();
    }

    private static async Task<IResult> TouchStationAsync(Guid stationId, ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        await manager.TouchStationLastPlayedAsync(profileId.Value, stationId);
        return Results.NoContent();
    }

    private static async Task<IResult> GetYearRecapAsync([FromQuery] int? year, ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var targetYear = year ?? DateTime.UtcNow.Year;
        var recap = await manager.GetYearRecapAsync(profileId.Value, user.GetMusicAccessFilter(), targetYear);
        return Results.Ok(recap);
    }

    private static async Task<IResult> GetYearsWithHistoryAsync(ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var years = await manager.GetYearsWithHistoryAsync(profileId.Value);
        return Results.Ok(years);
    }

    private static async Task<IResult> GetSimilarArtistsAsync(Guid artistId, ClaimsPrincipal user, IMusicRecommendationManager manager, CancellationToken cancellationToken)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var artists = await manager.GetSimilarArtistsAsync(artistId, user.GetMusicAccessFilter(), cancellationToken);
        return Results.Ok(artists);
    }

    private static async Task<IResult> GetCoPlayedArtistsAsync(Guid artistId, ClaimsPrincipal user, IMusicRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        var artists = await manager.GetCoPlayedArtistsAsync(artistId, user.GetMusicAccessFilter());
        return Results.Ok(artists);
    }

    private static async Task<IResult> GetGenresAsync(ClaimsPrincipal user, IMusicManager manager)
    {
        var genres = await manager.GetGenresAsync(user.GetMusicAccessFilter());
        return Results.Ok(genres);
    }

    private static async Task<IResult> GetGenreContentAsync(string genre, ClaimsPrincipal user, IMusicManager manager)
    {
        var content = await manager.GetGenreContentAsync(Uri.UnescapeDataString(genre), user.GetMusicAccessFilter());
        if (content == null) return Results.NotFound();
        return Results.Ok(content);
    }

    private static async Task<IResult> GetMoodsAsync(ClaimsPrincipal user, IMusicManager manager) =>
        Results.Ok(await manager.GetMoodsAsync(user.GetMusicAccessFilter()));

    private static async Task<IResult> GetMoodTracksAsync(string mood, [FromQuery] int? skip, [FromQuery] int? take, ClaimsPrincipal user, IMusicManager manager)
    {
        var tracks = await manager.GetMoodTracksAsync(mood, user.GetProfileId(), user.GetMusicAccessFilter(), skip ?? 0, take ?? MusicManager.DefaultMoodTracks);
        return tracks == null ? Results.NotFound() : Results.Ok(tracks);
    }

    private static async Task<IResult> GetMoodShuffleAsync(string mood, [FromQuery] int? count, ClaimsPrincipal user, IMusicManager manager)
    {
        var tracks = await manager.GetMoodShuffleAsync(mood, user.GetProfileId(), user.GetMusicAccessFilter(), count ?? MusicManager.DefaultMoodTracks);
        return tracks == null ? Results.NotFound() : Results.Ok(tracks);
    }

    private static async Task<IResult> GetMusicFolderAsync([FromQuery] Guid? libraryId, [FromQuery] string? path, [FromQuery] int? skip, [FromQuery] int? take, ClaimsPrincipal user, IMusicFolderManager manager)
    {
        var folder = await manager.GetFolderAsync(libraryId, path, user.GetProfileId(), user.GetMusicAccessFilter(), skip ?? 0, take ?? MusicFolderManager.DefaultTracks);
        return folder == null ? Results.NotFound() : Results.Ok(folder);
    }

    private static async Task<IResult> GetMusicFolderTracksAsync([FromQuery] Guid libraryId, [FromQuery] string? path, [FromQuery] bool? shuffle, [FromQuery] int? count, ClaimsPrincipal user, IMusicFolderManager manager)
    {
        var tracks = await manager.GetPlayableTracksAsync(libraryId, path, shuffle ?? false, user.GetProfileId(), user.GetMusicAccessFilter(), count ?? MusicFolderManager.MaxQueue);
        return tracks == null ? Results.NotFound() : Results.Ok(tracks);
    }

    private static async Task<IResult> HeartbeatAsync([FromBody] PlaybackHeartbeatRequest request, ClaimsPrincipal user, IServerPlaybackTracker tracker, Vora.Application.Users.IUserRepository userRepo, IClientNotifier notifier)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        if (request.TrackId == Guid.Empty || string.IsNullOrWhiteSpace(request.TrackTitle)) return Results.BadRequest();

        var profile = await userRepo.GetProfileByIdAsync(profileId.Value);
        if (profile == null) return Results.Forbid();

        tracker.Heartbeat(new ServerPlaybackHeartbeat
        {
            ProfileId = profileId.Value,
            AccountId = user.GetAccountId() ?? Guid.Empty,
            ProfileName = profile.Name,
            ProfileImageUrl = profile.ProfileImageUrl,
            TrackId = request.TrackId,
            TrackTitle = request.TrackTitle,
            Artist = request.Artist,
            AlbumTitle = request.AlbumTitle,
            AlbumArtworkUrl = request.AlbumArtworkUrl,
            DurationSeconds = request.DurationSeconds,
            CurrentTimeSeconds = request.CurrentTimeSeconds
        });

        _ = notifier.NotifyServerPlaybackUpdatedAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> StopPlaybackAsync(ClaimsPrincipal user, IServerPlaybackTracker tracker, IClientNotifier notifier)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Forbid();
        tracker.Stop(profileId.Value);
        _ = notifier.NotifyServerPlaybackUpdatedAsync();
        await Task.CompletedTask;
        return Results.NoContent();
    }

    private static async Task<IResult> GetActivePlaybackAsync(ClaimsPrincipal user, IListeningNowManager listeningNow)
    {
        Guid? onlyAccountId = user.IsAdmin() ? null : user.GetAccountId() ?? Guid.Empty;
        var active = await listeningNow.GetAsync(user.GetProfileId(), onlyAccountId, user.GetMusicAccessFilter());
        return Results.Ok(active);
    }

    public sealed class PlaybackHeartbeatRequest
    {
        public Guid TrackId { get; set; }
        public string TrackTitle { get; set; } = string.Empty;
        public string? Artist { get; set; }
        public string? AlbumTitle { get; set; }
        public string? AlbumArtworkUrl { get; set; }
        public int? DurationSeconds { get; set; }
        public double? CurrentTimeSeconds { get; set; }
    }

    private static RadioSeed? ParseSeed(IRadioSeedPayload request)
    {
        if (!Enum.TryParse<StationSeedKind>(request.SeedKind, true, out var kind)) return null;
        switch (kind)
        {
            case StationSeedKind.Artist:
                if (!request.SeedArtistId.HasValue) return null;
                return new RadioSeed { Kind = kind, ArtistId = request.SeedArtistId };
            case StationSeedKind.Track:
                if (!request.SeedTrackId.HasValue) return null;
                return new RadioSeed { Kind = kind, TrackId = request.SeedTrackId };
            case StationSeedKind.Genre:
                if (string.IsNullOrWhiteSpace(request.SeedGenre)) return null;
                return new RadioSeed { Kind = kind, Genre = request.SeedGenre };
        }
        return null;
    }

    public interface IRadioSeedPayload
    {
        string SeedKind { get; }
        Guid? SeedArtistId { get; }
        Guid? SeedTrackId { get; }
        string? SeedGenre { get; }
    }

    public sealed class StartRadioRequest : IRadioSeedPayload
    {
        public string SeedKind { get; set; } = string.Empty;
        public Guid? SeedArtistId { get; set; }
        public Guid? SeedTrackId { get; set; }
        public string? SeedGenre { get; set; }
        public int? Size { get; set; }
    }

    public sealed class ExtendRadioRequest : IRadioSeedPayload
    {
        public string SeedKind { get; set; } = string.Empty;
        public Guid? SeedArtistId { get; set; }
        public Guid? SeedTrackId { get; set; }
        public string? SeedGenre { get; set; }
        public List<Guid>? ExcludeTrackIds { get; set; }
        public int? Size { get; set; }
    }

    public sealed class CreateStationRequest : IRadioSeedPayload
    {
        public string? Name { get; set; }
        public string SeedKind { get; set; } = string.Empty;
        public Guid? SeedArtistId { get; set; }
        public Guid? SeedTrackId { get; set; }
        public string? SeedGenre { get; set; }
    }

    private static async Task<IResult> GetMusicStreamUrlAsync(Guid trackId, [FromQuery] string? quality, ClaimsPrincipal user, IMusicManager manager, IStreamingTokenSigner signer, IAudioTranscodeService audioTranscodeService)
    {
        var path = await manager.GetTrackFilePathAsync(trackId, user.GetMusicAccessFilter());
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Results.NotFound();

        var token = signer.Sign(StreamTokenScope, trackId.ToString(), StreamTokenTtl);
        var qualityParam = !string.IsNullOrWhiteSpace(quality) ? $"&quality={Uri.EscapeDataString(quality)}" : string.Empty;
        var bitrate = ResolveAudioBitrate(quality);
        var transcoding = bitrate > 0;
        var container = transcoding ? TranscodedContainer : DirectContainer(path);

        return Results.Ok(new MusicStreamUrlResponse
        {
            Url = $"/api/music/tracks/{trackId}/stream?t={token}{qualityParam}",
            Container = container,
            ContentType = transcoding ? audioTranscodeService.ResolveContentType(container) : AudioContentType(container),
            Quality = transcoding ? AudioQuality.For(TranscodedContainer, null, bitrate) : null
        });
    }

    private const string TranscodedContainer = "mp3";

    private static string AudioContentType(string container) => container switch
    {
        "mp3" => "audio/mpeg",
        "flac" => "audio/flac",
        "m4a" => "audio/mp4",
        "aac" => "audio/aac",
        "ogg" => "audio/ogg",
        "opus" => "audio/opus",
        "wav" => "audio/wav",
        "wma" => "audio/x-ms-wma",
        _ => "application/octet-stream"
    };

    private static string DirectContainer(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp3" => "mp3",
        ".flac" => "flac",
        ".m4a" => "m4a",
        ".aac" => "aac",
        ".ogg" => "ogg",
        ".opus" => "opus",
        ".wav" => "wav",
        ".wma" => "wma",
        _ => string.Empty
    };

    private static async Task<IResult> StreamTrackAsync(Guid trackId, [FromQuery] string? t, [FromQuery] string? quality, IMusicManager manager, IAudioTranscodeService audioTranscodeService, IStreamingTokenSigner signer, ISystemSettingsRepository settingsRepository, HttpContext httpContext)
    {
        if (string.IsNullOrEmpty(t) || !signer.TryVerify(t, StreamTokenScope, out var payload) || payload != trackId.ToString())
        {
            return Results.NotFound();
        }

        var path = await manager.GetTrackFilePathAsync(trackId, MusicAccessFilter.Unrestricted);
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Results.NotFound();

        var bitrate = ResolveAudioBitrate(quality);
        var transcoded = bitrate > 0
            ? await audioTranscodeService.GetTranscodedFileAsync(trackId, path, bitrate, TranscodedContainer, StreamManager.ResolveTempDirectory(await settingsRepository.GetSettingsAsync()), httpContext.RequestAborted)
            : null;

        return transcoded == null
            ? LibraryFileResult.For(path, AudioContentType(DirectContainer(path)))
            : Results.File(transcoded, audioTranscodeService.ResolveContentType(TranscodedContainer), enableRangeProcessing: true);
    }

    private static int ResolveAudioBitrate(string? quality)
    {
        if (string.IsNullOrWhiteSpace(quality)) return 0;
        return quality.ToLowerInvariant() switch
        {
            "high" => 320,
            "medium" => 192,
            "low" => 128,
            _ => 0
        };
    }
}
