using System.Linq.Expressions;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media.Dtos;
using Vora.Application.Media.ViewModels;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Dtos;

namespace Vora.Application.Media;

public interface IMediaRepository
{
    Task<MediaMatchInfoDto?> GetMediaMatchInfoAsync(Guid mediaItemId);
    Task<List<Guid>> GetEpisodeIdsForSeasonAsync(Guid seasonId);
    Task<List<HeldEpisode>> GetHeldEpisodesForShowAsync(Guid tvShowId);

    // The detail page in two queries: the item through the access filter, then
    // its lists and, given a profile, its watch state and ratings. Null when the
    // item is missing or the viewer may not see it.
    Task<MediaDetailsLoad?> GetMediaDetailsAsync(Guid id, Guid? profileId, bool hasAllAccess = true, List<Guid>? allowedLibs = null, List<string>? allowedMovieRatings = null, List<string>? allowedTvRatings = null, bool blockUnrated = false);
    Task<List<Guid>> GetEpisodeIdsForShowAsync(Guid tvShowId);
    Task<List<string>> GetEpisodeFilePathsForShowAsync(Guid tvShowId);
    Task<Guid?> GetMovieIdByTitleAndYearAsync(string title, int? year, Guid libraryId, string? tmdbId = null, string? imdbId = null);
    Task<List<MovieFilePlacement>> GetFilesOfMoviesWithSeveralFilesAsync(Guid libraryId);
    Task<Guid?> GetMovieIdByExternalIdAsync(string? tmdbId, string? imdbId, Guid libraryId);
    Task<Guid?> GetTvShowIdByTitleAndYearAsync(string title, int? year, Guid libraryId);
    Task<Guid?> GetTvShowIdByFolderAsync(Guid libraryId, string showFolder);
    Task<Guid?> GetTvShowIdByExternalIdAsync(string? tmdbId, string? imdbId, Guid libraryId);
    Task RefreshSeriesStateAsync(Guid seasonId, DateTime? contentAddedAt);
    Task RefreshShowStateAsync(Guid showId);
    Task<List<Guid>> GetEmptyTrashedSeasonIdsAsync();
    Task<List<Guid>> GetEmptyTrashedShowIdsAsync();
    Task<Dtos.MatchedItemIds?> FindOtherItemByExternalIdAsync(Guid libraryId, Guid excludeId, bool tvShow, string source, string externalId);
    Task<bool> MediaItemExistsAsync(Guid id);
    Task<Guid?> GetSeasonIdByNumberAsync(Guid tvShowId, int seasonNumber);
    Task<Guid?> GetEpisodeIdByNumberAsync(Guid seasonId, int episodeNumber);
    Task<int> SetEpisodeEndNumbersAsync(Guid libraryId, IReadOnlyDictionary<string, EpisodeRange> rangeByFile);
    Task<List<string>> GetFirstEpisodeFilePathsAsync(Guid libraryId);
    Task WidenEpisodeRangeAsync(Guid episodeId, int endEpisodeNumber);
    Task<IReadOnlyList<Guid>> ForgetMetadataOfEpisodeRangesRefreshedBeforeAsync(DateTime cutoff);
    Task<int> RestoreMeasuredLengthsAsync();
    Task<List<Guid>> GetMediaIdsByExternalIdsAsync(List<string> tmdbIds, List<string> imdbIds);
    Task<CollectionMatchCandidatesDto> GetCollectionMatchCandidatesAsync(Guid? libraryId);
    Task<Dictionary<Guid, SeasonShowInfoDto>> GetSeasonShowInfoAsync(IReadOnlyCollection<Guid> seasonIds);
    Task<HashSet<string>> GetExistingLibraryPathsAsync(Guid libraryId);
    Task<List<string>> GetLibraryItemFilePathsAsync(Guid libraryId);
    Task<Vora.Application.Media.Dtos.TitleOwnerDto?> GetTitleOwningFileAsync(Guid libraryId, string filePath);
    Task<Guid?> GetMovieOwningFileAsync(Guid libraryId, string filePath);
    Task<Guid?> GetItemOwningFileAsync(Guid libraryId, string filePath);
    Task<Vora.Application.Media.Dtos.LocalMediaSourceDto?> GetLocalMediaSourceAsync(Guid mediaItemId);
    Task<List<Vora.Application.Media.Dtos.LocalMediaSourceDto>> GetLibraryLocalMediaSourcesAsync(Guid libraryId);
    Task ClearMetadataRefreshAsync(IReadOnlyCollection<Guid> mediaItemIds);
    Task<IEnumerable<Guid>> GetAllMediaItemIdsByLibraryAsync(Guid libraryId);
    Task<List<Guid>> GetTopLevelMediaItemIdsByLibraryAsync(Guid libraryId);
    Task<MarkerDetectionGateDto?> GetMarkerDetectionGateAsync(Guid mediaItemId);
    Task<bool> SeasonHasPendingMarkerWorkAsync(Guid seasonId, DateTime? analyzedBefore = null);
    Task<List<Guid>> GetMarkerDetectionTargetIdsAsync(Guid libraryId, DateTime? analyzedBefore = null);
    Task<List<Guid>> GetFileAnalysisTargetIdsAsync(Guid libraryId);
    Task<List<PartFileStateDto>> GetLibraryPartFileStatesAsync(Guid libraryId);
    Task MarkPartsChangedOnDiskAsync(IReadOnlyCollection<Guid> partIds);
    Task SetPartFileSizesAsync(IReadOnlyDictionary<Guid, long> sizes);
    Task<SilenceDetectionInputsDto?> GetSilenceDetectionInputsAsync(Guid mediaItemId);
    Task<List<FingerprintInputDto>> GetSeasonFingerprintInputsAsync(Guid seasonId);
    Task<Dictionary<Guid, StoredAudioFingerprintDto>> GetAudioFingerprintsForEpisodesAsync(IReadOnlyCollection<Guid> mediaItemIds);
    Task SaveAudioFingerprintAsync(Guid mediaItemId, byte[] headFingerprint, double headPointDurationSeconds, string fileIdentity);
    Task<List<string>> GetMediaFilePathsAsync(Guid mediaItemId);
    Task<Dictionary<Guid, string>> GetDisplayTitlesByIdsAsync(IReadOnlyCollection<Guid> ids);
    Task<Dictionary<Guid, string>> GetPosterUrlsByIdsAsync(IReadOnlyCollection<Guid> ids);
    Task<Dictionary<Guid, DateOnly>> GetReleaseDatesByIdsAsync(IReadOnlyCollection<Guid> ids);
    Task<T?> GetProjectedAsync<T>(Guid id, Expression<Func<MediaItem, T>> projection, bool hasAllAccess = true, List<Guid>? allowedLibs = null, List<string>? allowedMovieRatings = null, List<string>? allowedTvRatings = null, bool blockUnrated = false);
    Task<IEnumerable<T>> GetAllProjectedAsync<T>(Expression<Func<MediaItem, T>> projection, Guid? libraryId = null, string? libraryType = null, bool hasAllAccess = true, List<Guid>? allowedLibs = null, List<string>? allowedMovieRatings = null, List<string>? allowedTvRatings = null, bool blockUnrated = false);
    Task<List<LibraryItemVM>> GetLibraryItemsAsync(Guid libraryId, Guid? profileId, bool hasAllAccess, List<Guid> allowedLibs, List<string> allowedMovieRatings, List<string> allowedTvRatings, bool blockUnrated);
    Task<MediaItem?> GetForAnalysisAsync(Guid id);
    Task<MediaItem?> GetForPosterOverlayAsync(Guid id);
    Task<MediaItem?> GetForMetadataSyncAsync(Guid id);
    Task<MediaItem?> GetForVideosSyncAsync(Guid id);
    Task<IReadOnlyList<Guid>> GetLinkedVideoOwnerIdsAsync(Guid libraryId);
    Task<List<MediaItem>> GetShowChildrenForMetadataResetAsync(Guid tvShowId);
    Task<IEnumerable<Guid>> GetMediaIdsMissingMetadataAsync(Guid libraryId);
    Task<IEnumerable<Guid>> GetMediaIdsMissingArtworkAsync(Guid libraryId);
    Task<IEnumerable<Guid>> GetEnrichableMediaIdsAsync(Guid libraryId, DateTime? fullyRefreshedBefore = null, DateTime? ratingsCheckedBefore = null);
    Task MarkFullyRefreshedAsync(Guid mediaItemId);
    Task<IEnumerable<Guid>> GetMediaIdsMissingRatingsAsync(Guid libraryId, IReadOnlyDictionary<string, string>? ratingSourceNames = null, IReadOnlySet<string>? switchedOffProviderIds = null);
    Task<IReadOnlyList<(Guid ShowId, Guid EpisodeId)>> GetEpisodeIdsToRateAsync(Guid libraryId, bool missingOnly, DateTime? checkedBefore = null, IReadOnlySet<string>? switchedOffProviderIds = null);
    Task<MediaItem?> GetForRatingsRefreshAsync(Guid id);
    Task<List<Guid>> GetMediaIdsMissingTvdbIdAsync();
    Task<MediaItem?> GetForBasicUpdateAsync(Guid id);
    Task SyncMediaTracksAsync(Guid mediaPartId, List<MediaVideoTrack> incomingVideo, List<MediaAudioTrack> incomingAudio, List<MediaSubtitleTrack> incomingSubtitles);
    Task SyncExternalSubtitleTracksAsync(Guid mediaPartId, List<MediaSubtitleTrack> incomingExternal);
    Task ReplaceMarkersAsync(Guid mediaItemId, IEnumerable<MediaItemMarker> markers, bool markAnalyzed = true);
    Task<OnlineMarkerTargetDto?> GetOnlineMarkerTargetAsync(Guid mediaItemId);
    Task<List<Guid>> GetOnlineMarkerSyncTargetIdsAsync(Guid? libraryId, DateTime? checkedBefore);
    Task<List<Guid>> GetSeasonEpisodesToLookUpOnlineAsync(Guid seasonId, DateTime? askedBefore);
    Task SetOnlineMarkersCheckedAtAsync(Guid mediaItemId, DateTime checkedAt);
    Task SetMarkersAnalyzedAtAsync(Guid mediaItemId, DateTime analyzedAt);
    Task SetSeasonMarkersAnalyzedAtAsync(Guid seasonId, DateTime analyzedAt);
    Task<List<MarkerShareCandidateDto>> GetMarkersToShareAsync(int take);
    Task<int> RemoveOnlineEndMarkersFromEpisodeRangesAsync();
    Task MarkMarkersSharedAsync(IReadOnlyCollection<MarkerShareCandidateDto> markers, DateTime sharedAt);
    Task TreatMarkersAsDetectedAsync(Guid mediaItemId);
    Task<int> RemoveLibraryMarkersAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<List<MediaItemMarker>> GetMarkersForSeasonAsync(Guid seasonId);
    Task<List<MediaItemMarker>> GetMarkersAsync(Guid mediaItemId);
    Task<(bool MidStinger, bool PostStinger)> GetStingerFlagsAsync(Guid mediaItemId);
    Task<MarkerCoverageVM> GetMarkerCoverageAsync(Guid libraryId);
    Task<(int Total, int WithThumbnails)> GetVideoThumbnailCoverageAsync(Guid libraryId);
    Task<List<Guid>> GetVideoThumbnailTargetIdsAsync(Guid libraryId, string currentSpriteVersion, bool includeCompleted, DateTime? generatedBefore = null);
    Task<List<Vora.Application.Subtitles.SubtitleExtractionTargetDto>> GetSubtitleExtractionTargetsForItemAsync(Guid mediaItemId);
    Task<List<Vora.Application.Subtitles.SubtitleExtractionTargetDto>> GetSubtitleExtractionTargetsForLibraryAsync(Guid libraryId);
    Task<HashSet<Guid>> GetAllMediaPartIdsAsync();
    Task<Guid?> GetPrimaryMediaPartIdAsync(Guid mediaItemId);
    Task<Vora.Application.Subtitles.ViewModels.SubtitleSearchFactsDto?> GetSubtitleSearchFactsAsync(Guid mediaItemId);
    Task AddSubtitleTrackAsync(MediaSubtitleTrack track);
    Task<MediaItem?> GetItemWithPartsForThumbnailsAsync(Guid mediaItemId);
    Task<Vora.Application.Thumbnails.ThumbnailSource?> GetThumbnailSourceAsync(Guid mediaItemId, Guid? partId);
    Task<bool> AnyWithSpritesToSplitAsync(string legacyVersion);
    Task<List<Guid>> GetIdsWithSpritesToSplitAsync(string legacyVersion);
    Task<bool> AreMarkersLockedAsync(Guid mediaItemId);
    Task SetMarkersLockedAsync(Guid mediaItemId, bool locked);
    Task<bool> AreThumbnailsLockedAsync(Guid mediaItemId);
    Task SetThumbnailsLockedAsync(Guid mediaItemId, bool locked);
    Task UpdateMediaItemAsync(MediaItem item);
    Task SaveChangesAsync();
    Task ReleaseTrackedEntitiesAsync();
    Task AddMediaItemAsync(MediaItem item);
    Task AddMediaVideosAsync(IEnumerable<MediaVideo> videos);
    Task RemoveMediaVideosAsync(IEnumerable<MediaVideo> videos);
    Task AddMediaExtraAsync(MediaExtra extra);
    Task<List<string>> GetTvShowExtraFilePathsAsync(Guid libraryId);
    Task<int> MoveTvShowExtrasToSeasonsAsync(Guid libraryId, IReadOnlyDictionary<string, int> seasonByFile);
    Task DeleteMediaByFilePathAsync(string filePath);
    Task<Guid?> MarkMediaMissingByFilePathAsync(string filePath);
    Task<int> RestoreTrashedTitlesWithFilesAsync(Guid libraryId);
    Task<bool> AnyMediaUnderPathAsync(string folderPath);
    Task<MissingUnderPath> MarkMediaMissingUnderPathAsync(string folderPath);
    Task<List<LocalExtraFile>> GetLocalExtraFilesAsync(Guid libraryId, Guid? titleId = null);
    Task<List<Guid>> RemoveExtraPartsAsync(IReadOnlyCollection<Guid> partIds);
    Task<List<TrashMediaItemVM>> GetMissingMediaAsync();
    Task<List<Guid>> GetExpiredMissingMediaIdsAsync(DateTime cutoffUtc);
    Task RestoreMissingMediaAsync(Guid id);
    Task DeleteMediaItemAsync(Guid id);
    Task AddMediaPartAsync(MediaPart part);
    Task SyncItemEditionFromPartsAsync(Guid mediaItemId);
    Task AddMediaCastMembersAsync(IEnumerable<MediaCastMember> castMembers);
    Task RemoveMediaCastMembersAsync(IEnumerable<MediaCastMember> castMembers);
    Task SetMediaCompaniesAsync(Guid mediaItemId, IEnumerable<int> companyIds);
    Task SetMediaCountriesAsync(Guid mediaItemId, IEnumerable<string> countryIsoCodes);
    Task SetMediaGenresAsync(Guid mediaItemId, IEnumerable<int> genreIds);
    Task SetTvNetworksAsync(Guid tvShowId, IEnumerable<Network> networks);
    Task<bool> MediaExistsByExternalIdAsync(string externalId, string type);
    Task<HashSet<string>> GetExistingExternalIdsAsync(IEnumerable<string> externalIds, string type, MediaAccessFilter? access = null);
    Task<Dictionary<string, Guid>> GetLocalIdsByExternalIdsAsync(IEnumerable<string> externalIds, string type, MediaAccessFilter? access = null);
    Task<HashSet<Guid>> GetAccessibleIdsAsync(IEnumerable<Guid> mediaItemIds, MediaAccessFilter access);
    Task<Guid?> GetExtraOwnerIdAsync(Guid extraId);
    Task<string?> GetTmdbIdAsync(Guid mediaItemId);
    Task<Dictionary<string, Guid>> GetLibraryIdsByTmdbIdsAsync(IEnumerable<string> tmdbIds);
    Task<Dictionary<string, Vora.Application.Calendar.LibraryMatch>> GetLibraryMatchesByTmdbIdsAsync(IEnumerable<string> tmdbIds, MediaAccessFilter? access = null);
    Task<List<MediaItem>> GetItemsPendingOverlayGenerationAsync(Guid libraryId, DateTime maxTemplateUpdatedDate, int currentLayoutVersion);
    Task<bool> AnyItemHasOverlayAppliedAsync(Guid libraryId);
    Task<bool> AnyOverlayFromAnotherLayoutAsync(int currentLayoutVersion);
    Task<HashSet<string>> GetReferencedOverlayFileNamesAsync();
    Task<string?> GetParentContentRatingAsync(Guid mediaItemId);

    // The ratings an item's poster overlay draws; null for an unknown item. A
    // season's overlay borrows the ones it lacks from its show's.
    Task<Vora.Application.Posters.OverlayRatings?> GetOverlayRatingsAsync(Guid mediaItemId);

    // A show's seasons, for redrawing their overlays after the show's ratings
    // change. Empty for anything that isn't a show.
    Task<List<Guid>> GetSeasonIdsOfShowAsync(Guid showId);

    // Sends a show's already-overlaid seasons back to the overlay step, because
    // the show's ratings they may be drawing changed.
    Task MarkSeasonOverlaysStaleAsync(Guid showId);

    Task<List<StoredSeasonRatings>> GetStoredSeasonRatingsAsync(Guid libraryId);
    Task SetSeasonRatingsAsync(IReadOnlyCollection<StoredSeasonRatings> ratings);
}