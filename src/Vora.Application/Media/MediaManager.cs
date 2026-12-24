using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.FileSystem;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media.Requests;
using Vora.Application.Media.ViewModels;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Media;

public interface IMediaManager
{
    Task<MediaDetailsVM?> GetMediaItemAsync(Guid id, Guid? profileId, bool hasAllAccess, List<Guid> allowedLibs, List<string> allowedMovieRatings, List<string> allowedTvRatings, bool blockUnrated);
    Task<IEnumerable<LibraryItemVM>> GetLibraryContentAsync(Guid libraryId, Guid? profileId, bool hasAllAccess, List<Guid> allowedLibs, List<string> allowedMovieRatings, List<string> allowedTvRatings, bool blockUnrated);
    Task<MediaDetailsVM?> GetMediaItemAsync(Guid id);
    Task<SeasonDetailsVM?> GetSeasonDetailsAsync(Guid seasonId, MediaAccessFilter access);
    Task<List<MediaMarkerVM>> GetMarkersAsync(Guid mediaItemId);
    Task ReplaceMarkersAsync(Guid mediaItemId, IEnumerable<MediaMarkerVM> markers);
    Task<bool> GetMarkersLockedAsync(Guid mediaItemId);
    Task SetMarkersLockedAsync(Guid mediaItemId, bool locked);
    Task<MarkerCoverageVM> GetLibraryMarkerCoverageAsync(Guid libraryId);
    Task UpdateMediaMetadataAsync(Guid id, UpdateMediaRequest request);
    Task UpdateSeasonMetadataAsync(Guid id, UpdateSeasonRequest request);
    Task DeleteMediaAsync(Guid id);
    Task TriggerTargetedScanAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<TrashMediaItemVM>> GetTrashAsync();
    Task RestoreFromTrashAsync(Guid id);
    Task<int> PurgeExpiredTrashAsync(int retentionDays);
}

public class MediaManager : IMediaManager
{
    private const string OverlayMarker = "_overlay_";
    private const string CustomArtworkUrlPrefix = "/api/artwork/custom/";

    private readonly IMediaRepository _repository;
    private readonly IClientNotifier _notifier;
    private readonly ITaskQueueManager _taskQueueManager;
    private readonly ISystemSettingsRepository _settingsRepository;
    private readonly IEnumerable<ILocalMediaScannerProvider> _scanners;
    private readonly StoragePathsOptions _storagePaths;
    private readonly Vora.Application.Thumbnails.IVideoThumbnailStorageService _thumbnailStorage;
    private readonly Vora.Application.Artwork.IArtworkThumbnailService _artworkThumbnails;
    private readonly ILogger<MediaManager> _logger;

    private readonly Vora.Application.Subtitles.ISubtitlePreExtractionManager _subtitlePreExtraction;

    private readonly Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager _onlineMarkers;

    public MediaManager(
        IMediaRepository repository,
        IClientNotifier notifier,
        ITaskQueueManager taskQueueManager,
        Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager onlineMarkers,
        ISystemSettingsRepository settingsRepository,
        IEnumerable<ILocalMediaScannerProvider> scanners,
        IOptions<StoragePathsOptions> storagePaths,
        Vora.Application.Thumbnails.IVideoThumbnailStorageService thumbnailStorage,
        Vora.Application.Artwork.IArtworkThumbnailService artworkThumbnails,
        Vora.Application.Subtitles.ISubtitlePreExtractionManager subtitlePreExtraction,
        ILogger<MediaManager> logger)
    {
        _repository = repository;
        _notifier = notifier;
        _taskQueueManager = taskQueueManager;
        _onlineMarkers = onlineMarkers;
        _settingsRepository = settingsRepository;
        _scanners = scanners;
        _storagePaths = storagePaths.Value;
        _thumbnailStorage = thumbnailStorage;
        _artworkThumbnails = artworkThumbnails;
        _subtitlePreExtraction = subtitlePreExtraction;
        _logger = logger;
    }

    public async Task<MediaDetailsVM?> GetMediaItemAsync(Guid id, Guid? profileId, bool hasAllAccess, List<Guid> allowedLibs, List<string> allowedMovieRatings, List<string> allowedTvRatings, bool blockUnrated)
    {
        var details = Shown(await _repository.GetMediaDetailsAsync(id, profileId, hasAllAccess, allowedLibs, allowedMovieRatings, allowedTvRatings, blockUnrated));
        var access = new MediaAccessFilter
        {
            HasAllLibraryAccess = hasAllAccess,
            AllowedLibraryIds = allowedLibs,
            AllowedMovieRatings = allowedMovieRatings,
            AllowedTvRatings = allowedTvRatings,
            BlockUnratedContent = blockUnrated
        };
        if (details == null || !access.IsRestricted() || details.Seasons.Count + details.Episodes.Count == 0) return details;

        var openable = await _repository.GetAccessibleIdsAsync(details.Seasons.Select(s => s.Id).Concat(details.Episodes.Select(e => e.Id)), access);
        details.Seasons = details.Seasons.Where(s => openable.Contains(s.Id)).ToList();
        details.Episodes = details.Episodes.Where(e => openable.Contains(e.Id)).ToList();
        return details;
    }

    public async Task<IEnumerable<LibraryItemVM>> GetLibraryContentAsync(Guid libraryId, Guid? profileId, bool hasAllAccess, List<Guid> allowedLibs, List<string> allowedMovieRatings, List<string> allowedTvRatings, bool blockUnrated)
    {
        var items = await _repository.GetLibraryItemsAsync(libraryId, profileId, hasAllAccess, allowedLibs, allowedMovieRatings, allowedTvRatings, blockUnrated);
        return items.GroupBy(e => $"{e.Title.ToLower().Trim()}_{e.ReleaseDate?.Year}").Select(g => g.First()).ToList();
    }

    public async Task<MediaDetailsVM?> GetMediaItemAsync(Guid id) =>
        Shown(await _repository.GetMediaDetailsAsync(id, profileId: null));

    private static MediaDetailsVM? Shown(MediaDetailsLoad? loaded)
    {
        var details = ReadyForDisplay(loaded?.Details);
        if (details == null) return null;

        details.UpcomingEpisodesJson = UpcomingEpisodes.WithoutHeld(details.UpcomingEpisodesJson, loaded!.HeldEpisodes);
        return details;
    }

    private async Task<string?> WithoutHeldUpcomingAsync(string? upcomingJson, Guid tvShowId) =>
        string.IsNullOrWhiteSpace(upcomingJson) || upcomingJson == "[]"
            ? upcomingJson
            : UpcomingEpisodes.WithoutHeld(upcomingJson, await _repository.GetHeldEpisodesForShowAsync(tvShowId));

    private static MediaDetailsVM? ReadyForDisplay(MediaDetailsVM? details)
    {
        if (details == null) return null;

        foreach (var part in details.MediaParts)
        {
            part.VideoTracks = CoverImageTracks.Without(part.VideoTracks, track => track.Codec);
        }
        ExtraNames.Apply(details);
        WithShowsRatings(details);
        return details;
    }

    private static void WithShowsRatings(MediaDetailsVM details)
    {
        if (details.ShowRatings is not { } show) return;

        var own = new OverlayRatings(details.ServerAdminRating, details.ThirdPartyRating1Name, details.ThirdPartyRating1, details.ThirdPartyRating2Name, details.ThirdPartyRating2);
        var shown = own.OrShows(show);
        details.ServerAdminRating = shown.ServerAdminRating;
        (details.ThirdPartyRating1Name, details.ThirdPartyRating1) = (shown.Rating1Name, shown.Rating1);
        (details.ThirdPartyRating2Name, details.ThirdPartyRating2) = (shown.Rating2Name, shown.Rating2);
    }

    public async Task<SeasonDetailsVM?> GetSeasonDetailsAsync(Guid seasonId, MediaAccessFilter access)
    {
        var season = await _repository.GetProjectedAsync(seasonId, SeasonDetailsVM.Projection);
        if (season == null) return null;
        season.UpcomingEpisodesJson = await WithoutHeldUpcomingAsync(season.UpcomingEpisodesJson, season.TvShowId);
        if (access.IsRestricted())
        {
            var openable = await _repository.GetAccessibleIdsAsync(season.Episodes.Select(e => e.Id), access);
            season.Episodes = season.Episodes.Where(e => openable.Contains(e.Id)).ToList();
        }
        return season;
    }

    public async Task<List<MediaMarkerVM>> GetMarkersAsync(Guid mediaItemId)
    {
        var markers = await _repository.GetMarkersAsync(mediaItemId);
        return markers
            .OrderBy(m => m.Start)
            .Select(m => new MediaMarkerVM
            {
                Type = m.Type.ToString(),
                StartSeconds = m.Start.TotalSeconds,
                EndSeconds = m.End.TotalSeconds,
                Order = m.Order,
                Origin = m.Origin.ToString()
            })
            .ToList();
    }

    public async Task ReplaceMarkersAsync(Guid mediaItemId, IEnumerable<MediaMarkerVM> markers)
    {
        var stored = await _repository.GetMarkersAsync(mediaItemId);
        var entities = markers
            .Where(m => m.EndSeconds > m.StartSeconds && m.StartSeconds >= 0)
            .Select(m => new Domain.Entities.Media.MediaItemMarker
            {
                MediaItemId = mediaItemId,
                Type = Enum.TryParse<Domain.Entities.Media.MarkerType>(m.Type, out var t) ? t : Domain.Entities.Media.MarkerType.Intro,
                Start = TimeSpan.FromSeconds(m.StartSeconds),
                End = TimeSpan.FromSeconds(m.EndSeconds),
                Order = m.Order
            })
            .ToList();
        foreach (var entity in entities)
        {
            var same = stored.FirstOrDefault(k => k.Type == entity.Type && k.Order == entity.Order
                && Math.Abs((k.Start - entity.Start).TotalSeconds) < 0.5 && Math.Abs((k.End - entity.End).TotalSeconds) < 0.5);
            entity.Origin = same?.Origin ?? Domain.Enums.MarkerOrigin.Manual;
            entity.SharedAt = same?.SharedAt;
            if (same == null) continue;
            entity.Start = same.Start;
            entity.End = same.End;
        }
        await _repository.ReplaceMarkersAsync(mediaItemId, entities);
        await _notifier.NotifyMediaAnalysisUpdatedAsync(mediaItemId);
        if (entities.Any(e => e.Origin == Domain.Enums.MarkerOrigin.Manual && e.SharedAt == null) && await _onlineMarkers.IsSharingAsync())
        {
            _taskQueueManager.QueueShareMarkers();
        }
    }

    public Task<bool> GetMarkersLockedAsync(Guid mediaItemId) =>
        _repository.AreMarkersLockedAsync(mediaItemId);

    public async Task SetMarkersLockedAsync(Guid mediaItemId, bool locked)
    {
        await _repository.SetMarkersLockedAsync(mediaItemId, locked);
        await _notifier.NotifyMediaAnalysisUpdatedAsync(mediaItemId);
    }

    public Task<MarkerCoverageVM> GetLibraryMarkerCoverageAsync(Guid libraryId) =>
        _repository.GetMarkerCoverageAsync(libraryId);

    public async Task UpdateMediaMetadataAsync(Guid id, UpdateMediaRequest request)
    {
        var item = await _repository.GetForBasicUpdateAsync(id);
        if (item == null) throw new InvalidOperationException("Media item not found.");

        ApplyPosterChange(item, request.PosterUrl);
        ApplyBackgroundChange(item, request.BackgroundUrl);
        ApplyLogoChange(item, request.LogoUrl);

        item.Title = request.Title;
        item.SortTitle = request.SortTitle;
        item.Overview = request.Overview;
        item.OriginalTitle = request.OriginalTitle;
        item.OriginalLanguage = request.OriginalLanguage;
        item.Status = request.Status;
        item.Tagline = request.Tagline;
        item.HomePage = request.HomePage;
        item.ContentRating = request.ContentRating;
        item.ReleaseDate = request.ReleaseDate;

        var identityLocks = item.LockedFields.Where(MediaMatchManager.IsIdentityLock).ToList();
        item.LockedFields = request.LockedFields
            .Where(field => !MediaMatchManager.IsIdentityLock(field))
            .Concat(identityLocks)
            .ToList();

        await _repository.UpdateMediaItemAsync(item);

        _taskQueueManager.QueueGeneratePosterOverlays(item.Id);

        await _notifier.NotifyMediaItemUpdatedAsync(item.Id);
    }

    public async Task UpdateSeasonMetadataAsync(Guid id, UpdateSeasonRequest request)
    {
        var season = await _repository.GetForBasicUpdateAsync(id);
        if (season == null) throw new InvalidOperationException("Season not found.");

        ApplyPosterChange(season, request.PosterUrl);

        season.Title = request.Title ?? season.Title;
        season.Overview = request.Overview;
        season.LockedFields = request.LockedFields;

        await _repository.UpdateMediaItemAsync(season);

        _taskQueueManager.QueueGeneratePosterOverlays(season.Id);

        await _notifier.NotifyMediaItemUpdatedAsync(id);
    }

    public async Task DeleteMediaAsync(Guid id)
    {
        var item = await _repository.GetForBasicUpdateAsync(id);
        if (item == null) return;

        var libraryId = item.LibraryId;

        CleanupOrphanedOverlay(item);
        _artworkThumbnails.RemoveThumbnailsForSource(item.PosterUrl);
        _artworkThumbnails.RemoveThumbnailsForSource(item.BackgroundUrl);
        _artworkThumbnails.RemoveThumbnailsForSource(item.LogoUrl);
        _thumbnailStorage.DeleteItemDirectory(id);
        await _subtitlePreExtraction.PurgeItemAsync(id);

        await _repository.DeleteMediaItemAsync(id);
        await _notifier.NotifyLibraryUpdatedAsync(libraryId);
    }

    public Task<List<TrashMediaItemVM>> GetTrashAsync() =>
        _repository.GetMissingMediaAsync();

    public async Task RestoreFromTrashAsync(Guid id)
    {
        var item = await _repository.GetForBasicUpdateAsync(id);
        if (item == null || item.MissingSince == null) return;

        await _repository.RestoreMissingMediaAsync(id);
        await _notifier.NotifyLibraryUpdatedAsync(item.LibraryId);
    }

    public async Task<int> PurgeExpiredTrashAsync(int retentionDays)
    {
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        var expiredIds = await _repository.GetExpiredMissingMediaIdsAsync(cutoff);

        foreach (var expiredId in expiredIds)
        {
            await DeleteMediaAsync(expiredId);
        }

        var emptySeasonIds = await _repository.GetEmptyTrashedSeasonIdsAsync();
        foreach (var seasonId in emptySeasonIds)
        {
            await DeleteMediaAsync(seasonId);
        }

        var emptyShowIds = await _repository.GetEmptyTrashedShowIdsAsync();
        foreach (var showId in emptyShowIds)
        {
            await DeleteMediaAsync(showId);
        }

        return expiredIds.Count + emptySeasonIds.Count + emptyShowIds.Count;
    }

    public async Task TriggerTargetedScanAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var item = await _repository.GetForBasicUpdateAsync(id);
        if (item == null) return;

        var libraryId = item.LibraryId;

        var settings = await _settingsRepository.GetSettingsAsync();
        var activeScannerId = settings.LocalMediaScannerProviderId;

        var scanner = _scanners.FirstOrDefault(s => s.Id == activeScannerId) ?? _scanners.FirstOrDefault();

        if (scanner == null)
        {
            throw new InvalidOperationException("No Local Media Scanner plugins are installed.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (item is Movie) await scanner.ScanMovieAsync(id);
        else if (item is TvShow) await scanner.ScanTvShowAsync(id);
        else if (item is Season) await scanner.ScanSeasonAsync(id);
        else if (item is Episode) await scanner.ScanEpisodeAsync(id);

        await _notifier.NotifyMediaItemUpdatedAsync(id);
        await _notifier.NotifyLibraryUpdatedAsync(libraryId);
    }

    private void ApplyPosterChange(MediaItem item, string? newPosterUrl)
    {
        if (string.IsNullOrEmpty(newPosterUrl) || newPosterUrl == item.PosterUrl) return;

        CleanupOrphanedOverlay(item);
        _artworkThumbnails.RemoveThumbnailsForSource(item.PosterUrl);
        item.OriginalPosterUrl = newPosterUrl;
        item.PosterUrl = newPosterUrl;
    }

    private void ApplyLogoChange(MediaItem item, string? newLogoUrl)
    {
        if (string.IsNullOrEmpty(newLogoUrl) || newLogoUrl == item.LogoUrl) return;

        _artworkThumbnails.RemoveThumbnailsForSource(item.LogoUrl);
        item.LogoUrl = newLogoUrl;
    }

    private void ApplyBackgroundChange(MediaItem item, string? newBackgroundUrl)
    {
        if (string.IsNullOrEmpty(newBackgroundUrl) || newBackgroundUrl == item.BackgroundUrl) return;

        if (item is Episode)
        {
            CleanupOrphanedOverlay(item);
            _artworkThumbnails.RemoveThumbnailsForSource(item.PosterUrl);
            item.OriginalPosterUrl = newBackgroundUrl;
        }
        _artworkThumbnails.RemoveThumbnailsForSource(item.BackgroundUrl);
        item.BackgroundUrl = newBackgroundUrl;
    }

    private void CleanupOrphanedOverlay(MediaItem item)
    {
        var overlayDir = StorageRoots.CustomArtwork(_storagePaths);

        var urlsToCheck = new[] { item.PosterUrl, item.BackgroundUrl };

        foreach (var url in urlsToCheck)
        {
            if (string.IsNullOrEmpty(url) || !url.Contains(OverlayMarker) || !url.StartsWith(CustomArtworkUrlPrefix)) continue;

            var fileName = url.Split('/').Last();
            var physicalPath = SafePathResolver.ResolveContainedFilePath(overlayDir, fileName);
            if (physicalPath == null)
            {
                _logger.LogWarning("The overlay of {MediaItemId} names a file outside the artwork folder; no file was deleted.", item.Id);
                continue;
            }
            if (!File.Exists(physicalPath)) continue;

            try
            {
                File.Delete(physicalPath);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete orphaned overlay file at {Path}.", physicalPath);
            }
        }
    }
}
