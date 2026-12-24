using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Vora.Api.Extensions;
using Vora.Application.FileSystem;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Requests;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;
using Vora.Application.Media;

namespace Vora.Api.Endpoints;

public record StartStreamRequest(
    Guid MediaId,
    string DeviceId,
    double StartPosition,
    Guid? VideoTrackId,
    Guid? AudioTrackId,
    Guid? SubtitleTrackId,
    DeviceCapsDto? Capabilities,
    Guid? MediaPartId = null);

public record StartExtraStreamRequest(Guid ExtraId, double StartPosition, DeviceCapsDto? Capabilities, bool Preview = false);

public record StreamPingRequest(double CurrentPosition, double Duration, bool IsPaused);

public record StreamDecisionResponse(
    Guid MediaPartId,
    Guid VideoTrackId,
    Guid AudioTrackId,
    Guid? SubtitleTrackId,
    string Strategy,
    string VideoStrategy,
    string AudioStrategy,
    string SubtitleStrategy,
    string VideoCodec,
    string AudioCodec,
    string Container,
    int TargetAudioChannels,
    int BandwidthKbps,
    string OutputResolution,
    string OutputHdrType,
    string Quality,
    int AudioTrackPosition,
    int? SubtitleTrackPosition,
    bool PickReplaced);

public static class StreamingEndpoints
{
    private const string PlayTokenScope = StreamManager.PlayTokenScope;
    private const string HlsTokenScope = StreamManager.HlsTokenScope;
    private static readonly TimeSpan HlsTokenTtl = StreamManager.HlsTokenTtl;

    public static RouteGroupBuilder MapStreamingEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/streaming").WithTags("Streaming");

        group.MapPost("/start", StartSessionAsync)
            .WithName("StartStream")
            .Produces<StartStreamResponse>(StatusCodes.Status200OK)
            .RequireAuthorization();
        group.MapPost("/decision", PreviewDecisionAsync)
            .WithName("PreviewStreamDecision")
            .Produces<StreamDecisionResponse>(StatusCodes.Status200OK)
            .RequireAuthorization();
        group.MapGet("/choices/{mediaId:guid}", GetRememberedChoiceAsync)
            .RequireOpenableMedia("mediaId")
            .WithName("GetRememberedPlaybackChoice")
            .Produces<RememberedChoiceVM>(StatusCodes.Status200OK)
            .RequireAuthorization();
        group.MapPut("/choices/{mediaId:guid}", RememberChoiceAsync)
            .RequireOpenableMedia("mediaId")
            .WithName("RememberPlaybackChoice")
            .Produces<RememberedChoiceVM>(StatusCodes.Status200OK)
            .RequireAuthorization();
        group.MapDelete("/choices/{mediaId:guid}", ForgetChoicesAsync)
            .RequireOpenableMedia("mediaId")
            .WithName("ForgetPlaybackChoices")
            .Produces(StatusCodes.Status204NoContent)
            .RequireAuthorization();
        group.MapPost("/start-extra", StartExtraSessionAsync)
            .WithName("StartExtraStream")
            .Produces<StartStreamResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status204NoContent)
            .RequireAuthorization();
        group.MapPut("/sessions/{sessionId:guid}/ping", PingSessionAsync)
            .WithName("PingStream")
            .RequireAuthorization();
        group.MapDelete("/sessions/{sessionId:guid}", StopSessionAsync)
            .WithName("StopStream")
            .RequireAuthorization();
        group.MapGet("/bandwidth-sample", GetBandwidthSample)
            .WithName("GetBandwidthSample")
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream")
            .RequireAuthorization();
        group.MapGet("/sessions/{sessionId:guid}/stats", GetSessionStatsAsync)
            .WithName("GetPlaybackStats")
            .Produces<PlaybackStatsVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .RequireAuthorization();

        group.MapGet("/sessions/{sessionId:guid}/subtitle/{subtitleTrackId}.vtt", GetSessionSubtitleAsync)
            .WithName("GetSessionSubtitle")
            .Produces(StatusCodes.Status200OK, contentType: "text/vtt")
            .Produces(StatusCodes.Status404NotFound)
            .RequireAuthorization();

        group.MapMethods("/play/{sessionId:guid}", [HttpMethods.Get, HttpMethods.Head], PlaySessionAsync);
        group.MapGet("/hls/s/{token}/{fileName}", ServeHlsChunkAsync);

        return group;
    }

    private static async Task<IResult> StartSessionAsync(
        HttpContext context,
        ClaimsPrincipal user,
        IStreamManager streamManager,
        Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager onlineMarkers,
        [FromBody] StartStreamRequest req)
    {
        try
        {
            var accountId = user.GetAccountId() ?? Guid.Empty;
            var profileId = user.GetProfileId();

            var deviceId = context.Request.Headers["X-Vora-Device-Id"].FirstOrDefault();
            if (string.IsNullOrEmpty(deviceId))
            {
                return Results.BadRequest("Missing X-Vora-Device-Id header");
            }

            var result = await streamManager.StartSessionAsync(
                req.MediaId,
                deviceId,
                accountId,
                profileId,
                user.GetMediaAccessFilter(),
                req.StartPosition,
                req.VideoTrackId,
                req.AudioTrackId,
                req.SubtitleTrackId,
                req.Capabilities,
                req.MediaPartId,
                context.GetClientAddress());

            await onlineMarkers.FindOnPlaybackIfNeededAsync(result.Session.MediaItemId);

            return Results.Ok(new StartStreamResponse
            {
                SessionId = result.Session.Id,
                StreamUrl = result.StreamUrl,
                VideoTrackId = result.Session.VideoTrackId,
                AudioTrackId = result.Session.AudioTrackId,
                AudioTrackPosition = result.AudioTrackPosition,
                SubtitleTrackId = result.Session.SubtitleTrackId,
                SubtitleTrackPosition = result.SubtitleTrackPosition,
                Strategy = result.Session.Strategy,
                VideoStrategy = result.Session.VideoStrategy,
                AudioStrategy = result.Session.AudioStrategy,
                SubtitleStrategy = result.Session.SubtitleStrategy,
                VideoCodec = result.Session.VideoCodec,
                AudioCodec = result.Session.AudioCodec,
                Container = result.Session.Container,
                BandwidthKbps = result.Session.BandwidthKbps,
                TargetAudioChannels = result.Session.TargetAudioChannels,
                OutputResolution = result.Session.OutputResolution,
                OutputHdrType = result.Session.OutputHdrType,
                Reasons = [.. result.Reasons],
            });
        }
        catch (Exception ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    private static IResult GetBandwidthSample([FromQuery] int kb, HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.ContentLength = BandwidthSample.ClampKilobytes(kb) * 1024L;
        return Results.Stream(stream => BandwidthSample.WriteAsync(stream, kb, context.RequestAborted), "application/octet-stream");
    }

    private static async Task<IResult> GetSessionStatsAsync(Guid sessionId, ClaimsPrincipal user, IPlaybackStatsManager stats, CancellationToken cancellationToken)
    {
        if (user.GetAccountId() is not Guid accountId) return Results.Unauthorized();
        var result = await stats.GetAsync(sessionId, accountId, cancellationToken);
        return result == null ? Results.NotFound() : Results.Ok(result);
    }

    private static async Task<IResult> GetRememberedChoiceAsync(Guid mediaId, HttpContext context, ClaimsPrincipal user, IPlaybackChoiceManager choices)
    {
        if (ChoiceScope(context, user) is not { } scope) return Results.BadRequest(MissingChoiceScope);
        return Results.Ok(await choices.GetAsync(scope.ProfileId, scope.DeviceId, mediaId));
    }

    private static async Task<IResult> RememberChoiceAsync(Guid mediaId, HttpContext context, ClaimsPrincipal user, IPlaybackChoiceManager choices, [FromBody] RememberChoiceRequest request)
    {
        if (ChoiceScope(context, user) is not { } scope) return Results.BadRequest(MissingChoiceScope);
        try
        {
            return Results.Ok(await choices.RememberAsync(scope.ProfileId, scope.DeviceId, mediaId, request));
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    private static async Task<IResult> ForgetChoicesAsync(Guid mediaId, HttpContext context, ClaimsPrincipal user, IPlaybackChoiceManager choices)
    {
        if (ChoiceScope(context, user) is not { } scope) return Results.BadRequest(MissingChoiceScope);
        await choices.ForgetAsync(scope.ProfileId, scope.DeviceId, mediaId);
        return Results.NoContent();
    }

    private const string MissingChoiceScope = "Remembered choices need a signed-in profile and the X-Vora-Device-Id header.";

    private static (Guid ProfileId, string DeviceId)? ChoiceScope(HttpContext context, ClaimsPrincipal user)
    {
        var profileId = user.GetProfileId();
        var deviceId = context.Request.Headers["X-Vora-Device-Id"].FirstOrDefault();
        return profileId.HasValue && !string.IsNullOrEmpty(deviceId) ? (profileId.Value, deviceId) : null;
    }

    private static async Task<IResult> PreviewDecisionAsync(
        HttpContext context,
        ClaimsPrincipal user,
        IStreamManager streamManager,
        [FromBody] StartStreamRequest req)
    {
        try
        {
            var accountId = user.GetAccountId() ?? Guid.Empty;
            var profileId = user.GetProfileId();

            var deviceId = context.Request.Headers["X-Vora-Device-Id"].FirstOrDefault();
            if (string.IsNullOrEmpty(deviceId))
            {
                return Results.BadRequest("Missing X-Vora-Device-Id header");
            }

            var d = await streamManager.PreviewDecisionAsync(
                req.MediaId,
                deviceId,
                accountId,
                profileId,
                user.GetMediaAccessFilter(),
                req.VideoTrackId,
                req.AudioTrackId,
                req.SubtitleTrackId,
                req.Capabilities,
                req.MediaPartId,
                context.GetClientAddress());

            return Results.Ok(new StreamDecisionResponse(
                d.SelectedMediaPartId,
                d.SelectedVideoTrackId,
                d.SelectedAudioTrackId,
                d.SelectedSubtitleTrackId,
                d.Strategy.ToString(),
                d.VideoStrategy,
                d.AudioStrategy,
                d.SubtitleStrategy,
                d.TargetVideoCodec,
                d.TargetAudioCodec,
                d.TargetContainer,
                d.TargetAudioChannels,
                d.BandwidthKbps,
                d.OutputResolution,
                d.OutputHdrType,
                d.Quality,
                d.SelectedAudioTrackPosition,
                d.SelectedSubtitleTrackPosition,
                d.PickReplaced));
        }
        catch (Exception ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    private static async Task<IResult> StartExtraSessionAsync(
        HttpContext context,
        ClaimsPrincipal user,
        IStreamManager streamManager,
        IMediaAccessGuard accessGuard,
        [FromBody] StartExtraStreamRequest req)
    {
        try
        {
            var accountId = user.GetAccountId() ?? Guid.Empty;
            var profileId = user.GetProfileId();

            var deviceId = context.Request.Headers["X-Vora-Device-Id"].FirstOrDefault();
            if (string.IsNullOrEmpty(deviceId))
            {
                return Results.BadRequest("Missing X-Vora-Device-Id header");
            }

            if (!await accessGuard.CanOpenExtraAsync(req.ExtraId, user.GetMediaAccessFilter()))
            {
                return Results.BadRequest("Extra not found.");
            }

            var result = req.Preview
                ? await streamManager.StartExtraPreviewAsync(req.ExtraId, deviceId, accountId, profileId, req.Capabilities, context.GetClientAddress())
                : await streamManager.StartExtraSessionAsync(req.ExtraId, deviceId, accountId, profileId, req.StartPosition, req.Capabilities, context.GetClientAddress());
            if (result == null)
            {
                return Results.NoContent();
            }

            return Results.Ok(new StartStreamResponse
            {
                SessionId = result.Session.Id,
                StreamUrl = result.StreamUrl,
                VideoTrackId = result.Session.VideoTrackId,
                AudioTrackId = result.Session.AudioTrackId,
                AudioTrackPosition = result.AudioTrackPosition,
                SubtitleTrackId = result.Session.SubtitleTrackId,
                SubtitleTrackPosition = result.SubtitleTrackPosition,
                Strategy = result.Session.Strategy,
                VideoStrategy = result.Session.VideoStrategy,
                AudioStrategy = result.Session.AudioStrategy,
                SubtitleStrategy = result.Session.SubtitleStrategy,
                VideoCodec = result.Session.VideoCodec,
                AudioCodec = result.Session.AudioCodec,
                Container = result.Session.Container,
                BandwidthKbps = result.Session.BandwidthKbps,
                TargetAudioChannels = result.Session.TargetAudioChannels,
                OutputResolution = result.Session.OutputResolution,
                OutputHdrType = result.Session.OutputHdrType,
                Reasons = [.. result.Reasons],
            });
        }
        catch (Exception ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    private static async Task<IResult> GetSessionSubtitleAsync(
        Guid sessionId,
        string subtitleTrackId,
        ClaimsPrincipal user,
        IStreamRepository streamRepo,
        ISystemSettingsRepository settingsRepo,
        ISubtitleExtractionService subtitleExtractor,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var log = loggerFactory.CreateLogger("Vora.Api.Streaming.Subtitle");

        if (!Guid.TryParse(subtitleTrackId, out var trackId)) return Results.NotFound();

        var session = await streamRepo.GetSessionAsync(sessionId);
        if (session == null || session.UserId != (user.GetAccountId() ?? Guid.Empty))
        {
            log.LogWarning("Subtitle 404 (session not found or not the caller's) sessionId={SessionId}", sessionId);
            return Results.NotFound();
        }

        var part = await streamRepo.GetMediaPartForSessionAsync(sessionId);
        if (part == null || !File.Exists(part.FilePath))
        {
            log.LogWarning("Subtitle 404 (part or source file missing) sessionId={SessionId}", sessionId);
            return Results.NotFound();
        }

        var track = part.SubtitleTracks.FirstOrDefault(t => t.Id == trackId);
        if (track == null)
        {
            log.LogWarning("Subtitle 404 (track not on this part) sessionId={SessionId} trackId={TrackId}", sessionId, trackId);
            return Results.NotFound();
        }

        if (BestPathDecisionManager.IsImageSubtitleCodec(track.Codec))
        {
            log.LogWarning("Subtitle 404 (image subtitle, burned in rather than extracted) sessionId={SessionId} trackId={TrackId} codec={Codec}",
                sessionId, trackId, track.Codec);
            return Results.NotFound();
        }

        var source = ResolveSubtitleSource(part, track);

        var settings = await settingsRepo.GetSettingsAsync();
        var path = await subtitleExtractor.GetOrExtractWebVttAsync(
            source, ResolveTempDirectory(settings), part.Id, trackId, ct);

        if (path == null)
        {
            log.LogWarning("Subtitle 404 (extraction produced nothing) sessionId={SessionId} trackId={TrackId} source={Source}",
                sessionId, trackId, source.ContentPath);
            return Results.NotFound();
        }

        return Results.File(path, "text/vtt");
    }

    private static async Task<IResult> PingSessionAsync(Guid sessionId, IStreamManager streamManager, [FromBody] StreamPingRequest req)
    {
        await streamManager.PingSessionAsync(sessionId, req.CurrentPosition, req.Duration, req.IsPaused);
        return Results.NoContent();
    }

    private static async Task<IResult> StopSessionAsync(
        Guid sessionId,
        IStreamManager streamManager,
        IStreamRepository streamRepo,
        ITranscodeService transcodeService)
    {
        // Kill the FFmpeg transcode for this session's media before marking
        // the session ended. Without this, the user backing out of the
        // player leaves the encoder running for the full source duration,
        // piling up .ts segments in the transcode dir.
        var session = await streamRepo.GetSessionAsync(sessionId);
        if (session != null)
        {
            await transcodeService.StopTranscodeSessionAsync(session.ExtraId ?? session.MediaItemId);
        }
        await streamManager.StopSessionAsync(sessionId);
        return Results.NoContent();
    }

    private static async Task<IResult> PlaySessionAsync(
        Guid sessionId,
        [FromQuery] string? t,
        HttpContext http,
        IStreamManager streamManager,
        IStreamRepository streamRepo,
        ITranscodeService transcodeService,
        ISystemSettingsRepository settingsRepo,
        IStreamingTokenSigner signer,
        ILoggerFactory loggerFactory)
    {
        var log = loggerFactory.CreateLogger("Vora.Api.Streaming.Play");

        var tokenPresent = !string.IsNullOrEmpty(t);
        string payload = string.Empty;
        var verified = tokenPresent && signer.TryVerify(t!, PlayTokenScope, out payload);
        var payloadMatch = verified && payload == sessionId.ToString();
        if (!verified || !payloadMatch)
        {
            log.LogWarning("Play 404 (token verify failed) sessionId={SessionId} hasToken={HasToken} verified={Verified} payloadMatch={PayloadMatch}",
                sessionId, tokenPresent, verified, payloadMatch);
            return Results.NotFound();
        }

        var session = await streamRepo.GetSessionAsync(sessionId);
        if (session == null)
        {
            log.LogWarning("Play 404 (session lookup returned null) sessionId={SessionId}", sessionId);
            return Results.NotFound("Session not found.");
        }

        var filePath = await streamManager.GetPlayableFilePathAsync(sessionId);
        if (filePath == null)
        {
            log.LogWarning("Play 404 (file path null) sessionId={SessionId} mediaItemId={MediaItemId} strategy={Strategy}",
                sessionId, session.MediaItemId, session.Strategy);
            return Results.NotFound("Media file not found or inaccessible.");
        }

        if (session.Strategy == "DirectPlay")
        {
            return LibraryFileResult.For(filePath, DirectPlayContentType.For(filePath));
        }

        if (HttpMethods.IsHead(http.Request.Method))
        {
            http.Response.Headers.Allow = HttpMethods.Get;
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        // Load the picked part's tracks so we can resolve the session's
        // VideoTrackId / AudioTrackId / SubtitleTrackId Guids back into the
        // stream indexes FFmpeg's `-map` flag understands. Without this,
        // FFmpeg auto-selects the file's default-flagged streams regardless
        // of what the user picked in the Quality panel.
        var part = await streamRepo.GetMediaPartForSessionAsync(sessionId);
        var pickedVideo = part?.VideoTracks.FirstOrDefault(t => t.Id == session.VideoTrackId);
        var pickedAudio = part?.AudioTracks.FirstOrDefault(t => t.Id == session.AudioTrackId);
        var pickedSubtitle = session.SubtitleTrackId.HasValue
            ? part?.SubtitleTracks.FirstOrDefault(t => t.Id == session.SubtitleTrackId.Value)
            : null;
        var pickedSubtitleIdx = pickedSubtitle?.StreamIndex;

        var decision = BuildPlaybackDecision(session);
        decision.SelectedVideoStreamIndex = pickedVideo?.StreamIndex;
        decision.SelectedAudioStreamIndex = pickedAudio?.StreamIndex;
        decision.SelectedSubtitleStreamIndex = pickedSubtitleIdx;
        decision.SelectedSubtitleExternalPath = pickedSubtitle?.ExternalFilePath;
        decision.SourceVideoCodec = pickedVideo?.Codec;
        decision.SourceWidth = pickedVideo?.Width ?? 0;
        decision.SourceHeight = pickedVideo?.Height ?? 0;
        decision.SourceAudioCodec = pickedAudio?.Codec;
        decision.SourceDurationSeconds = part?.Duration?.TotalSeconds ?? 0.0;
        decision.StartPositionSeconds = session.StartPosition;
        decision.FragmentedMp4 = HlsSegmentFormat.UsesFragmentedMp4(await streamRepo.GetSessionDeviceTypeAsync(sessionId), decision);
        decision.CopiesFragmentedMp4Audio = HlsSegmentFormat.CarriesFragmentedMp4Audio(decision);
        var settings = await settingsRepo.GetSettingsAsync();
        var tempDir = ResolveTempDirectory(settings);

        try
        {
            var playlistPath = await transcodeService.StartTranscodeSessionAsync(filePath, tempDir, decision, CancellationToken.None);
            var playlistFileName = Path.GetFileName(playlistPath);
            var prefix = ComputeHlsPrefix(playlistFileName);
            var hlsToken = signer.Sign(HlsTokenScope, prefix, HlsTokenTtl);
            var entryPlaylist = await HlsMasterPlaylist.WriteForDolbyVisionAsync(Path.GetDirectoryName(playlistPath) ?? tempDir, decision, transcodeService, log, CancellationToken.None) ?? playlistFileName;
            return Results.Redirect($"/api/streaming/hls/s/{hlsToken}/{entryPlaylist}");
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Play 400 (transcode start threw) sessionId={SessionId} filePath={FilePath}", sessionId, filePath);
            return Results.BadRequest(ex.Message);
        }
    }

    private static async Task<IResult> ServeHlsChunkAsync(
        string token,
        string fileName,
        ISystemSettingsRepository settingsRepo,
        IStreamingTokenSigner signer,
        ITranscodeService transcodeService,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var log = loggerFactory.CreateLogger("Vora.Api.Streaming.HlsChunk");

        try
        {
            return await ServeHlsChunkInnerAsync(token, fileName, settingsRepo, signer, transcodeService, log, ct);
        }
        catch (OperationCanceledException)
        {
            // Player aborted this chunk request (typically because it
            // seeked elsewhere and gave up waiting for the old segment).
            // Don't surface this as a 500 — it's expected and harmless.
            return Results.NoContent();
        }
    }

    private static async Task<IResult> ServeHlsChunkInnerAsync(
        string token,
        string fileName,
        ISystemSettingsRepository settingsRepo,
        IStreamingTokenSigner signer,
        ITranscodeService transcodeService,
        ILogger log,
        CancellationToken ct)
    {

        string payload = string.Empty;
        var verified = signer.TryVerify(token, HlsTokenScope, out payload);
        if (!verified || string.IsNullOrEmpty(payload))
        {
            log.LogWarning("HlsChunk 404 (token verify failed) fileName={FileName} verified={Verified} hasPayload={HasPayload}",
                fileName, verified, !string.IsNullOrEmpty(payload));
            return Results.NotFound();
        }

        if (!fileName.StartsWith(payload, StringComparison.Ordinal))
        {
            log.LogWarning("HlsChunk 404 (fileName prefix mismatch) fileName={FileName} expectedPrefix={Prefix}",
                fileName, payload);
            return Results.NotFound();
        }

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not (".m3u8" or ".ts" or ".m4s" or ".mp4" or ".vtt"))
        {
            log.LogWarning("HlsChunk 404 (unsupported extension) fileName={FileName} ext={Ext}", fileName, ext);
            return Results.NotFound();
        }

        var settings = await settingsRepo.GetSettingsAsync();
        var tempDir = ResolveTempDirectory(settings);
        var path = SafePathResolver.ResolveContainedFilePath(tempDir, fileName);

        if (path == null)
        {
            log.LogWarning("HlsChunk 404 (path resolution failed) fileName={FileName} tempDir={TempDir}", fileName, tempDir);
            return Results.NotFound();
        }

        // For .ts requests, route through the transcode service so the
        // segment is sealed (FFmpeg has finished writing it) before we
        // try to serve it. This handles three cases:
        //   (a) Player is reading ahead of FFmpeg's current encoding
        //       position — wait briefly for the segment to finish.
        //   (b) Player seeked far forward — kill FFmpeg and relaunch from
        //       the new position (Plex-style segment-on-demand).
        //   (c) File exists on disk but FFmpeg is mid-write — wait for
        //       seal before serving, otherwise Content-Length is wrong
        //       (the "too many bytes written" exception) and the player
        //       stutters on a truncated segment.
        Guid? servedMediaItemId = null;
        int servedSegmentIndex = -1;
        if (ext is ".ts" or ".m4s")
        {
            if (TryParseSegmentRequest(fileName, out var mediaItemId, out var segmentIndex))
            {
                var availability = await transcodeService.EnsureSegmentAvailableAsync(mediaItemId, segmentIndex, ct);
                if (availability == SegmentAvailability.PastTheEnd)
                {
                    return Results.StatusCode(StatusCodes.Status410Gone);
                }
                if (availability != SegmentAvailability.Ready)
                {
                    log.LogWarning("HlsChunk 404 (segment not sealed after wait) fileName={FileName} mediaItemId={MediaItemId} segmentIndex={SegmentIndex}",
                        fileName, mediaItemId, segmentIndex);
                    return Results.NotFound();
                }
                servedMediaItemId = mediaItemId;
                servedSegmentIndex = segmentIndex;

                if (ext == ".m4s" && !await FragmentedMp4Segments.EnsureAsync(Path.GetDirectoryName(path) ?? tempDir, mediaItemId, segmentIndex, transcodeService.PackagingOf(mediaItemId), log, ct))
                {
                    log.LogWarning("HlsChunk 404 (could not package fragmented MP4) fileName={FileName}", fileName);
                    return Results.NotFound();
                }
            }
        }
        else if (FragmentedMp4Segments.IsInitFileName(fileName, out var initMediaItemId) && !File.Exists(path))
        {
            if (!await FragmentedMp4Segments.EnsureInitAsync(Path.GetDirectoryName(path) ?? tempDir, initMediaItemId, transcodeService, log, ct))
            {
                log.LogWarning("HlsChunk 404 (could not build the init segment) fileName={FileName}", fileName);
                return Results.NotFound();
            }
        }

        if (!File.Exists(path))
        {
            log.LogWarning("HlsChunk 404 (file not found after ensure) fileName={FileName} tempDir={TempDir} resolvedPath={Path}",
                fileName, tempDir, path);
            return Results.NotFound();
        }

        var contentType = ext switch
        {
            ".m3u8" => "application/vnd.apple.mpegurl",
            ".m4s" => "video/iso.segment",
            ".mp4" => "video/mp4",
            ".vtt" => "text/vtt",
            _ => "video/MP2T"
        };

        // Tell the transcode service that this segment actually got
        // served. EnsureSegmentAvailableAsync uses this to distinguish
        // between the player's initial pre-seek probe (no segments
        // served yet → suppress backward-segment requests) and a real
        // user seek after playback has started (allow seek-restart).
        if (servedMediaItemId.HasValue)
        {
            transcodeService.NotifySegmentServed(servedMediaItemId.Value, servedSegmentIndex);
        }

        if (ext == ".m3u8")
        {
            var playlist = await PlaylistFile.ReadAsync(path, ct);
            return playlist == null ? Results.NotFound() : Results.Bytes(playlist, contentType);
        }

        var segment = await SegmentFile.OpenAsync(path, ct);
        return segment == null ? Results.NotFound() : Results.Stream(segment, contentType, enableRangeProcessing: true);
    }

    // The subtitle-relative ordinal counts the CONTAINER's subtitle streams, so
    // sidecar rows have to be excluded before indexing — otherwise an external
    // track sitting earlier in the list shifts every embedded ordinal after it.
    private static SubtitleSource ResolveSubtitleSource(Vora.Domain.Entities.Media.MediaPart part, Vora.Domain.Entities.Media.MediaSubtitleTrack track)
    {
        if (track.ExternalFilePath != null) return SubtitleSource.External(part.FilePath, track.ExternalFilePath);

        var embedded = part.SubtitleTracks
            .Where(t => t.ExternalFilePath == null)
            .OrderBy(t => t.StreamIndex)
            .ToList();

        return SubtitleSource.Embedded(part.FilePath, track.StreamIndex, embedded.FindIndex(t => t.Id == track.Id));
    }

    private static string ComputeHlsPrefix(string playlistFileName)
    {
        var dot = playlistFileName.LastIndexOf('.');
        return dot > 0 ? playlistFileName[..dot] : playlistFileName;
    }

    private static bool TryParseSegmentRequest(string fileName, out Guid mediaItemId, out int segmentIndex)
    {
        mediaItemId = Guid.Empty;
        segmentIndex = -1;
        var nameNoExt = Path.GetFileNameWithoutExtension(fileName);
        var underscore = nameNoExt.LastIndexOf('_');
        if (underscore <= 0 || underscore >= nameNoExt.Length - 1) return false;
        if (!Guid.TryParse(nameNoExt[..underscore], out mediaItemId)) return false;
        if (!int.TryParse(nameNoExt[(underscore + 1)..], out segmentIndex)) return false;
        return true;
    }

    private static PlaybackDecisionVM BuildPlaybackDecision(Vora.Domain.Entities.Streaming.StreamSession session) => new()
    {
        MediaItemId = session.ExtraId ?? session.MediaItemId,
        Decision = Enum.TryParse<StreamingState>(session.Strategy, out var s) ? s : StreamingState.Transcode,
        TargetVideoCodec = string.Equals(session.VideoCodec, "hevc", StringComparison.OrdinalIgnoreCase) || string.Equals(session.VideoCodec, "h265", StringComparison.OrdinalIgnoreCase)
            ? VideoCodec.Hevc
            : VideoCodec.H264,
        TargetAudioCodec = string.Equals(session.AudioCodec, "aac", StringComparison.OrdinalIgnoreCase) ? AudioCodec.Aac : AudioCodec.Ac3,
        TargetContainer = session.Container,
        RequiresSubtitleBurnIn = session.IsSubtitleBurnIn,
        VideoStrategy = session.VideoStrategy,
        AudioStrategy = session.AudioStrategy,
        BandwidthKbps = session.BandwidthKbps,
        TargetAudioChannels = session.TargetAudioChannels,
        TranscodeReason = session.DecisionLog ?? string.Empty,
        SourceHdrType = session.HdrType,
        OutputHdrType = session.OutputHdrType,
        OutputWidth = session.OutputWidth is > 0 && session.OutputHeight is > 0 ? session.OutputWidth.Value : 0,
        OutputHeight = session.OutputWidth is > 0 && session.OutputHeight is > 0 ? session.OutputHeight.Value : ResolveOutputHeight(session),
    };

    private static int ResolveOutputHeight(Vora.Domain.Entities.Streaming.StreamSession session)
    {
        if (string.IsNullOrWhiteSpace(session.OutputResolution) || string.IsNullOrWhiteSpace(session.Resolution))
        {
            return 0;
        }

        var decidedHeight = BestPathDecisionManager.ParseHeightFromResolution(session.OutputResolution);
        var sourceHeight = BestPathDecisionManager.ParseHeightFromResolution(session.Resolution);
        return decidedHeight > 0 && decidedHeight < sourceHeight ? decidedHeight : 0;
    }

    private static string ResolveTempDirectory(Vora.Domain.Entities.Settings.ServerSetting settings) =>
        StreamManager.ResolveTempDirectory(settings);
}
