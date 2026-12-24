using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Application.Watchers;
using Vora.Domain.Enums;
using Vora.Plugins;
using Vora.Plugins.Interfaces;

namespace Vora.Infrastructure.FileSystem;

public class FolderWatcherService : IFolderWatcherService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<FolderWatcherService> _logger;
    private readonly IEnumerable<IFolderWatcherProvider> _providers;
    private readonly ConcurrentDictionary<Guid, IFolderWatcherProvider> _activeWatchers = new();
    private readonly ConcurrentDictionary<Guid, byte> _starting = new();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _changeChecks = new();
    private readonly ConcurrentDictionary<string, long> _queuedChanges = new(StringComparer.Ordinal);

    internal static readonly TimeSpan ChangedFileCheckInterval = TimeSpan.FromHours(1);

    public FolderWatcherService(IServiceProvider serviceProvider, ILogger<FolderWatcherService> logger, IEnumerable<IFolderWatcherProvider> providers)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _providers = providers;
    }

    public void StartWatching(Guid libraryId, IEnumerable<string> directoryPaths)
    {
        if (_activeWatchers.ContainsKey(libraryId)) return;

        // Reserve the library synchronously. The provider only lands in
        // _activeWatchers once the body below has read settings and started it, so
        // two callers arriving together both passed the check above, both started a
        // watcher and both reconciled — queueing the work twice.
        if (!_starting.TryAdd(libraryId, 0)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var settingsRepo = scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>();
                var settings = await settingsRepo.GetSettingsAsync();

                var providerId = settings.FolderWatcherProviderId;
                var interval = settings.FolderWatcherPollingInterval;

                var provider = _providers.FirstOrDefault(p => p.Id == providerId) ?? _providers.FirstOrDefault(p => p.Id == "polling_watcher");
                if (provider == null) return;

                var libraryManager = scope.ServiceProvider.GetRequiredService<ILibraryManager>();
                var libraryName = (await libraryManager.GetLibraryByIdAsync(libraryId))?.Name ?? libraryId.ToString();

                _logger.LogInformation("Starting {ProviderName} for library {LibraryName}", provider.Name, libraryName);

                provider.StartWatching(
                    libraryId,
                    directoryPaths,
                    interval,
                    async (filePath) => await ProcessFileAddedAsync(libraryId, filePath),
                    async (filePath) => await ProcessFileDeletedAsync(libraryId, filePath),
                    () => ReconcileLibraryAsync(libraryId, directoryPaths)
                );

                _activeWatchers.TryAdd(libraryId, provider);

                // The provider only reports files that appear AFTER it starts, and
                // it treats everything already on disk as known. So a file that was
                // on disk but never ingested — a scan that arrived between runs, an
                // ingest that failed, or anything present at a restart — would stay
                // invisible forever (there is no nightly scan to catch it). Reconcile
                // against the database now so any un-ingested file gets queued.
                await ReconcileLibraryAsync(libraryId, directoryPaths);
                StartChangedFileChecks(libraryId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to start folder watcher for library {LibraryId}.", libraryId);
            }
            finally
            {
                _starting.TryRemove(libraryId, out _);
            }
        });
    }

    public void StopWatching(Guid libraryId)
    {
        if (_activeWatchers.TryRemove(libraryId, out var provider))
        {
            provider.StopWatching(libraryId);
        }
        if (_changeChecks.TryRemove(libraryId, out var checks))
        {
            checks.Cancel();
            checks.Dispose();
        }
    }

    private void StartChangedFileChecks(Guid libraryId)
    {
        var stop = new CancellationTokenSource();
        if (!_changeChecks.TryAdd(libraryId, stop))
        {
            stop.Dispose();
            return;
        }

        var token = stop.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await CheckChangedFilesAsync(libraryId, token);
                    await Task.Delay(ChangedFileCheckInterval, token);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private async Task CheckChangedFilesAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var target = await GetWatchTargetAsync(scope, libraryId);
            if (target == null) return;

            var found = await scope.ServiceProvider.GetRequiredService<IChangedFileCheck>().FindAsync(libraryId, target.Type, cancellationToken);
            var toQueue = NotYetQueued(found.Where(f => !LibraryFileFilter.IsExcluded(f.FilePath, target.ExcludeFilters)), _queuedChanges);
            if (toQueue.Count == 0) return;

            _logger.LogInformation(
                "{Count} file(s) in library {LibraryName} changed on disk under the same name; re-reading them. First {SampleSize}: {Sample}",
                toQueue.Count, target.Name, Math.Min(toQueue.Count, ReconcileLogSampleSize), string.Join(", ", toQueue.Take(ReconcileLogSampleSize)));
            scope.ServiceProvider.GetRequiredService<ITaskQueueManager>().QueueRereadChangedFiles(libraryId, toQueue);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Checking library {LibraryId} for changed files failed.", libraryId);
        }
    }

    internal static List<string> NotYetQueued(IEnumerable<ChangedFile> found, ConcurrentDictionary<string, long> queued)
    {
        var paths = new List<string>();
        foreach (var file in found)
        {
            if (queued.TryGetValue(file.FilePath, out var size) && size == file.SizeBytes) continue;
            queued[file.FilePath] = file.SizeBytes;
            paths.Add(file.FilePath);
        }
        return paths;
    }

    public bool IsWatching(Guid libraryId) => _activeWatchers.ContainsKey(libraryId);

    public async Task RestartAllWatchersAsync()
    {
        _logger.LogInformation("Restarting all Folder Watchers...");

        foreach (var libraryId in _activeWatchers.Keys.ToList())
        {
            StopWatching(libraryId);
        }

        using var scope = _serviceProvider.CreateScope();
        var libraryRepo = scope.ServiceProvider.GetRequiredService<ILibraryRepository>();

        var activeLibraries = await libraryRepo.GetAllProjectedAsync(l => new { l.Id, l.FolderPaths, l.EnableRealTimeWatching });

        foreach (var lib in activeLibraries.Where(l => l.EnableRealTimeWatching))
        {
            StartWatching(lib.Id, lib.FolderPaths);
        }
    }

    private async Task ProcessFileAddedAsync(Guid libraryId, string filePath)
    {
        // Cheap reject of the non-media noise (.nfo, .srt, artwork) before paying
        // for the settle delay and a DI scope. The library's own type decides which
        // of the two sets actually applies, once it is known.
        if (!MediaFileExtensions.IsMedia(filePath)) return;

        await Task.Delay(5000);

        using var scope = _serviceProvider.CreateScope();

        var library = await GetWatchTargetAsync(scope, libraryId);
        if (library == null) return;

        // A video file dropped into a music library (or the reverse) is not ours to
        // ingest — the single-file scanners are dispatched by library type and would
        // parse it as the wrong kind of media.
        if (!IsSupportedFor(filePath, library.Type)) return;

        // Honor the library's exclude filters here so excluded files (e.g. a
        // *.TDARR copy still transcoding) don't even queue a scan task — the
        // scanner would reject them anyway, but this keeps them off the task list.
        if (LibraryFileFilter.IsExcluded(filePath, library.ExcludeFilters))
        {
            _logger.LogDebug("Skipping excluded file {FilePath}.", filePath);
            return;
        }

        _logger.LogInformation("New media detected: {FilePath}. Triggering single-file ingestion.", filePath);
        var taskQueue = scope.ServiceProvider.GetRequiredService<ITaskQueueManager>();
        QueueSingleFileScan(taskQueue, library.Type, libraryId, filePath);
    }

    private async Task ProcessFileDeletedAsync(Guid libraryId, string filePath)
    {
        if (!MediaFileExtensions.IsMedia(filePath)) return;

        // A rename/move (e.g. an import upgrading a release in place) surfaces as a
        // delete immediately followed by a create. Let it settle and re-check: if
        // the file is back, this was churn, not a real deletion — don't trash it.
        await Task.Delay(5000);
        if (File.Exists(filePath)) return;

        using var scope = _serviceProvider.CreateScope();

        var library = await GetWatchTargetAsync(scope, libraryId);
        if (library == null) return;
        if (!IsSupportedFor(filePath, library.Type)) return;

        // Excluded files (e.g. *.TDARR temp copies) were never ingested, so a
        // deletion must not queue an orphan-cleanup task for them.
        if (LibraryFileFilter.IsExcluded(filePath, library.ExcludeFilters)) return;

        var taskQueue = scope.ServiceProvider.GetRequiredService<ITaskQueueManager>();
        taskQueue.QueueRemoveOrphanedMedia(filePath, libraryId);
    }

    private static void QueueSingleFileScan(ITaskQueueManager taskQueue, LibraryType type, Guid libraryId, string filePath)
    {
        if (type == LibraryType.Music)
            taskQueue.QueueScanNewMusicFile(libraryId, filePath);
        else
            taskQueue.QueueScanNewFile(libraryId, filePath);
    }

    private async Task ReconcileLibraryAsync(Guid libraryId, IEnumerable<string> directoryPaths)
    {
        try
        {
            var paths = directoryPaths.Where(Directory.Exists).ToList();
            if (paths.Count == 0) return;

            using var scope = _serviceProvider.CreateScope();
            var mediaRepo = scope.ServiceProvider.GetRequiredService<IMediaRepository>();
            var taskQueue = scope.ServiceProvider.GetRequiredService<ITaskQueueManager>();

            var target = await GetWatchTargetAsync(scope, libraryId);
            if (target == null) return;

            var ingested = await mediaRepo.GetExistingLibraryPathsAsync(libraryId);

            var filesOnDisk = paths.SelectMany(EnumerateSupportedFiles);
            var uningested = FindUningestedFiles(filesOnDisk, ingested, target.ExcludeFilters, target.Type);
            if (uningested.Count == 0) return;

            // Named, so an admin can see from the log which files keep coming
            // back. A file the scanner can't add - an unreadable tag, a folder
            // only one side ignores - reappears here on every start.
            var sample = string.Join(", ", uningested.Take(ReconcileLogSampleSize));

            if (ShouldQueueFullScan(ingested.Count, uningested.Count))
            {
                _logger.LogInformation(
                    "Watcher reconciliation for library {LibraryName} found {Count} un-ingested file(s); queueing one library scan rather than a task per file. First {SampleSize}: {Sample}",
                    target.Name, uningested.Count, Math.Min(uningested.Count, ReconcileLogSampleSize), sample);

                taskQueue.QueueScanLibrary(libraryId, target.Name);
                return;
            }

            _logger.LogInformation(
                "Watcher reconciliation for library {LibraryName} found {Count} file(s) on disk that were never ingested; queueing them. First {SampleSize}: {Sample}",
                target.Name, uningested.Count, Math.Min(uningested.Count, ReconcileLogSampleSize), sample);

            foreach (var filePath in uningested)
            {
                QueueSingleFileScan(taskQueue, target.Type, libraryId, filePath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Folder watcher reconciliation failed for library {LibraryId}.", libraryId);
        }
    }

    // The catch here used to wrap a LAZY EnumerateFiles, so it caught nothing:
    // the enumeration only runs once the caller iterates, by which point the
    // try/catch is long gone and the exception surfaces in ReconcileLibraryAsync,
    // abandoning the whole sweep. Even caught, AllDirectories would have lost the
    // entire tree over one bad folder.
    internal IEnumerable<string> EnumerateSupportedFiles(string directory) =>
        ResilientDirectory.EnumerateFiles(
            directory,
            (skipped, ex) => _logger.LogWarning(ex, "Could not read {Directory} during watcher reconciliation; skipping it.", skipped));

    // Reconciliation exists to catch the handful of files the watcher missed —
    // it is not a scanner. Fanning out one task per file is right for a few
    // stragglers and wrong for a backlog: a freshly added library has EVERY file
    // un-ingested, so the sweep queued hundreds of per-file tasks that merely
    // duplicated the full scan the add had already queued. Worse, each music
    // task re-reads the library's entire ingested-path set, making the fan-out
    // quadratic, and per-file ingest resolves artist and album artwork from one
    // file instead of best-of-group.
    //
    // A library with nothing ingested is the full scan's job by definition, and
    // so is any backlog past the fan-out limit.
    internal const int ReconcileFanOutLimit = 50;

    private const int ReconcileLogSampleSize = 10;

    internal static bool ShouldQueueFullScan(int ingestedCount, int uningestedCount) =>
        ingestedCount == 0 || uningestedCount > ReconcileFanOutLimit;

    internal static List<string> FindUningestedFiles(IEnumerable<string> filesOnDisk, ISet<string> ingestedPaths, IReadOnlyList<string> excludeFilters, LibraryType libraryType)
    {
        var supported = ExtensionsFor(libraryType);
        var result = new List<string>();
        foreach (var file in filesOnDisk)
        {
            if (!supported.Contains(Path.GetExtension(file).ToLowerInvariant())) continue;
            if (ingestedPaths.Contains(file)) continue;
            if (LibraryFileFilter.IsExcluded(file, excludeFilters)) continue;
            result.Add(file);
        }
        return result;
    }

    // Which of the shared sets applies is the library's type, not the file's:
    // the single-file scanners are dispatched by type, so a stray .mp3 in a movie
    // library would otherwise be handed to the movie parser.
    internal static IReadOnlyList<string> ExtensionsFor(LibraryType libraryType) => LibraryMediaFiles.ExtensionsFor(libraryType);

    private static bool IsSupportedFor(string filePath, LibraryType libraryType) => LibraryMediaFiles.IsSupportedFor(filePath, libraryType);

    private sealed record WatchTarget(string Name, LibraryType Type, List<string> ExcludeFilters);

    // The same filters the scanner applies, server-wide ignored folders
    // included. Leaving those out is what made files in .recycle look new here
    // on every start while the scanner kept skipping them.
    private static async Task<WatchTarget?> GetWatchTargetAsync(IServiceScope scope, Guid libraryId)
    {
        var libraryRepo = scope.ServiceProvider.GetRequiredService<ILibraryRepository>();
        var projected = await libraryRepo.GetProjectedByIdAsync(libraryId, l => new { l.Name, l.Type, l.ExcludeFilters });
        if (projected == null) return null;

        var settings = await scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync();
        return new WatchTarget(projected.Name, projected.Type, LibraryFileFilter.Combine(projected.ExcludeFilters, settings.ScanIgnoredFolders));
    }
}
