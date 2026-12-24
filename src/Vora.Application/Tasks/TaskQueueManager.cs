using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Vora.Application.Analysis;
using Vora.Application.Analysis.OnlineMarkers;
using Vora.Application.Artwork;
using Vora.Application.Collections;
using Vora.Application.Iptv;
using Vora.Application.Libraries;
using Vora.Application.Maintenance;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Notifications;
using Vora.Application.Posters;
using Vora.Application.Recommendations;
using Vora.Application.Tasks.Dtos;
using Vora.Application.Tasks.ViewModels;
using Vora.Domain.Enums;
using Vora.Domain.Entities.Library;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tasks;

public interface ITaskQueueManager
{
    void QueueLibraryAdded(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null);
    void QueueLibraryUpdated(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null);
    void QueueScanLibrary(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null);
    void QueueDeleteLibrary(Guid libraryId, string? libraryName = null);
    void QueueRefreshLibraryMetadata(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null);
    void QueueAnalyzeLibraryMediaContent(Guid libraryId, string? libraryName = null, bool forceOverride = false, bool isScheduleTrigger = false);
    void QueueScanMediaItem(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false, Guid? libraryId = null);
    void QueueScanNewFile(Guid libraryId, string filePath);
    void QueueRereadChangedFiles(Guid libraryId, IReadOnlyList<string> filePaths);
    void QueueLibraryPostScan(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null);
    void QueueLibraryAnalysis(Guid libraryId, string? libraryName, LibraryAnalysisReason reason, DateTime? since = null);
    void QueueScanNewMusicFile(Guid libraryId, string filePath);
    void QueueRefreshMediaItemMetadata(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false, Guid? libraryId = null);
    void QueueRefreshMatchedMediaItem(Guid mediaItemId, Guid libraryId, bool isTvShow);
    void QueueLocalMetadataSync(Guid libraryId, string? libraryName = null, DateTime? since = null);
    void QueueRefreshLibraryVideos(Guid libraryId, string? libraryName = null);
    void QueueAnalyzeMediaItemContent(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false);
    void QueueArtworkProviderSwap(Guid libraryId, string libraryName);
    void QueueRefreshLibraryRatings(Guid libraryId, bool forceOverride = false, DateTime? since = null);
    void QueueRefreshMediaItemArtwork(Guid mediaItemId, bool forceOverride = false, Guid? libraryId = null);
    void QueueRefreshArtistArtwork(Guid artistId, string? artistName = null, bool forceOverride = false);
    void QueueRefreshAlbumArtwork(Guid albumId, string? albumName = null, bool forceOverride = false);
    void QueueRefreshAllActorMetadata();
    void QueueResolveTvdbIds();
    void QueueMergeDuplicateShows();
    void QueueRemoveOrphanedMedia(string filePath, Guid? libraryId = null);
    void QueueRemoveMissingMediaUnder(string folderPath, Guid? libraryId = null);
    void QueueCollectionChronologySync(Guid collectionId, string title, bool force = false);
    void QueueCollectionContentSync(Guid collectionId, string title);
    void QueueGeneratePosterOverlays(Guid mediaItemId);
    void QueueFullCollectionSync(Guid collectionId, string title, bool hasContentSync, bool hasChronologySort);
    void QueueReevaluateCollectionOrder(Guid collectionId);
    Guid EnqueueTask(string name, Func<CancellationToken, IServiceProvider, Task> workItem, Func<IServiceProvider, Task<string?>>? nameResolver = null, string? resourceKey = null, string? dedupeKey = null, bool rerunIfRunning = false);
    bool CancelTask(Guid taskId);
    int CancelTasksForLibrary(Guid libraryId);
    CancellationToken? GetTaskCancellationToken(Guid taskId);
    void UpdateTaskName(Guid taskId, string name);
    void UpdateTaskNames(IReadOnlyDictionary<Guid, string> names);
    Func<IServiceProvider, Task<string?>>? GetTaskNameResolver(Guid taskId);
    IAsyncEnumerable<QueuedTaskDto> DequeueAsync(CancellationToken cancellationToken);
    void MarkTaskAsRunning(Guid taskId);
    void ReportProgress(string? detail);
    void RemoveTask(Guid taskId, bool interrupted = false);
    IEnumerable<QueuedTaskVM> GetAllTasks();
    QueuedTaskPageVM GetTaskPage(int skip, int take);
    void QueueGenerateAiEmbeddings();
    void QueueGenerateLibraryPosterOverlays(Guid libraryId, string? libraryName = null);
    void QueueOverlayOrphanSweep();
    void QueueUnusedFileRemoval();
    void QueueIptvEpgSync();
    void QueueIptvScheduledSync();
    void QueueIptvHealthCheck(Guid playlistId, string? playlistName = null);
    void QueueGenerateLibraryVideoThumbnails(Guid libraryId, string? libraryName = null, bool forceOverride = false, bool isScheduleTrigger = false, bool isAdditionTrigger = false);
    void QueueLibraryThumbnails(Guid libraryId, string? libraryName, LibraryThumbnailReason reason, DateTime? since = null);
    Task WaitForLibraryTasksToStopAsync(Guid libraryId, IReadOnlyCollection<Guid>? mediaItemIds = null, CancellationToken cancellationToken = default);
    void QueueRemoveLibraryVideoThumbnails(Guid libraryId, string? libraryName = null);
    void QueueRemoveLibraryMarkers(Guid libraryId, string? libraryName = null);
    void QueueGenerateMediaItemVideoThumbnails(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false);
    void QueuePreExtractMediaItemSubtitles(Guid mediaItemId, string? mediaItemName = null, Guid? libraryId = null);
    void QueuePreExtractLibrarySubtitles(Guid libraryId, string? libraryName = null);
    void QueueSubtitleBackfill();
    void QueueSplitVideoThumbnailSheets();
    void QueueRefreshMusicPopularity();
    void QueueSyncOnlineMarkers(Guid? libraryId = null, string? libraryName = null);
    void QueueShareMarkers();
    void QueueFindMarkersOnPlayback(Guid mediaItemId, string? mediaItemName = null);
    void QueueRateMusicContent();
    void QueueGenerateAiPlaylists(bool force = false);
    void QueuePrepareMusicForAiPlaylists();
}

public class TaskQueueManager : ITaskQueueManager
{
    private const int AiEmbeddingsBatchSize = 100;
    private const string PendingStatus = "Pending";
    private const string RunningStatus = "Running";
    private const string CancellingStatus = "Cancelling";
    private const int MaxTaskPageSize = 200;
    private static readonly TimeSpan ProgressNotifyInterval = TimeSpan.FromMilliseconds(500);

    private readonly IClientNotifier _notifier;
    private readonly Channel<QueuedTaskDto> _queue = Channel.CreateUnbounded<QueuedTaskDto>();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _taskTokens = new();
    private readonly ConcurrentDictionary<Guid, QueuedTaskDto> _taskStates = new();

    // The task whose work is running on THIS async flow. AsyncLocal (not a
    // single field) because the scheduler runs several tasks concurrently — a
    // shared _runningTaskId let one task's progress overwrite another's and, once
    // the other finished and nulled it, froze the survivor's label entirely.
    private static readonly AsyncLocal<Guid?> _currentTaskId = new();
    private DateTime _lastProgressNotifyUtc = DateTime.MinValue;
    private readonly ConcurrentDictionary<Guid, LibraryAnalysisReason> _analysisReasons = new();
    private readonly ConcurrentDictionary<Guid, LibraryThumbnailReason> _thumbnailReasons = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _analysisSince = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _thumbnailSince = new();
    private static readonly TimeSpan LibraryStopPollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan LibraryStopTimeout = TimeSpan.FromMinutes(5);

    private readonly ITaskJournal _journal;

    public TaskQueueManager(IClientNotifier notifier, ITaskJournal journal)
    {
        _notifier = notifier;
        _journal = journal;
    }

    public void QueueLibraryAdded(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null)
    {
        var forcedSince = ForcedSince(forceOverride, since);
        Enqueue($"Auto-Ingest Library: {ResolveDisplayName(libraryId, libraryName)}", (ct, sp) =>
            RunFullLibraryWorkflowAsync(sp, libraryId, libraryName, forceOverride, forcedSince, ct),
            libraryName == null ? LibraryLabel(libraryId, "Auto-Ingest Library: {0}") : null,
            resourceKey: LibraryKey(libraryId),
            dedupeKey: forceOverride ? LibraryForcedScanKey(libraryId) : LibraryScanKey(libraryId),
            libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueLibraryAdded), new { libraryId, libraryName, forceOverride, since = forcedSince }));
    }

    public void QueueLibraryUpdated(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null)
    {
        var forcedSince = ForcedSince(forceOverride, since);
        Enqueue($"Update Library: {ResolveDisplayName(libraryId, libraryName)}", (ct, sp) =>
            RunFullLibraryWorkflowAsync(sp, libraryId, libraryName, forceOverride, forcedSince, ct),
            libraryName == null ? LibraryLabel(libraryId, "Update Library: {0}") : null,
            resourceKey: LibraryKey(libraryId),
            dedupeKey: forceOverride ? LibraryForcedScanKey(libraryId) : LibraryScanKey(libraryId),
            rerunIfRunning: true,
            libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueLibraryUpdated), new { libraryId, libraryName, forceOverride, since = forcedSince }));
    }

    public void QueueScanLibrary(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null)
    {
        var forcedSince = ForcedSince(forceOverride, since);
        Enqueue($"Scan Library: {ResolveDisplayName(libraryId, libraryName)}", (ct, sp) =>
            RunFullLibraryWorkflowAsync(sp, libraryId, libraryName, forceOverride, forcedSince, ct),
            libraryName == null ? LibraryLabel(libraryId, "Scan Library: {0}") : null,
            dedupeKey: forceOverride ? LibraryForcedScanKey(libraryId) : LibraryScanKey(libraryId),
            resourceKey: LibraryKey(libraryId),
            libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueScanLibrary), new { libraryId, libraryName, forceOverride, since = forcedSince }));
    }

    public void QueueDeleteLibrary(Guid libraryId, string? libraryName = null)
    {
        // Every ingestion task for a library shares its resource key, and the
        // dispatcher is FIFO within a key — so the delete queued BEHIND whatever
        // was already in flight. Deleting a library with a full scan pending
        // meant watching hundreds of scans of the very thing being deleted run
        // to completion first. Cancel them before enqueuing, never after, or the
        // delete cancels itself.
        CancelTasksForLibrary(libraryId);

        Enqueue($"Delete Library: {ResolveDisplayName(libraryId, libraryName)}", async (ct, sp) =>
            {
                var manager = sp.GetRequiredService<Vora.Application.Libraries.ILibraryManager>();
                await manager.DeleteLibraryAsync(libraryId, ct);
            },
            libraryName == null ? LibraryLabel(libraryId, "Delete Library: {0}") : null,
            resourceKey: LibraryKey(libraryId), recipe: TaskRecipe.Of(nameof(QueueDeleteLibrary), new { libraryId, libraryName }));
    }

    public void QueueRefreshLibraryMetadata(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null)
    {
        var forcedSince = ForcedSince(forceOverride, since);
        Enqueue($"Refresh Metadata for Library: {ResolveDisplayName(libraryId, libraryName)}", async (ct, sp) =>
        {
            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();

            if (forcedSince is DateTime refreshedBefore)
            {
                await metadataManager.TriggerLibraryEnrichmentAsync(libraryId, forceOverride: true, fullyRefreshedBefore: refreshedBefore, cancellationToken: ct);
            }
            else
            {
                await metadataManager.TriggerLibraryMetadataRefreshAsync(libraryId, cancellationToken: ct);
                await metadataManager.TriggerLibraryArtworkRefreshAsync(libraryId, cancellationToken: ct);
                await metadataManager.TriggerLibraryRatingsRefreshAsync(libraryId, cancellationToken: ct);
            }
            await metadataManager.TriggerActorMetadataRefreshAsync(ct);

            // Artists and albums are not MediaItems, so none of the calls above
            // touch them. Without this, "Refresh metadata" on a music library did
            // nothing for its artwork at all.
            await sp.GetRequiredService<IMusicManager>().RefreshLibraryArtworkFromProvidersAsync(libraryId, forceOverride, forcedSince, ct);

            await overlayManager.RunLibraryOverlaySyncAsync(libraryId, ct);
        }, resourceKey: LibraryKey(libraryId), libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueRefreshLibraryMetadata), new { libraryId, libraryName, forceOverride, since = forcedSince }));
    }

    public void QueueLibraryPostScan(Guid libraryId, string? libraryName = null, bool forceOverride = false, DateTime? since = null) =>
        QueueLibraryAnalysis(libraryId, libraryName, forceOverride ? LibraryAnalysisReason.Addition | LibraryAnalysisReason.Force : LibraryAnalysisReason.Addition, since);

    public void QueueLibraryAnalysis(Guid libraryId, string? libraryName, LibraryAnalysisReason reason, DateTime? since = null)
    {
        _analysisReasons.AddOrUpdate(libraryId, reason, (_, existing) => existing | reason);
        var forcedSince = ForcedSince(reason.HasFlag(LibraryAnalysisReason.Force), since);
        if (forcedSince is DateTime forcedAt) _analysisSince.AddOrUpdate(libraryId, forcedAt, (_, existing) => Later(existing, forcedAt));
        Enqueue($"Analyze Library: {ResolveDisplayName(libraryId, libraryName)}", (ct, sp) =>
            RunLibraryAnalysisAsync(sp, libraryId, libraryName, TakeAnalysisReasons(libraryId), TakeSince(_analysisSince, libraryId), ct),
            libraryName == null ? LibraryLabel(libraryId, "Analyze Library: {0}") : null,
            resourceKey: LibraryMaintenanceKey(libraryId),
            dedupeKey: LibraryAnalyzeKey(libraryId),
            rerunIfRunning: true,
            libraryId: libraryId,
            onCancelled: () =>
            {
                _analysisReasons.TryRemove(libraryId, out _);
                _analysisSince.TryRemove(libraryId, out _);
            },
            recipe: TaskRecipe.Of(nameof(QueueLibraryAnalysis), new { libraryId, libraryName, reason = (int)reason, since = forcedSince }),
            mergeRecipe: existing => WithLaterSince(existing.WithNumber("reason", existing.Number("reason") | (int)reason), forcedSince));
    }

    public LibraryAnalysisReason TakeAnalysisReasons(Guid libraryId) =>
        _analysisReasons.TryRemove(libraryId, out var reasons) ? reasons : LibraryAnalysisReason.None;

    public LibraryThumbnailReason PendingThumbnailReasons(Guid libraryId) =>
        _thumbnailReasons.TryGetValue(libraryId, out var reasons) ? reasons : LibraryThumbnailReason.None;

    public LibraryAnalysisReason PendingAnalysisReasons(Guid libraryId) =>
        _analysisReasons.TryGetValue(libraryId, out var reasons) ? reasons : LibraryAnalysisReason.None;

    private LibraryThumbnailReason TakeThumbnailReasons(Guid libraryId) =>
        _thumbnailReasons.TryRemove(libraryId, out var reasons) ? reasons : LibraryThumbnailReason.None;

    private static DateTime? TakeSince(ConcurrentDictionary<Guid, DateTime> sinceByLibrary, Guid libraryId) =>
        sinceByLibrary.TryRemove(libraryId, out var since) ? since : null;

    private static DateTime? ForcedSince(bool forced, DateTime? since) => forced ? since ?? DateTime.UtcNow : null;

    private static DateTime Later(DateTime first, DateTime second) => first > second ? first : second;

    private static TaskRecipe WithLaterSince(TaskRecipe recipe, DateTime? since) =>
        since is DateTime added
            ? recipe.WithTime("since", recipe.Time("since") is DateTime saved ? Later(saved, added) : added)
            : recipe;

    public void QueueAnalyzeLibraryMediaContent(Guid libraryId, string? libraryName = null, bool forceOverride = false, bool isScheduleTrigger = false) =>
        QueueLibraryAnalysis(libraryId, libraryName,
            forceOverride ? LibraryAnalysisReason.Force
            : isScheduleTrigger ? LibraryAnalysisReason.Schedule
            : LibraryAnalysisReason.Manual);

    public void QueueScanMediaItem(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false, Guid? libraryId = null)
    {
        Enqueue($"Scan Media Item: {ResolveDisplayName(mediaItemId, mediaItemName)}", async (ct, sp) =>
        {
            var mediaManager = sp.GetRequiredService<IMediaManager>();
            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            var analyzerManager = sp.GetRequiredService<IMediaAnalyzerManager>();
            var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();

            var itemLibraryId = libraryId ?? await sp.GetRequiredService<IMediaRepository>().GetProjectedAsync(mediaItemId, m => (Guid?)m.LibraryId);
            if (itemLibraryId.HasValue) await sp.GetRequiredService<IDeletedExtrasManager>().RemoveDeletedExtrasAsync(itemLibraryId.Value, mediaItemId, ct);

            await mediaManager.TriggerTargetedScanAsync(mediaItemId, ct);
            await analyzerManager.TriggerMediaItemFileAnalysisAsync(mediaItemId, mediaItemName, ct);

            await metadataManager.RefreshTitleAsync(mediaItemId, forceOverride, ct);
            await metadataManager.TriggerActorMetadataRefreshAsync(ct);

            await analyzerManager.TriggerMediaItemSilenceDetectionAsync(mediaItemId, mediaItemName, forceOverride: forceOverride, isAdditionTrigger: true, cancellationToken: ct);

            await overlayManager.GenerateOverlaysForMediaAsync(mediaItemId, ct);

            if (itemLibraryId.HasValue) await QueueAdditionThumbnailsIfWantedAsync(sp, itemLibraryId.Value, null);
        },
        mediaItemName == null ? MediaLabel(mediaItemId, "Scan Media Item: {0}") : null,
        resourceKey: libraryId.HasValue ? LibraryKey(libraryId.Value) : null,
        libraryId: libraryId,
        mediaItemId: mediaItemId, recipe: TaskRecipe.Of(nameof(QueueScanMediaItem), new { mediaItemId, mediaItemName, forceOverride, libraryId }));
    }

    public void QueueScanNewMusicFile(Guid libraryId, string filePath)
    {
        Enqueue($"Scan File: {Path.GetFileName(filePath)}", async (ct, sp) =>
        {
            var libraryManager = sp.GetRequiredService<ILibraryManager>();
            await libraryManager.TriggerMusicFileScanAsync(libraryId, filePath, ct);
        }, resourceKey: LibraryKey(libraryId), libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueScanNewMusicFile), new { libraryId, filePath }));
    }

    public void QueueScanNewFile(Guid libraryId, string filePath)
    {
        Enqueue($"Scan File: {Path.GetFileName(filePath)}", async (ct, sp) =>
        {
            var libraryManager = sp.GetRequiredService<ILibraryManager>();
            var result = await libraryManager.TriggerFileScanAsync(libraryId, filePath, ct);
            if (result.MediaItemId == null)
            {
                if (await RereadKnownFileAsync(sp, libraryId, filePath, ct))
                    await QueueAdditionThumbnailsIfWantedAsync(sp, libraryId, null);
                return;
            }
            var itemId = result.MediaItemId.Value;

            var analyzerManager = sp.GetRequiredService<IMediaAnalyzerManager>();
            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();

            ct.ThrowIfCancellationRequested();
            await analyzerManager.TriggerMediaItemFileAnalysisAsync(itemId, null, ct);

            // Analysis has just written this item's subtitle tracks, so the
            // pre-extraction target is known. Queued rather than awaited: it
            // runs on its own throttled key and must not hold up the ingest.
            sp.GetRequiredService<ITaskQueueManager>().QueuePreExtractMediaItemSubtitles(itemId, libraryId: libraryId);

            await metadataManager.RefreshTitleAsync(itemId, false, ct);

            // A brand-new season's poster/episode-count come from the parent
            // show's mapping — refresh the show ONCE, only when a new season was
            // created, so a season-folder copy doesn't trigger a metadata flood.
            if (result.NewSeasonCreated && result.ParentShowId.HasValue)
            {
                await metadataManager.TriggerMediaItemMetadataRefreshAsync(result.ParentShowId.Value, false, ct);
            }

            // Actor entity metadata (bios, photos) is NOT refreshed per file:
            // TriggerActorMetadataRefreshAsync fetches up to 50 actors from TMDB
            // each call, which is crippling when a whole library is ingested one
            // file at a time. The item's own cast is already linked by the
            // metadata refresh above; actor entities are enriched by the nightly
            // scan and the full-library workflow.
            await analyzerManager.TriggerMediaItemSilenceDetectionAsync(itemId, null, isAdditionTrigger: true, cancellationToken: ct);
            await overlayManager.GenerateOverlaysForMediaAsync(itemId, ct);

            var collectionMembership = sp.GetRequiredService<CollectionMembershipService>();
            await collectionMembership.CheckMediaItemForCollectionsAsync(itemId, ct);

            // A per-file ingest can spawn a duplicate show row — e.g. adding a
            // second-resolution copy whose folder carries no external-id tag, so
            // scan-time title/year dedup can't link it to the existing show. Now
            // that metadata has resolved the external ids, fold duplicates together
            // by external id so the new file becomes another version/part rather
            // than a parallel show — the same self-heal the full-library scan runs.
            // No-op when there are no duplicates.
            if (result.ParentShowId.HasValue)
            {
                var dedupeManager = sp.GetRequiredService<IMediaDedupeManager>();
                await dedupeManager.MergeDuplicateTvShowsAsync(libraryId, ct);
            }

            await QueueAdditionThumbnailsIfWantedAsync(sp, libraryId, null);
        }, resourceKey: LibraryKey(libraryId), libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueScanNewFile), new { libraryId, filePath }));
    }

    public void QueueRereadChangedFiles(Guid libraryId, IReadOnlyList<string> filePaths)
    {
        var paths = filePaths.Distinct(StringComparer.Ordinal).ToList();
        if (paths.Count == 0) return;

        Enqueue(paths.Count == 1 ? $"Re-read Changed File: {Path.GetFileName(paths[0])}" : $"Re-read {paths.Count} Changed Files", async (ct, sp) =>
        {
            var libraryType = await sp.GetRequiredService<ILibraryRepository>().GetProjectedByIdAsync(libraryId, l => (LibraryType?)l.Type);
            if (libraryType == null) return;

            var progress = sp.GetRequiredService<ITaskProgressReporter>();
            var libraryManager = sp.GetRequiredService<ILibraryManager>();
            var reread = 0;
            for (var i = 0; i < paths.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress.Report($"{Path.GetFileName(paths[i])} ({i + 1}/{paths.Count})");
                var changed = libraryType == LibraryType.Music
                    ? await libraryManager.TriggerMusicFileRereadAsync(libraryId, paths[i], ct) != null
                    : await RereadKnownFileAsync(sp, libraryId, paths[i], ct);
                if (changed) reread++;
            }

            if (reread > 0 && libraryType != LibraryType.Music) await QueueAdditionThumbnailsIfWantedAsync(sp, libraryId, null);
        }, resourceKey: LibraryKey(libraryId), libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueRereadChangedFiles), new { libraryId, filePaths = paths }));
    }

    internal static async Task<bool> RereadKnownFileAsync(IServiceProvider sp, Guid libraryId, string filePath, CancellationToken ct)
    {
        if (await sp.GetRequiredService<IMediaRepository>().GetItemOwningFileAsync(libraryId, filePath) is not Guid itemId) return false;

        var analyzer = sp.GetRequiredService<IMediaAnalyzerManager>();
        if (!await analyzer.AnalyzeChangedFileAsync(itemId, ct)) return false;

        sp.GetRequiredService<ITaskQueueManager>().QueuePreExtractMediaItemSubtitles(itemId, libraryId: libraryId);
        await analyzer.TriggerMediaItemSilenceDetectionAsync(itemId, null, isAdditionTrigger: true, cancellationToken: ct);
        await sp.GetRequiredService<IPosterOverlayManager>().GenerateOverlaysForMediaAsync(itemId, ct);
        return true;
    }

    public void QueueRefreshMediaItemMetadata(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false, Guid? libraryId = null)
    {
        Enqueue($"Refresh Metadata for Media Item: {ResolveDisplayName(mediaItemId, mediaItemName)}", async (ct, sp) =>
        {
            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();

            await metadataManager.RefreshTitleAsync(mediaItemId, forceOverride, ct);
            await metadataManager.TriggerActorMetadataRefreshAsync(ct);

            await overlayManager.GenerateOverlaysForMediaAsync(mediaItemId, ct);
        },
        mediaItemName == null ? MediaLabel(mediaItemId, "Refresh Metadata for Media Item: {0}") : null,
        resourceKey: libraryId.HasValue ? LibraryKey(libraryId.Value) : null,
        libraryId: libraryId,
        mediaItemId: mediaItemId, recipe: TaskRecipe.Of(nameof(QueueRefreshMediaItemMetadata), new { mediaItemId, mediaItemName, forceOverride, libraryId }));
    }

    public void QueueRefreshMatchedMediaItem(Guid mediaItemId, Guid libraryId, bool isTvShow)
    {
        Enqueue($"Refresh Matched Media Item: {ResolveDisplayName(mediaItemId, null)}", async (ct, sp) =>
        {
            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();

            await metadataManager.RefreshTitleAsync(mediaItemId, true, ct);
            await overlayManager.GenerateOverlaysForMediaAsync(mediaItemId, ct);

            if (isTvShow)
            {
                var dedupeManager = sp.GetRequiredService<IMediaDedupeManager>();
                await dedupeManager.MergeDuplicateTvShowsAsync(libraryId, ct);
            }
        }, resourceKey: LibraryKey(libraryId), libraryId: libraryId, mediaItemId: mediaItemId, recipe: TaskRecipe.Of(nameof(QueueRefreshMatchedMediaItem), new { mediaItemId, libraryId, isTvShow }));
    }

    public void QueueLocalMetadataSync(Guid libraryId, string? libraryName = null, DateTime? since = null)
    {
        var askedAt = since ?? DateTime.UtcNow;
        Enqueue($"Read Local Metadata: {ResolveDisplayName(libraryId, libraryName)}", async (ct, sp) =>
        {
            await SyncLocalMetadataAsync(sp, libraryId, askedAt, ct);

            var libraryType = await sp.GetRequiredService<ILibraryRepository>().GetProjectedByIdAsync(libraryId, l => (LibraryType?)l.Type);
            if (libraryType == LibraryType.TvShow)
            {
                await sp.GetRequiredService<Vora.Application.Media.IMediaDedupeManager>().MergeDuplicateTvShowsAsync(libraryId, ct);
            }

            await sp.GetRequiredService<IMetadataManager>().TriggerActorMetadataRefreshAsync(ct);
            await sp.GetRequiredService<IPosterOverlayManager>().RunLibraryOverlaySyncAsync(libraryId, ct);
        },
        libraryName == null ? LibraryLabel(libraryId, "Read Local Metadata: {0}") : null,
        resourceKey: LibraryKey(libraryId),
        dedupeKey: $"library-local-metadata:{libraryId}",
        rerunIfRunning: true,
        libraryId: libraryId,
        recipe: TaskRecipe.Of(nameof(QueueLocalMetadataSync), new { libraryId, libraryName, since = askedAt }));
    }

    public void QueueRefreshLibraryVideos(Guid libraryId, string? libraryName = null)
    {
        Enqueue($"Fetch Trailers and Extras: {ResolveDisplayName(libraryId, libraryName)}", async (ct, sp) =>
        {
            await sp.GetRequiredService<IMetadataManager>().TriggerLibraryVideosRefreshAsync(libraryId, ct);
        },
        libraryName == null ? LibraryLabel(libraryId, "Fetch Trailers and Extras: {0}") : null,
        resourceKey: LibraryKey(libraryId),
        dedupeKey: $"library-videos:{libraryId}",
        rerunIfRunning: true,
        libraryId: libraryId,
        recipe: TaskRecipe.Of(nameof(QueueRefreshLibraryVideos), new { libraryId, libraryName }));
    }

    private static async Task SyncLocalMetadataAsync(IServiceProvider sp, Guid libraryId, DateTime? since, CancellationToken ct)
    {
        var artworkChanged = await sp.GetRequiredService<IMetadataManager>().TriggerLibraryLocalMetadataSyncAsync(libraryId, since, ct);
        if (artworkChanged.Count == 0) return;

        var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();
        foreach (var mediaItemId in artworkChanged)
        {
            ct.ThrowIfCancellationRequested();
            await overlayManager.GenerateOverlaysForMediaAsync(mediaItemId, ct);
        }
    }

    public void QueueAnalyzeMediaItemContent(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false)
    {
        Enqueue($"Analyze Media Item: {ResolveDisplayName(mediaItemId, mediaItemName)}", async (ct, sp) =>
        {
            var analyzerManager = sp.GetRequiredService<IMediaAnalyzerManager>();
            await analyzerManager.TriggerMediaItemSilenceDetectionAsync(mediaItemId, mediaItemName, forceOverride: forceOverride, cancellationToken: ct);
            var libraryId = await sp.GetRequiredService<IMediaRepository>().GetProjectedAsync(mediaItemId, m => (Guid?)m.LibraryId);
            sp.GetRequiredService<ITaskQueueManager>().QueuePreExtractMediaItemSubtitles(mediaItemId, mediaItemName, libraryId);
        }, mediaItemName == null ? MediaLabel(mediaItemId, "Analyze Media Item: {0}") : null, mediaItemId: mediaItemId, recipe: TaskRecipe.Of(nameof(QueueAnalyzeMediaItemContent), new { mediaItemId, mediaItemName, forceOverride }));
    }

    public void QueueArtworkProviderSwap(Guid libraryId, string libraryName)
    {
        Enqueue($"Provider Swap Artwork Sync: {libraryName}", async (ct, sp) =>
        {
            var artworkRepo = sp.GetRequiredService<IMediaArtworkRepository>();
            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();

            await artworkRepo.ClearArtworkForLibraryAsync(libraryId, ct);
            await metadataManager.TriggerLibraryArtworkRefreshAsync(libraryId, forceOverride: true, cancellationToken: ct);

            await overlayManager.RunLibraryOverlaySyncAsync(libraryId, ct);
        }, libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueArtworkProviderSwap), new { libraryId, libraryName }));
    }

    public void QueueRefreshLibraryRatings(Guid libraryId, bool forceOverride = false, DateTime? since = null)
    {
        var startedAt = since ?? DateTime.UtcNow;
        Enqueue($"Refresh Ratings for Library: {libraryId}", async (ct, sp) =>
        {
            var libraryType = await sp.GetRequiredService<ILibraryRepository>().GetProjectedByIdAsync(libraryId, l => (LibraryType?)l.Type);
            if (libraryType == LibraryType.Music)
            {
                await sp.GetRequiredService<IMusicPopularityRefresher>().RefreshLibraryArtistsAsync(libraryId, startedAt, ct);
                return;
            }

            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();

            await metadataManager.TriggerLibraryRatingsRefreshAsync(libraryId, null, forceOverride, forceOverride ? startedAt : null, ct);

            await overlayManager.RunLibraryOverlaySyncAsync(libraryId, ct);
        }, RatingsLabel(libraryId), resourceKey: LibraryKey(libraryId), libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueRefreshLibraryRatings), new { libraryId, forceOverride, since = startedAt }));
    }

    public void QueueRefreshMediaItemArtwork(Guid mediaItemId, bool forceOverride = false, Guid? libraryId = null)
    {
        Enqueue($"Refresh Artwork for Media Item: {mediaItemId}", async (ct, sp) =>
        {
            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();

            await metadataManager.TriggerMediaItemArtworkRefreshAsync(mediaItemId, forceOverride, ct);

            await overlayManager.GenerateOverlaysForMediaAsync(mediaItemId, ct);
        }, MediaLabel(mediaItemId, "Refresh Artwork for Media Item: {0}"),
        resourceKey: libraryId.HasValue ? LibraryKey(libraryId.Value) : null,
        libraryId: libraryId,
        mediaItemId: mediaItemId, recipe: TaskRecipe.Of(nameof(QueueRefreshMediaItemArtwork), new { mediaItemId, forceOverride, libraryId }));
    }

    public void QueueRefreshArtistArtwork(Guid artistId, string? artistName = null, bool forceOverride = false)
    {
        var label = !string.IsNullOrWhiteSpace(artistName) ? artistName : artistId.ToString();
        Enqueue($"Refresh Artwork for Artist: {label}", async (ct, sp) =>
        {
            var musicManager = sp.GetRequiredService<IMusicManager>();
            await musicManager.RefreshArtistArtworkFromProvidersAsync(artistId, forceOverride, ct);
        }, recipe: TaskRecipe.Of(nameof(QueueRefreshArtistArtwork), new { artistId, artistName, forceOverride }));
    }

    public void QueueRefreshAlbumArtwork(Guid albumId, string? albumName = null, bool forceOverride = false)
    {
        var label = !string.IsNullOrWhiteSpace(albumName) ? albumName : albumId.ToString();
        Enqueue($"Refresh Artwork for Album: {label}", async (ct, sp) =>
        {
            var musicManager = sp.GetRequiredService<IMusicManager>();
            await musicManager.RefreshAlbumArtworkFromProvidersAsync(albumId, forceOverride, ct);
        }, recipe: TaskRecipe.Of(nameof(QueueRefreshAlbumArtwork), new { albumId, albumName, forceOverride }));
    }

    public void QueueRefreshAllActorMetadata()
    {
        Enqueue("Refresh All Actor Metadata", async (ct, sp) =>
        {
            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            await metadataManager.TriggerActorMetadataRefreshAsync(ct);
        }, recipe: TaskRecipe.Of(nameof(QueueRefreshAllActorMetadata)));
    }

    public void QueueResolveTvdbIds()
    {
        Enqueue("Resolve TVDB Ids", async (ct, sp) =>
        {
            var metadataManager = sp.GetRequiredService<IMetadataManager>();
            await metadataManager.TriggerMediaTvdbResolutionAsync(ct);
        }, recipe: TaskRecipe.Of(nameof(QueueResolveTvdbIds)));
    }

    public void QueueMergeDuplicateShows()
    {
        Enqueue("Merge Duplicate TV Shows", async (ct, sp) =>
        {
            var dedupeManager = sp.GetRequiredService<Vora.Application.Media.IMediaDedupeManager>();
            await dedupeManager.MergeDuplicateTvShowsAsync(cancellationToken: ct);
        }, recipe: TaskRecipe.Of(nameof(QueueMergeDuplicateShows)));
    }

    public void QueueRemoveOrphanedMedia(string filePath, Guid? libraryId = null)
    {
        Enqueue($"Auto-Cleanup: {Path.GetFileName(filePath)}", async (ct, sp) =>
        {
            var mediaRepo = sp.GetRequiredService<IMediaRepository>();
            if (await mediaRepo.MarkMediaMissingByFilePathAsync(filePath) is Guid title)
            {
                await sp.GetRequiredService<IClientNotifier>().NotifyMediaItemUpdatedAsync(title);
            }
        }, resourceKey: libraryId is Guid library ? LibraryKey(library) : null, libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueRemoveOrphanedMedia), new { filePath, libraryId }));
    }

    public void QueueRemoveMissingMediaUnder(string folderPath, Guid? libraryId = null)
    {
        Enqueue($"Auto-Cleanup: {Path.GetFileName(folderPath.TrimEnd('/', '\\'))}", async (ct, sp) =>
        {
            var mediaRepo = sp.GetRequiredService<IMediaRepository>();
            var missing = await mediaRepo.MarkMediaMissingUnderPathAsync(folderPath);
            var notifier = sp.GetRequiredService<IClientNotifier>();
            foreach (var title in missing.TitlesWithRemovedExtras)
            {
                await notifier.NotifyMediaItemUpdatedAsync(title);
            }
        }, resourceKey: libraryId is Guid library ? LibraryKey(library) : null, libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueRemoveMissingMediaUnder), new { folderPath, libraryId }));
    }

    public void QueueCollectionChronologySync(Guid collectionId, string title, bool force = false)
    {
        Enqueue($"Chronological Collection Sync: {title}", async (ct, sp) =>
        {
            var orderingService = sp.GetRequiredService<CollectionOrderingService>();
            try
            {
                await orderingService.ApplyChronologicalOrderAsync(collectionId, force, ct);
            }
            catch (Exception ex) when (force && ex is not OperationCanceledException)
            {
                await sp.GetRequiredService<IAdminNotificationManager>().RaiseAsync(AdminNotificationSeverity.Warning,
                    $"'{title}' could not be put in story order",
                    $"The timeline sync failed: {ex.Message}");
                await sp.GetRequiredService<IClientNotifier>().NotifyCollectionUpdatedAsync(collectionId);
                throw;
            }
        }, resourceKey: CollectionKey(collectionId), recipe: TaskRecipe.Of(nameof(QueueCollectionChronologySync), new { collectionId, title, force }));
    }

    public void QueueCollectionContentSync(Guid collectionId, string title)
    {
        Enqueue($"Content Sync: {title}", async (ct, sp) =>
        {
            var syncService = sp.GetRequiredService<CollectionSyncService>();
            await syncService.SyncCollectionContentAsync(collectionId, ct);
        }, resourceKey: CollectionKey(collectionId), recipe: TaskRecipe.Of(nameof(QueueCollectionContentSync), new { collectionId, title }));
    }

    public void QueueGeneratePosterOverlays(Guid mediaItemId)
    {
        Enqueue($"Generate Poster Overlays: {mediaItemId}", async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<IPosterOverlayManager>();
            await manager.GenerateOverlaysForMediaAsync(mediaItemId, ct);
            // A show's seasons may draw its ratings (a new Vora rating, edited details).
            var seasonIds = await manager.GenerateOverlaysForShowSeasonsAsync(mediaItemId, ct);

            var notifier = sp.GetRequiredService<IClientNotifier>();
            await notifier.NotifyMediaItemUpdatedAsync(mediaItemId);
            foreach (var seasonId in seasonIds)
            {
                await notifier.NotifyMediaItemUpdatedAsync(seasonId);
            }
        }, MediaLabel(mediaItemId, "Generate Poster Overlays: {0}"), mediaItemId: mediaItemId, recipe: TaskRecipe.Of(nameof(QueueGeneratePosterOverlays), new { mediaItemId }));
    }

    public void QueueFullCollectionSync(Guid collectionId, string title, bool hasContentSync, bool hasChronologySort)
    {
        Enqueue($"Sync Collection: {title}", async (ct, sp) =>
        {
            if (hasContentSync)
            {
                var syncService = sp.GetRequiredService<CollectionSyncService>();
                await syncService.SyncCollectionContentAsync(collectionId, ct);
            }

            if (hasChronologySort)
            {
                var orderingService = sp.GetRequiredService<CollectionOrderingService>();
                await orderingService.ApplyChronologicalOrderAsync(collectionId, cancellationToken: ct);
            }
        }, resourceKey: CollectionKey(collectionId), recipe: TaskRecipe.Of(nameof(QueueFullCollectionSync), new { collectionId, title, hasContentSync, hasChronologySort }));
    }

    public void QueueReevaluateCollectionOrder(Guid collectionId)
    {
        Enqueue("Reevaluate Collection Order", async (ct, sp) =>
        {
            var orderingService = sp.GetRequiredService<CollectionOrderingService>();
            await orderingService.ReevaluateOrderOnItemAddedAsync(collectionId, ct);
        }, resourceKey: CollectionKey(collectionId), recipe: TaskRecipe.Of(nameof(QueueReevaluateCollectionOrder), new { collectionId }));
    }

    public Guid EnqueueTask(string name, Func<CancellationToken, IServiceProvider, Task> workItem, Func<IServiceProvider, Task<string?>>? nameResolver = null, string? resourceKey = null, string? dedupeKey = null, bool rerunIfRunning = false) =>
        Enqueue(name, workItem, nameResolver, resourceKey, dedupeKey, rerunIfRunning);

    private Guid Enqueue(string name, Func<CancellationToken, IServiceProvider, Task> workItem, Func<IServiceProvider, Task<string?>>? nameResolver = null, string? resourceKey = null, string? dedupeKey = null, bool rerunIfRunning = false, Guid? libraryId = null, Action? onCancelled = null, Guid? mediaItemId = null, TaskRecipe? recipe = null, Func<TaskRecipe, TaskRecipe>? mergeRecipe = null)
    {
        // Don't enqueue a duplicate of an operation that's already queued or
        // running (e.g. the daily thumbnail schedule firing over a manual run).
        // Best-effort: the states dict holds only active tasks, and a schedule vs.
        // manual trigger are far enough apart that a tight race isn't a concern.
        var task = new QueuedTaskDto
        {
            Name = name,
            WorkItem = workItem,
            NameResolver = nameResolver,
            ResourceKey = resourceKey ?? Guid.NewGuid().ToString(),
            DedupeKey = dedupeKey,
            LibraryId = libraryId,
            MediaItemId = mediaItemId,
            OnCancelled = onCancelled,
            Recipe = recipe
        };

        if (dedupeKey != null)
        {
            var existing = _taskStates.Values.FirstOrDefault(t => t.DedupeKey == dedupeKey && t.Status != CancellingStatus);
            if (existing != null)
            {
                if (rerunIfRunning && existing.Status == RunningStatus) existing.FollowUp = task;
                if (mergeRecipe != null && existing.Recipe != null)
                {
                    existing.Recipe = mergeRecipe(existing.Recipe);
                    _journal.Record(existing.Id, existing.Name, existing.Recipe);
                }
                return existing.Id;
            }
        }
        var cts = new CancellationTokenSource();

        _taskTokens.TryAdd(task.Id, cts);
        _taskStates.TryAdd(task.Id, task);
        if (recipe != null) _journal.Record(task.Id, name, recipe);

        _queue.Writer.TryWrite(task);

        _ = Task.Run(() => _notifier.NotifyTasksUpdatedAsync());

        return task.Id;
    }

    public Func<IServiceProvider, Task<string?>>? GetTaskNameResolver(Guid taskId)
    {
        return _taskStates.TryGetValue(taskId, out var task) ? task.NameResolver : null;
    }

    public void UpdateTaskName(Guid taskId, string name)
    {
        if (_taskStates.TryGetValue(taskId, out var state) && state.Name != name)
        {
            state.Name = name;
            _ = Task.Run(() => _notifier.NotifyTasksUpdatedAsync());
        }
    }

    public void UpdateTaskNames(IReadOnlyDictionary<Guid, string> names)
    {
        var changed = false;
        foreach (var (taskId, name) in names)
        {
            if (!_taskStates.TryGetValue(taskId, out var state)) continue;
            state.NameResolver = null;
            if (state.Name == name) continue;
            state.Name = name;
            changed = true;
        }

        if (changed) _ = Task.Run(() => _notifier.NotifyTasksUpdatedAsync());
    }

    private static Func<IServiceProvider, Task<string?>> LibraryLabel(Guid libraryId, string format) =>
        async sp =>
        {
            var repo = sp.GetRequiredService<ILibraryRepository>();
            var name = await repo.GetProjectedByIdAsync(libraryId, l => l.Name);
            return string.IsNullOrWhiteSpace(name) ? null : string.Format(format, name);
        };

    private static Func<IServiceProvider, Task<string?>> RatingsLabel(Guid libraryId) =>
        async sp =>
        {
            var library = await sp.GetRequiredService<ILibraryRepository>().GetProjectedByIdAsync(libraryId, l => new { l.Name, l.Type });
            if (library == null || string.IsNullOrWhiteSpace(library.Name)) return null;
            return library.Type == LibraryType.Music
                ? $"Refresh Popularity for Library: {library.Name}"
                : $"Refresh Ratings for Library: {library.Name}";
        };

    private static Func<IServiceProvider, Task<string?>> MediaLabel(Guid mediaItemId, string format) =>
        async sp =>
        {
            var repo = sp.GetRequiredService<IMediaRepository>();
            var title = MediaTaskTitle.Format(await repo.GetProjectedAsync(mediaItemId, MediaTaskTitle.Projection));
            return string.IsNullOrWhiteSpace(title) ? null : string.Format(format, title);
        };

    public void MarkTaskAsRunning(Guid taskId)
    {
        if (_taskStates.TryGetValue(taskId, out var state))
        {
            state.Status = RunningStatus;
            // Runs on the worker's per-task async flow (right before awaiting the
            // work item), so this pins progress reporting to THIS task for the
            // duration of its work — even while other tasks run concurrently.
            _currentTaskId.Value = taskId;
            _ = Task.Run(() => _notifier.NotifyTasksUpdatedAsync());
        }
    }

    public void ReportProgress(string? detail)
    {
        var taskId = _currentTaskId.Value;
        if (taskId == null || !_taskStates.TryGetValue(taskId.Value, out var state)) return;
        if (state.Progress == detail) return;

        state.Progress = detail;

        var now = DateTime.UtcNow;
        if (detail == null || now - _lastProgressNotifyUtc >= ProgressNotifyInterval)
        {
            _lastProgressNotifyUtc = now;
            _ = Task.Run(() => _notifier.NotifyTasksUpdatedAsync());
        }
    }

    public int CancelTasksForLibrary(Guid libraryId) => CancelLibraryTasks(libraryId, null, except: null);

    private int CancelLibraryTasks(Guid libraryId, IReadOnlyCollection<Guid>? mediaItemIds, Guid? except)
    {
        var ids = _taskStates.Values
            .Where(t => t.Id != except && t.Status != CancellingStatus && BelongsToLibrary(t, libraryId, mediaItemIds))
            .Select(t => t.Id)
            .ToList();

        return ids.Count(CancelTask);
    }

    private static bool BelongsToLibrary(QueuedTaskDto task, Guid libraryId, IReadOnlyCollection<Guid>? mediaItemIds) =>
        task.LibraryId == libraryId
        || task.ResourceKey == LibraryKey(libraryId)
        || (task.MediaItemId is Guid itemId && mediaItemIds != null && mediaItemIds.Contains(itemId));

    public async Task WaitForLibraryTasksToStopAsync(Guid libraryId, IReadOnlyCollection<Guid>? mediaItemIds = null, CancellationToken cancellationToken = default)
    {
        var self = _currentTaskId.Value;
        var started = DateTime.UtcNow;

        while (true)
        {
            CancelLibraryTasks(libraryId, mediaItemIds, self);

            var stillRunning = _taskStates.Values.Any(t => t.Id != self
                && BelongsToLibrary(t, libraryId, mediaItemIds)
                && (t.Status == RunningStatus || t.Status == CancellingStatus));
            if (!stillRunning) return;

            if (DateTime.UtcNow - started > LibraryStopTimeout) return;
            await Task.Delay(LibraryStopPollInterval, cancellationToken);
        }
    }

    public bool CancelTask(Guid taskId)
    {
        if (_taskTokens.TryGetValue(taskId, out var cts))
        {
            // Keep the entry so a still-queued task is observed as cancelled
            // (and skipped) by the worker, and a running task's linked token —
            // built from this same source — fires. RemoveTask disposes it.
            cts.Cancel();
            if (_taskStates.TryGetValue(taskId, out var state))
            {
                state.OnCancelled?.Invoke();
                state.OnCancelled = null;

                // A task that never started running has no in-flight work to wind
                // down, and the worker won't revisit it until its resource key frees
                // — which can be hours behind a long-running same-key task, leaving
                // it stuck "Cancelling". Remove it now; the worker skips it (its
                // token is gone) if it's ever dequeued.
                if (state.Status == PendingStatus)
                {
                    RemoveTask(taskId);
                    return true;
                }
                // A running task keeps a transient "Cancelling" state so the UI
                // shows feedback until the work actually stops (a running FFmpeg
                // pass, say). RemoveTask drops the entry when it stops.
                state.Status = CancellingStatus;
            }
            _ = Task.Run(() => _notifier.NotifyTasksUpdatedAsync());
            return true;
        }
        return false;
    }

    public CancellationToken? GetTaskCancellationToken(Guid taskId)
    {
        return _taskTokens.TryGetValue(taskId, out var cts) ? cts.Token : (CancellationToken?)null;
    }

    public IAsyncEnumerable<QueuedTaskDto> DequeueAsync(CancellationToken cancellationToken)
    {
        return _queue.Reader.ReadAllAsync(cancellationToken);
    }

    public void RemoveTask(Guid taskId, bool interrupted = false) => RemoveTask(taskId, interrupted, notify: true);

    private void RemoveTask(Guid taskId, bool interrupted, bool notify)
    {
        // No _runningTaskId to clear — _currentTaskId is AsyncLocal and lives only
        // on the finished task's own async flow, so it goes away with it.
        var cancelled = false;
        if (_taskTokens.TryRemove(taskId, out var cts))
        {
            cancelled = cts.IsCancellationRequested;
            cts.Dispose();
        }
        if (_taskStates.TryRemove(taskId, out var removed))
        {
            if (interrupted) return;
            if (removed.Recipe != null) _journal.Complete(taskId);
            if (removed.FollowUp is { } followUp && !cancelled && removed.Status != CancellingStatus)
            {
                Enqueue(followUp.NameResolver == null ? followUp.Name : removed.Name, followUp.WorkItem, followUp.NameResolver, followUp.ResourceKey, followUp.DedupeKey, rerunIfRunning: true, followUp.LibraryId, followUp.OnCancelled, followUp.MediaItemId, followUp.Recipe);
            }
            if (notify) _ = Task.Run(() => _notifier.NotifyTasksUpdatedAsync());
        }
    }

    public IEnumerable<QueuedTaskVM> GetAllTasks() => OrderedTasks().ToList();

    // A library scan queues one task per file, so a first scan can leave tens of
    // thousands of them pending. The admin page asks for a window; running tasks
    // sort first, so the work actually in flight is always on the first page.
    public QueuedTaskPageVM GetTaskPage(int skip, int take)
    {
        var pageSize = Math.Clamp(take, 1, MaxTaskPageSize);
        var snapshot = _taskStates.Values.ToList();
        var total = snapshot.Count;
        // Past the end returns nothing. Clamping into range instead would hand
        // back a window the caller did not ask for and hide that it overran.
        var offset = Math.Max(0, skip);

        return new QueuedTaskPageVM
        {
            Items = OrderedTasks(snapshot).Skip(offset).Take(pageSize).ToList(),
            Total = total,
            Running = snapshot.Count(t => t.Status == RunningStatus || t.Status == CancellingStatus),
            Skip = offset,
            Take = pageSize
        };
    }

    private IEnumerable<QueuedTaskVM> OrderedTasks(IEnumerable<QueuedTaskDto>? source = null) =>
        (source ?? _taskStates.Values)
            .OrderByDescending(t => t.Status == RunningStatus || t.Status == CancellingStatus)
            .Select(t => new QueuedTaskVM
            {
                Id = t.Id,
                Name = t.Name,
                Status = t.Status,
                Progress = t.Progress
            });

    public void QueueGenerateAiEmbeddings()
    {
        Enqueue("Generate AI Embeddings", async (ct, sp) =>
        {
            var embeddingService = sp.GetRequiredService<IMediaEmbeddingService>();
            int processed;

            do
            {
                processed = await embeddingService.ProcessMissingEmbeddingsAsync(AiEmbeddingsBatchSize, ct);
            } while (processed == AiEmbeddingsBatchSize && !ct.IsCancellationRequested);
        }, dedupeKey: "ai-embeddings", recipe: TaskRecipe.Of(nameof(QueueGenerateAiEmbeddings)));
    }

    public void QueueGenerateLibraryPosterOverlays(Guid libraryId, string? libraryName = null)
    {
        string label;
        Func<IServiceProvider, Task<string?>>? nameResolver = null;

        if (libraryId == Guid.Empty)
        {
            label = "Generate Poster Overlays: All Libraries";
        }
        else if (!string.IsNullOrWhiteSpace(libraryName))
        {
            label = $"Generate Poster Overlays: {libraryName}";
        }
        else
        {
            label = "Generate Poster Overlays";
            nameResolver = LibraryLabel(libraryId, "Generate Poster Overlays: {0}");
        }

        Enqueue(label, async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<IPosterOverlayManager>();
            await manager.RunLibraryOverlaySyncAsync(libraryId, ct);
        }, nameResolver, resourceKey: OverlaySyncKey, libraryId: libraryId == Guid.Empty ? null : libraryId, recipe: TaskRecipe.Of(nameof(QueueGenerateLibraryPosterOverlays), new { libraryId, libraryName }));
    }

    public void QueueOverlayOrphanSweep()
    {
        Enqueue("Sweep Orphaned Poster Overlays", async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<IPosterOverlayManager>();
            await manager.SweepOrphanedOverlayFilesAsync(ct);
        }, resourceKey: OverlaySyncKey, recipe: TaskRecipe.Of(nameof(QueueOverlayOrphanSweep)));
    }

    public void QueueUnusedFileRemoval()
    {
        Enqueue("Remove Unused Files", async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<IUnusedFileManager>();
            await manager.RemoveAsync(ct);
        }, resourceKey: UnusedFilesKey, recipe: TaskRecipe.Of(nameof(QueueUnusedFileRemoval)));
    }

    public void QueueIptvEpgSync()
    {
        Enqueue("IPTV EPG Sync", async (ct, sp) =>
        {
            var epgService = sp.GetRequiredService<IIptvEpgService>();
            var dvrManager = sp.GetRequiredService<IDvrManager>();

            await epgService.SyncEpgDataAsync(ct);

            await dvrManager.ProcessSchedulesIntoSessionsAsync(ct);
        }, recipe: TaskRecipe.Of(nameof(QueueIptvEpgSync)));
    }

    public void QueueIptvScheduledSync()
    {
        Enqueue("IPTV Channel and EPG Sync", async (ct, sp) =>
        {
            var iptvManager = sp.GetRequiredService<IIptvManager>();
            var epgService = sp.GetRequiredService<IIptvEpgService>();
            var dvrManager = sp.GetRequiredService<IDvrManager>();

            await iptvManager.RefreshActivePlaylistChannelsAsync(ct);
            await epgService.SyncEpgDataAsync(ct);
            await dvrManager.ProcessSchedulesIntoSessionsAsync(ct);
        }, recipe: TaskRecipe.Of(nameof(QueueIptvScheduledSync)));
    }

    public void QueueIptvHealthCheck(Guid playlistId, string? playlistName = null)
    {
        var label = string.IsNullOrWhiteSpace(playlistName)
            ? "Health-check IPTV channels"
            : $"Health-check channels: {playlistName}";

        Enqueue(label, async (ct, sp) =>
        {
            var service = sp.GetRequiredService<Vora.Application.Iptv.IIptvHealthCheckService>();
            await service.CheckPlaylistAsync(playlistId, ct);
        }, resourceKey: $"iptv-health:{playlistId}", recipe: TaskRecipe.Of(nameof(QueueIptvHealthCheck), new { playlistId, playlistName }));
    }

    public void QueueGenerateLibraryVideoThumbnails(Guid libraryId, string? libraryName = null, bool forceOverride = false, bool isScheduleTrigger = false, bool isAdditionTrigger = false) =>
        QueueLibraryThumbnails(libraryId, libraryName,
            forceOverride ? LibraryThumbnailReason.Force
            : isScheduleTrigger ? LibraryThumbnailReason.Schedule
            : isAdditionTrigger ? LibraryThumbnailReason.Addition
            : LibraryThumbnailReason.Manual);

    public void QueueLibraryThumbnails(Guid libraryId, string? libraryName, LibraryThumbnailReason reason, DateTime? since = null)
    {
        _thumbnailReasons.AddOrUpdate(libraryId, reason, (_, existing) => existing | reason);
        var forcedSince = ForcedSince(reason.HasFlag(LibraryThumbnailReason.Force), since);
        if (forcedSince is DateTime forcedAt) _thumbnailSince.AddOrUpdate(libraryId, forcedAt, (_, existing) => Later(existing, forcedAt));
        Enqueue($"Generate Video Thumbnails: {ResolveDisplayName(libraryId, libraryName)}", (ct, sp) =>
            RunLibraryThumbnailsAsync(sp, libraryId, TakeThumbnailReasons(libraryId), TakeSince(_thumbnailSince, libraryId), ct),
            libraryName == null ? LibraryLabel(libraryId, "Generate Video Thumbnails: {0}") : null,
            resourceKey: LibraryMaintenanceKey(libraryId),
            dedupeKey: LibraryThumbnailsKey(libraryId),
            rerunIfRunning: true,
            libraryId: libraryId,
            onCancelled: () =>
            {
                _thumbnailReasons.TryRemove(libraryId, out _);
                _thumbnailSince.TryRemove(libraryId, out _);
            },
            recipe: TaskRecipe.Of(nameof(QueueLibraryThumbnails), new { libraryId, libraryName, reason = (int)reason, since = forcedSince }),
            mergeRecipe: existing => WithLaterSince(existing.WithNumber("reason", existing.Number("reason") | (int)reason), forcedSince));
    }

    internal static async Task RunLibraryThumbnailsAsync(IServiceProvider sp, Guid libraryId, LibraryThumbnailReason reasons, DateTime? since, CancellationToken ct)
    {
        if (reasons == LibraryThumbnailReason.None) return;
        var thumbnails = sp.GetRequiredService<Vora.Application.Thumbnails.IVideoThumbnailManager>();

        if (reasons.HasFlag(LibraryThumbnailReason.Force))
        {
            await thumbnails.TriggerLibraryThumbnailGenerationAsync(libraryId, forceOverride: true, generatedBefore: since, cancellationToken: ct);
        }
        else if (reasons.HasFlag(LibraryThumbnailReason.Manual))
        {
            await thumbnails.TriggerLibraryThumbnailGenerationAsync(libraryId, cancellationToken: ct);
        }
        else
        {
            if (reasons.HasFlag(LibraryThumbnailReason.Addition))
            {
                await thumbnails.TriggerLibraryThumbnailGenerationAsync(libraryId, isAdditionTrigger: true, cancellationToken: ct);
            }
            if (reasons.HasFlag(LibraryThumbnailReason.Schedule))
            {
                await thumbnails.TriggerLibraryThumbnailGenerationAsync(libraryId, isScheduleTrigger: true, cancellationToken: ct);
            }
        }

        sp.GetRequiredService<ITaskProgressReporter>().Report(null);
    }

    internal static async Task QueueAdditionThumbnailsIfWantedAsync(IServiceProvider sp, Guid libraryId, string? libraryName)
    {
        if (!await sp.GetRequiredService<Vora.Application.Thumbnails.IVideoThumbnailManager>().WantsAdditionThumbnailsAsync(libraryId)) return;
        var name = libraryName ?? await sp.GetRequiredService<ILibraryRepository>().GetProjectedByIdAsync(libraryId, l => l.Name);
        sp.GetRequiredService<ITaskQueueManager>().QueueGenerateLibraryVideoThumbnails(libraryId, name, isAdditionTrigger: true);
    }

    public void QueueRemoveLibraryVideoThumbnails(Guid libraryId, string? libraryName = null)
    {
        var generating = _taskStates.Values
            .Where(t => t.DedupeKey == LibraryThumbnailsKey(libraryId) && t.Status != CancellingStatus)
            .Select(t => t.Id)
            .ToList();
        foreach (var id in generating) CancelTask(id);

        Enqueue($"Remove Video Thumbnails: {ResolveDisplayName(libraryId, libraryName)}", async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<Vora.Application.Thumbnails.IVideoThumbnailManager>();
            await manager.PurgeLibraryThumbnailsAsync(libraryId, ct);
            await sp.GetRequiredService<IClientNotifier>().NotifyLibraryUpdatedAsync(libraryId);
        },
        libraryName == null ? LibraryLabel(libraryId, "Remove Video Thumbnails: {0}") : null,
        resourceKey: LibraryMaintenanceKey(libraryId),
        dedupeKey: $"library-thumbnails-remove:{libraryId}",
        libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueRemoveLibraryVideoThumbnails), new { libraryId, libraryName }));
    }

    public void QueueRemoveLibraryMarkers(Guid libraryId, string? libraryName = null)
    {
        var analyzing = _taskStates.Values
            .Where(t => t.DedupeKey == LibraryAnalyzeKey(libraryId) && t.Status != CancellingStatus)
            .Select(t => t.Id)
            .ToList();
        foreach (var id in analyzing) CancelTask(id);

        Enqueue($"Remove Markers: {ResolveDisplayName(libraryId, libraryName)}", async (ct, sp) =>
        {
            var removed = await sp.GetRequiredService<IMediaRepository>().RemoveLibraryMarkersAsync(libraryId, ct);
            sp.GetService<ILogger<TaskQueueManager>>()?.LogInformation("Removed {Count} markers from library {LibraryId}; items with locked markers kept theirs.", removed, libraryId);
            await sp.GetRequiredService<IClientNotifier>().NotifyLibraryUpdatedAsync(libraryId);
        },
        libraryName == null ? LibraryLabel(libraryId, "Remove Markers: {0}") : null,
        resourceKey: LibraryMaintenanceKey(libraryId),
        dedupeKey: $"library-markers-remove:{libraryId}",
        libraryId: libraryId, recipe: TaskRecipe.Of(nameof(QueueRemoveLibraryMarkers), new { libraryId, libraryName }));
    }

    public void QueueGenerateMediaItemVideoThumbnails(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false)
    {
        Enqueue($"Generate Video Thumbnails: {ResolveDisplayName(mediaItemId, mediaItemName)}", async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<Vora.Application.Thumbnails.IVideoThumbnailManager>();
            await manager.TriggerMediaItemThumbnailGenerationAsync(mediaItemId, forceOverride: forceOverride, cancellationToken: ct);
        }, mediaItemId: mediaItemId, recipe: TaskRecipe.Of(nameof(QueueGenerateMediaItemVideoThumbnails), new { mediaItemId, mediaItemName, forceOverride }));
    }

    // Every subtitle job shares one resource key, so the whole feature runs at
    // concurrency 1 no matter how many items or libraries are queued. Each
    // extraction reads a whole container off the media disk; two at once would
    // fight each other and playback.
    private const string SubtitleExtractionKey = "subtitle-pre-extract";
    private const string ItemPreExtractionPrefix = "pre-extract-subs:item:";
    private const string LibraryPreExtractionPrefix = "pre-extract-subs:library:";
    private const string BackfillPreExtractionKey = "pre-extract-subs:backfill";

    public void QueuePreExtractMediaItemSubtitles(Guid mediaItemId, string? mediaItemName = null, Guid? libraryId = null)
    {
        if (libraryId is Guid library && IsLibraryWidePreExtractionActive())
        {
            if (!IsPending(BackfillPreExtractionKey)) QueuePreExtractLibrarySubtitles(library);
            return;
        }

        Enqueue($"Pre-extract Subtitles: {ResolveDisplayName(mediaItemId, mediaItemName)}", async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<Vora.Application.Subtitles.ISubtitlePreExtractionManager>();
            await manager.PreExtractForItemAsync(mediaItemId, ct);
        }, mediaItemName == null ? MediaLabel(mediaItemId, "Pre-extract Subtitles: {0}") : null,
            resourceKey: SubtitleExtractionKey, dedupeKey: ItemPreExtractionPrefix + mediaItemId, libraryId: libraryId, mediaItemId: mediaItemId,
            recipe: TaskRecipe.Of(nameof(QueuePreExtractMediaItemSubtitles), new { mediaItemId, mediaItemName, libraryId }));
    }

    public void QueuePreExtractLibrarySubtitles(Guid libraryId, string? libraryName = null)
    {
        Enqueue($"Pre-extract Subtitles: {ResolveDisplayName(libraryId, libraryName)}", async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<Vora.Application.Subtitles.ISubtitlePreExtractionManager>();
            await manager.PreExtractForLibraryAsync(libraryId, ct);
        }, libraryName == null ? LibraryLabel(libraryId, "Pre-extract Subtitles: {0}") : null,
            resourceKey: SubtitleExtractionKey, dedupeKey: LibraryPreExtractionPrefix + libraryId, rerunIfRunning: true, libraryId: libraryId,
            recipe: TaskRecipe.Of(nameof(QueuePreExtractLibrarySubtitles), new { libraryId, libraryName }));
        DropPendingItemPreExtractions(libraryId);
    }

    private bool IsLibraryWidePreExtractionActive() =>
        _taskStates.Values.Any(t => t.Status != CancellingStatus
            && (t.DedupeKey == BackfillPreExtractionKey || t.DedupeKey?.StartsWith(LibraryPreExtractionPrefix, StringComparison.Ordinal) == true));

    private bool IsPending(string dedupeKey) =>
        _taskStates.Values.Any(t => t.DedupeKey == dedupeKey && t.Status == PendingStatus);

    private void DropPendingItemPreExtractions(Guid? libraryId)
    {
        var covered = _taskStates.Values
            .Where(t => t.Status == PendingStatus
                && t.DedupeKey?.StartsWith(ItemPreExtractionPrefix, StringComparison.Ordinal) == true
                && (libraryId == null || t.LibraryId == libraryId))
            .Select(t => t.Id)
            .ToList();

        foreach (var taskId in covered)
        {
            if (_taskTokens.TryGetValue(taskId, out var cts)) cts.Cancel();
            RemoveTask(taskId, interrupted: false, notify: false);
        }

        if (covered.Count > 0) _ = Task.Run(() => _notifier.NotifyTasksUpdatedAsync());
    }

    public void QueueSyncOnlineMarkers(Guid? libraryId = null, string? libraryName = null)
    {
        var name = libraryId is { } id ? $"Sync Online Markers: {ResolveDisplayName(id, libraryName)}" : "Sync Online Markers";
        Enqueue(name, async (ct, sp) =>
        {
            var onlineMarkers = sp.GetRequiredService<IOnlineMarkerManager>();
            await onlineMarkers.SyncAsync(libraryId, ct);
            await onlineMarkers.ShareAsync(ct);
        },
        libraryId is { } labelled && libraryName == null ? LibraryLabel(labelled, "Sync Online Markers: {0}") : null,
        dedupeKey: $"online-markers-sync:{libraryId?.ToString() ?? "all"}",
        recipe: TaskRecipe.Of(nameof(QueueSyncOnlineMarkers), new { libraryId, libraryName }));
    }

    public void QueueShareMarkers()
    {
        Enqueue("Share Markers", async (ct, sp) =>
            await sp.GetRequiredService<IOnlineMarkerManager>().ShareAsync(ct),
            dedupeKey: "online-markers-share",
            rerunIfRunning: true,
            recipe: TaskRecipe.Of(nameof(QueueShareMarkers)));
    }

    public void QueueFindMarkersOnPlayback(Guid mediaItemId, string? mediaItemName = null)
    {
        Enqueue($"Find Markers: {ResolveDisplayName(mediaItemId, mediaItemName)}", async (ct, sp) =>
            await sp.GetRequiredService<IOnlineMarkerManager>().LookUpAsync(mediaItemId, askedBefore: null, ct),
        mediaItemName == null ? MediaLabel(mediaItemId, "Find Markers: {0}") : null,
        mediaItemId: mediaItemId,
        dedupeKey: $"find-markers:{mediaItemId}",
        recipe: TaskRecipe.Of(nameof(QueueFindMarkersOnPlayback), new { mediaItemId, mediaItemName }));
    }

    // Deduplicated because it is queued by a daily schedule and could otherwise
    // stack behind a slow previous run. Network-bound rather than disk-bound, so
    // it takes no library key and does not wait on a scan.
    public void QueueRefreshMusicPopularity()
    {
        Enqueue("Refresh Music Popularity", async (ct, sp) =>
        {
            var refresher = sp.GetRequiredService<IMusicPopularityRefresher>();
            await refresher.RefreshDueArtistsAsync(ct);
        }, dedupeKey: "music-popularity-refresh", recipe: TaskRecipe.Of(nameof(QueueRefreshMusicPopularity)));
    }

    // Embeds any new songs first, since a playlist can only be made from songs
    // that have vectors, then makes the weekly set for profiles that are due -
    // or for every eligible profile when an admin forces it.
    public void QueueGenerateAiPlaylists(bool force = false)
    {
        Enqueue("Make AI Playlists", async (ct, sp) =>
        {
            try
            {
                await sp.GetRequiredService<Vora.Application.Media.Ai.IMusicEmbeddingService>().PrepareTracksAsync(ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                sp.GetService<ILogger<TaskQueueManager>>()?.LogWarning(ex, "Preparing new songs for AI playlists failed; making this week's playlists from the songs already prepared.");
            }
            await sp.GetRequiredService<Vora.Application.Media.Ai.IAiPlaylistService>().GenerateWeeklyForDueProfilesAsync(force, ct);
        }, resourceKey: MusicAiKey, dedupeKey: "music-ai-playlists", recipe: TaskRecipe.Of(nameof(QueueGenerateAiPlaylists), new { force }));
    }

    public void QueuePrepareMusicForAiPlaylists()
    {
        Enqueue("Prepare Music for AI Playlists", async (ct, sp) =>
            await sp.GetRequiredService<Vora.Application.Media.Ai.IMusicEmbeddingService>().PrepareTracksAsync(ct),
            resourceKey: MusicAiKey,
            dedupeKey: "music-ai-prepare",
            rerunIfRunning: true, recipe: TaskRecipe.Of(nameof(QueuePrepareMusicForAiPlaylists)));
    }

    // Deduplicated for the same reason as the popularity refresh, and likewise
    // network-bound, so it holds no library key.
    public void QueueRateMusicContent()
    {
        Enqueue("Rate Music Clean / Explicit", async (ct, sp) =>
        {
            var refresher = sp.GetRequiredService<IMusicContentRatingRefresher>();
            await refresher.RateDueAlbumsAsync(ct);
        }, dedupeKey: "music-content-rating", recipe: TaskRecipe.Of(nameof(QueueRateMusicContent)));
    }

    public void QueueSubtitleBackfill()
    {
        Enqueue("Pre-extract Subtitles: whole library backfill", async (ct, sp) =>
        {
            var manager = sp.GetRequiredService<Vora.Application.Subtitles.ISubtitlePreExtractionManager>();
            await manager.BackfillAsync(ct);
        }, resourceKey: SubtitleExtractionKey, dedupeKey: BackfillPreExtractionKey, recipe: TaskRecipe.Of(nameof(QueueSubtitleBackfill)));
        if (IsPending(BackfillPreExtractionKey)) DropPendingItemPreExtractions(null);
    }

    public void QueueSplitVideoThumbnailSheets()
    {
        Enqueue("Split Scrub-bar Thumbnails into Sheets", async (ct, sp) =>
        {
            await sp.GetRequiredService<Vora.Application.Thumbnails.IVideoThumbnailManager>().SplitSpritesIntoSheetsAsync(ct);
        }, dedupeKey: "video-thumbnails:split-sheets", recipe: TaskRecipe.Of(nameof(QueueSplitVideoThumbnailSheets)));
    }

    internal static async Task RunFullLibraryWorkflowAsync(IServiceProvider sp, Guid libraryId, string? libraryName, bool forceOverride, DateTime? since, CancellationToken ct = default)
    {
        var metadataManager = sp.GetRequiredService<IMetadataManager>();
        var libraryManager = sp.GetRequiredService<ILibraryManager>();
        var dedupeManager = sp.GetRequiredService<Vora.Application.Media.IMediaDedupeManager>();
        var progress = sp.GetRequiredService<ITaskProgressReporter>();
        var logger = sp.GetService<ILogger<TaskQueueManager>>();

        // No single show/movie may hold the whole library hostage. If a unit's
        // enrich stalls (an unresponsive provider, a title that triggers a slow
        // path), it's abandoned after this budget so the scan finishes and the
        // deferred passes (overlays, analysis) still run. The abandoned task is
        // left to finish in the background; its exceptions are observed/logged.
        var unitTimeout = TimeSpan.FromMinutes(5);

        // The individual trigger methods don't yet take a token, so honour
        // cancellation between the (long) steps — a cancel stops the workflow
        // at the next boundary instead of running to completion.
        // Scan + enrich each show/movie together as an isolated unit, several
        // at a time. Each unit scans and enriches in the SAME DbContext (so the
        // posters land on the rows the scan just created — nothing to clobber),
        // and different units run in parallel for speed. Posters therefore fill
        // in per show/movie as the scan progresses, not after it finishes.
        ct.ThrowIfCancellationRequested();
        progress.Report("Scanning & loading…");
        await libraryManager.ReportUnreachableFoldersAsync(libraryId, ct);
        await sp.GetRequiredService<IDeletedExtrasManager>().RemoveDeletedExtrasAsync(libraryId, cancellationToken: ct);
        await sp.GetRequiredService<IMediaRepository>().RestoreTrashedTitlesWithFilesAsync(libraryId);

        var libraryVm = await libraryManager.GetLibraryByIdAsync(libraryId);
        var libraryType = libraryVm?.Type switch
        {
            "Movie" => (LibraryType?)LibraryType.Movie,
            "TvShow" => LibraryType.TvShow,
            _ => null
        };

        var units = libraryType.HasValue
            ? await libraryManager.DiscoverScanUnitsAsync(libraryId, ct)
            : new List<ScanUnit>();

        var workflowStopwatch = Stopwatch.StartNew();

        if (units.Count > 0 && libraryType.HasValue)
        {
            var total = units.Count;
            var done = 0;
            var parallelism = Math.Clamp(Environment.ProcessorCount, 2, 6);
            var scanStopwatch = Stopwatch.StartNew();
            var unitTimings = new ConcurrentBag<(string Label, double Seconds)>();
            await Parallel.ForEachAsync(
                units,
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct },
                async (unit, unitCt) =>
                {
                    progress.Report($"Scanning & loading {CleanUnitLabel(unit.Label)}…");
                    var unitStopwatch = Stopwatch.StartNew();
                    try
                    {
                        var unitTask = libraryManager.ScanAndEnrichUnitAsync(libraryId, libraryType.Value, unit.FilePaths, forceOverride, since, unitCt);
                        var finished = await Task.WhenAny(unitTask, Task.Delay(unitTimeout, unitCt));
                        if (finished == unitTask)
                        {
                            await unitTask;
                        }
                        else
                        {
                            logger?.LogWarning("Scan unit '{Unit}' exceeded {Timeout} and was abandoned; continuing the library scan.", CleanUnitLabel(unit.Label), unitTimeout);
                            _ = unitTask.ContinueWith(t => logger?.LogError(t.Exception, "Abandoned scan unit '{Unit}' later faulted.", CleanUnitLabel(unit.Label)),
                                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { /* one failing show/movie shouldn't abort the whole library */ }

                    unitStopwatch.Stop();
                    unitTimings.Add((CleanUnitLabel(unit.Label), unitStopwatch.Elapsed.TotalSeconds));

                    var n = Interlocked.Increment(ref done);
                    progress.Report($"Scanning & loading {CleanUnitLabel(unit.Label)}… ({n}/{total})");
                });

            scanStopwatch.Stop();
            var avg = unitTimings.IsEmpty ? 0 : unitTimings.Average(t => t.Seconds);
            var slowest = unitTimings.OrderByDescending(t => t.Seconds).Take(5)
                .Select(t => $"{t.Label} {t.Seconds:n1}s");
            logger?.LogInformation(
                "Scan+enrich for library {LibraryId}: {Units} units in {Wall:n1}s wall ({Parallelism}-way, avg {Avg:n1}s/unit). Slowest: {Slowest}",
                libraryId, total, scanStopwatch.Elapsed.TotalSeconds, parallelism, avg, string.Join(", ", slowest));
        }
        else
        {
            // Music (or nothing discovered): whole-library scan then enrich.
            var musicStopwatch = Stopwatch.StartNew();
            await libraryManager.TriggerLibraryFolderAndFileScanAsync(libraryId, ct);
            await metadataManager.TriggerLibraryEnrichmentAsync(libraryId, forceOverride: false, cancellationToken: ct);
            await sp.GetRequiredService<IMusicManager>().RefreshLibraryArtworkFromProvidersAsync(libraryId, forceOverride, since, ct);
            logger?.LogInformation("Scan+enrich (whole-library) for {LibraryId} took {Wall:n1}s.", libraryId, musicStopwatch.Elapsed.TotalSeconds);
        }

        // The deferred passes are independent: overlays, actor metadata,
        // analysis, and marker detection each stand alone. Run each in its own
        // try/catch so one failing pass can't starve the ones after it — a
        // library must never end up with, say, no analysis just because overlay
        // generation threw. Cancellation still stops the whole workflow.
        Task RunStepAsync(string label, Func<Task> step) => RunWorkflowStepAsync(progress, logger, libraryId, label, step, ct);

        if (libraryType.HasValue)
        {
            await RunStepAsync("Reading local metadata…", () => SyncLocalMetadataAsync(sp, libraryId, null, ct));
        }

        // Safety net for anything the per-unit path missed (never double-fetches
        // an already-enriched item; force stays off here so a force rescan the
        // units already handled isn't re-run).
        await RunStepAsync("Fetching details…", () => metadataManager.TriggerLibraryEnrichmentAsync(libraryId, forceOverride: false, cancellationToken: ct));

        var collectionDescriptions = sp.GetRequiredService<Vora.Application.Collections.ICollectionDescriptionService>();
        if (libraryType == LibraryType.Movie && await collectionDescriptions.HasAwaitingAsync(libraryId))
        {
            await RunStepAsync("Fetching collection descriptions…", () => collectionDescriptions.FillAwaitingAsync(libraryId, ct));
        }

        var titleKeywords = sp.GetRequiredService<Vora.Application.Metadata.ITitleKeywordService>();
        if ((libraryType == LibraryType.Movie || libraryType == LibraryType.TvShow) && await titleKeywords.HasAwaitingAsync(libraryId))
        {
            await RunStepAsync("Fetching keywords…", () => titleKeywords.FillAwaitingAsync(libraryId, ct));
        }

        // Straight after the scan rather than waiting for the night, so a newly
        // added explicit album is labelled before a restricted profile finds it.
        if (libraryVm?.Type == nameof(LibraryType.Music))
        {
            await RunStepAsync("Checking Clean / Explicit…", () => sp.GetRequiredService<IMusicContentRatingRefresher>().RateDueAlbumsAsync(ct));

            // Only artists never fetched or older than a month, so after the
            // first run this is the scan's new artists. Without it, a new artist
            // had no numbers until the next night.
            await RunStepAsync("Fetching popularity…", () => sp.GetRequiredService<IMusicPopularityRefresher>().RefreshDueArtistsAsync(ct));

            if ((await sp.GetRequiredService<Vora.Application.Settings.ISystemSettingsRepository>().GetSettingsAsync()).EnableAiMusicPlaylists)
            {
                sp.GetRequiredService<ITaskQueueManager>().QueuePrepareMusicForAiPlaylists();
            }
        }

        // A show scanned across two resolution folders (e.g. .../TV/1080p/Show
        // and .../TV/4K/Show) lands as two show rows until enrichment stamps the
        // shared external id. Now that ids are set, fold the duplicates together
        // so a 4K episode becomes a second part on its 1080p episode instead of a
        // parallel show — the same multi-version result movies get. No-op when
        // there are no duplicates.
        if (libraryType == LibraryType.TvShow)
        {
            await RunStepAsync("Merging duplicate shows…", () => dedupeManager.MergeDuplicateTvShowsAsync(libraryId, ct));
        }

        await RunStepAsync("Refreshing actor metadata…", () => metadataManager.TriggerActorMetadataRefreshAsync(ct));

        sp.GetRequiredService<ITaskQueueManager>().QueueLibraryPostScan(libraryId, libraryVm?.Name ?? libraryName, forceOverride, since);

        workflowStopwatch.Stop();
        logger?.LogInformation("Full library workflow for {LibraryId} completed in {Wall:n1}s.", libraryId, workflowStopwatch.Elapsed.TotalSeconds);
        progress.Report(null);
    }

    private static async Task RunLibraryAnalysisAsync(IServiceProvider sp, Guid libraryId, string? libraryName, LibraryAnalysisReason reasons, DateTime? since, CancellationToken ct = default)
    {
        if (reasons == LibraryAnalysisReason.None) return;
        var afterScan = reasons.HasFlag(LibraryAnalysisReason.Addition);

        var analyzerManager = sp.GetRequiredService<IMediaAnalyzerManager>();
        var overlayManager = sp.GetRequiredService<IPosterOverlayManager>();
        var progress = sp.GetRequiredService<ITaskProgressReporter>();
        var logger = sp.GetService<ILogger<TaskQueueManager>>();

        Task RunStepAsync(string label, Func<Task> step) => RunWorkflowStepAsync(progress, logger, libraryId, label, step, ct);

        // Analysis populates each part's audio/video tracks (codec, HDR). The
        // overlay badges read that data, so analysis MUST run before overlays —
        // otherwise the audio-codec / HDR badges have nothing to draw and the
        // poster is overlaid with only the scan-time data (resolution). Marker
        // detection runs here too so the stinger badge is available.
        await RunStepAsync("Analyzing media…", () => analyzerManager.TriggerLibraryFileAnalysisAsync(libraryId, libraryName, ct));

        // Scanning a library is an addition event, so marker detection here runs
        // as an addition trigger — it is gated by RunDetections and stays off
        // entirely when detection is set to Never or Schedule-only. Only the
        // explicit Analyze action (forceOverride) detects regardless of setting.
        if (reasons.HasFlag(LibraryAnalysisReason.Force) || reasons.HasFlag(LibraryAnalysisReason.Manual))
        {
            var forced = reasons.HasFlag(LibraryAnalysisReason.Force);
            await RunStepAsync("Detecting intro/credit markers…", () => analyzerManager.TriggerLibrarySilenceDetectionAsync(libraryId, libraryName, forceOverride: forced, analyzedBefore: forced ? since : null, cancellationToken: ct));
        }
        else
        {
            if (afterScan)
            {
                await RunStepAsync("Detecting intro/credit markers…", () => analyzerManager.TriggerLibrarySilenceDetectionAsync(libraryId, libraryName, isAdditionTrigger: true, cancellationToken: ct));
            }
            if (reasons.HasFlag(LibraryAnalysisReason.Schedule))
            {
                await RunStepAsync("Detecting intro/credit markers…", () => analyzerManager.TriggerLibrarySilenceDetectionAsync(libraryId, libraryName, isScheduleTrigger: true, cancellationToken: ct));
            }
        }

        if (!afterScan)
        {
            progress.Report(null);
            return;
        }

        // Overlays LAST: now the posters get every badge — resolution (scan),
        // content rating (enrich), audio/video codec + HDR (analysis), and
        // stinger (markers). Running this before analysis is what left movies
        // with no audio-codec badge. Skipped entirely when no template is
        // configured and nothing was ever overlaid — otherwise the step (and its
        // progress label) would show on every scan even for users who never
        // touched poster overlays. When a template was deleted, previously
        // overlaid items still resolve as pending so their posters revert.
        if (await overlayManager.HasPendingOverlayWorkAsync(libraryId, ct))
        {
            await RunStepAsync("Generating poster overlays…", () => overlayManager.RunLibraryOverlaySyncAsync(libraryId, ct));
        }

        await QueueAdditionThumbnailsIfWantedAsync(sp, libraryId, libraryName);

        // Subtitle pre-extraction has its own switch and its own job — it is not
        // chained to the thumbnail step above, so either can be off with the
        // other on. Queued rather than run inline: the pass parks while anything
        // is transcoding, which must not hold a scan open.
        //
        // Only for libraries that hold video. A music scan used to queue one too:
        // it found nothing, since the target query matches Movie and Episode
        // parts only, but it still showed up in the task list as "Pre-extract
        // Subtitles: Music" and sat Pending behind the real job, because every
        // subtitle task shares one resource key and runs at concurrency 1.
        var subtitleLibraryType = await sp.GetRequiredService<ILibraryRepository>()
            .GetProjectedByIdAsync(libraryId, l => (LibraryType?)l.Type);

        if (subtitleLibraryType.HasValue
            && subtitleLibraryType.Value.HasVideoContent()
            && (await sp.GetRequiredService<Vora.Application.Settings.ISystemSettingsRepository>().GetSettingsAsync()).PreExtractSubtitlesOnScan)
        {
            sp.GetRequiredService<ITaskQueueManager>().QueuePreExtractLibrarySubtitles(libraryId, libraryName);
        }

        progress.Report(null);
    }

    private static async Task RunWorkflowStepAsync(ITaskProgressReporter progress, ILogger<TaskQueueManager>? logger, Guid libraryId, string label, Func<Task> step, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        progress.Report(label);
        var stepStopwatch = Stopwatch.StartNew();
        try
        {
            await step();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Library workflow step '{Step}' failed for {LibraryId}; continuing with the remaining steps.", label, libraryId);
        }
        finally
        {
            stepStopwatch.Stop();
            logger?.LogInformation("Library workflow phase '{Step}' took {Wall:n1}s for {LibraryId}.", label.TrimEnd('…', '.', ' '), stepStopwatch.Elapsed.TotalSeconds, libraryId);
        }
    }

    private static string ResolveDisplayName(Guid id, string? name) =>
        string.IsNullOrEmpty(name) ? id.ToString() : name;

    // All ingest jobs on one library share this key so they serialize (a scan,
    // refresh, or watcher file-ingest of the same library never overlap
    // and race on its rows); different libraries get different keys and can run
    // concurrently up to the global cap.
    private static string LibraryKey(Guid libraryId) => $"library:{libraryId}";

    private static string LibraryScanKey(Guid libraryId) => $"library-scan:{libraryId}";

    // The long maintenance jobs (Analyze, Thumbnails) get a separate key from the
    // LibraryKey ingestion work, so a multi-day analyze no longer blocks new-file
    // scans and metadata refreshes for the same library — they run in another
    // concurrency slot. Analyze and Thumbnails still share THIS key so the two
    // heavy FFmpeg/GPU jobs on one library don't run at once and double the load.
    private static string LibraryMaintenanceKey(Guid libraryId) => $"library-maint:{libraryId}";

    private static string LibraryAnalyzeKey(Guid libraryId) => $"library-analyze:{libraryId}";

    private static string LibraryThumbnailsKey(Guid libraryId) => $"library-thumbnails:{libraryId}";

    private static string LibraryForcedScanKey(Guid libraryId) => $"library-scan-force:{libraryId}";

    // All of a collection's sync/order tasks share one key so they serialize:
    // a content sync (which itself queues a reorder), the chronology sort, and a
    // reevaluate can never run at the same time on one collection and race each
    // other's writes or double-spend the AI. The deferred one runs after and
    // no-ops via the chronology signature. Different collections stay parallel.
    private static string CollectionKey(Guid collectionId) => $"collection:{collectionId}";

    // Every poster-overlay sync and the orphan sweep share ONE key so they
    // serialize server-wide. The frontend "update now" fires a global (all
    // libraries) sync; without this, clicking it repeatedly — or a nightly
    // per-library sync overlapping a global one — runs several syncs at once,
    // and they race writing the same MediaItem rows in parallel DbContexts.
    // The sweep shares the key too so it never deletes a file mid-generation.
    private const string OverlaySyncKey = "poster-overlay-sync";
    private const string UnusedFilesKey = "unused-files";

    private const string MusicAiKey = "music-ai";

    private static string CleanUnitLabel(string label)
    {
        // Strip the trailing external-id tag (e.g. " [imdb-tt0115082]") so the
        // task shows "3rd Rock from the Sun (1996)" instead of the raw folder.
        var idx = label.IndexOf(" [", StringComparison.Ordinal);
        return idx > 0 ? label[..idx].Trim() : label.Trim();
    }
}
