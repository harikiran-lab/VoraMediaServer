using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.Local;

public class NativeFolderWatcherProvider : IFolderWatcherProvider, IDisposable
{
    public string Id => "native_watcher";
    public string Name => "Native OS Watcher";
    public string Version => "1.0.0";
    public string Description => "Extremely fast, zero-overhead file watcher. Requires local drives (Does NOT work over network shares in Docker).";
    public bool IsSystemPlugin => true;
    public string Type => "FolderWatcher";
    public string DeveloperName => "Andy Xufuris";

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => Enumerable.Empty<PluginSettingDefinitionDto>();

    public const int WindowsBufferSize = 64 * 1024;
    public static readonly TimeSpan CatchUpDelay = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan RewriteQuietPeriod = TimeSpan.FromSeconds(30);

    private readonly ILogger<NativeFolderWatcherProvider> _logger;
    private readonly ConcurrentDictionary<Guid, List<FileSystemWatcher>> _watchers = new();
    private readonly ConcurrentDictionary<Guid, byte> _catchingUp = new();
    private readonly ConcurrentDictionary<Guid, QuietPeriods> _rewrites = new();

    public NativeFolderWatcherProvider(ILogger<NativeFolderWatcherProvider> logger)
    {
        _logger = logger;
    }

    public void StartWatching(Guid libraryId, IEnumerable<string> directories, int pollingInterval, Func<string, Task> onFileAdded, Func<string, Task> onFileDeleted) =>
        StartWatching(libraryId, directories, pollingInterval, onFileAdded, onFileDeleted, () => Task.CompletedTask);

    public void StartWatching(Guid libraryId, IEnumerable<string> directories, int pollingInterval, Func<string, Task> onFileAdded, Func<string, Task> onFileDeleted, Func<Task> onChangesMissed)
    {
        if (_watchers.ContainsKey(libraryId)) return;

        var libraryWatchers = new List<FileSystemWatcher>();
        var rewrites = new QuietPeriods(RewriteQuietPeriod, path => SafeInvokeAsync(onFileAdded, path, "Rewritten"));

        foreach (var dir in directories.Where(Directory.Exists))
        {
            var watcher = new FileSystemWatcher(dir)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size | NotifyFilters.LastWrite,
                Filter = "*.*",
                IncludeSubdirectories = true,
                EnableRaisingEvents = true
            };

            watcher.Created += async (s, e) => await SafeInvokeAsync(onFileAdded, e.FullPath, "Created");
            watcher.Renamed += async (s, e) => await OnRenamedAsync(onFileAdded, onFileDeleted, e.OldFullPath, e.FullPath);
            watcher.Deleted += async (s, e) => await SafeInvokeAsync(onFileDeleted, e.FullPath, "Deleted");
            watcher.Changed += (s, e) =>
            {
                if (MediaFileExtensions.IsMedia(e.FullPath)) rewrites.Touch(e.FullPath);
            };
            if (OperatingSystem.IsWindows())
            {
                watcher.InternalBufferSize = WindowsBufferSize;
                watcher.Error += (s, e) => OnChangesMissed(libraryId, watcher, e.GetException(), onChangesMissed);
            }

            libraryWatchers.Add(watcher);
        }

        if (libraryWatchers.Any() && _watchers.TryAdd(libraryId, libraryWatchers)) _rewrites[libraryId] = rewrites;
        else rewrites.Dispose();
    }

    private void OnChangesMissed(Guid libraryId, FileSystemWatcher watcher, Exception error, Func<Task> onChangesMissed)
    {
        _logger.LogWarning(error, "The folder watcher for {Folder} missed changes; checking the library against its folders.", watcher.Path);
        try
        {
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "The folder watcher for {Folder} could not restart; the next library scan will pick up changes.", watcher.Path);
        }

        if (!_catchingUp.TryAdd(libraryId, 0)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(CatchUpDelay);
                await onChangesMissed();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Checking library {LibraryId} after missed folder changes failed.", libraryId);
            }
            finally
            {
                _catchingUp.TryRemove(libraryId, out _);
            }
        });
    }

    internal async Task OnRenamedAsync(Func<string, Task> onFileAdded, Func<string, Task> onFileDeleted, string oldPath, string newPath)
    {
        await SafeInvokeAsync(onFileAdded, newPath, "Renamed");
        await SafeInvokeAsync(onFileDeleted, oldPath, "Renamed");
    }

    private async Task SafeInvokeAsync(Func<string, Task> handler, string path, string changeType)
    {
        try
        {
            await handler(path);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Folder watcher {ChangeType} handler failed for {Path}", changeType, path);
        }
    }

    public void StopWatching(Guid libraryId)
    {
        if (_rewrites.TryRemove(libraryId, out var rewrites)) rewrites.Dispose();
        if (_watchers.TryRemove(libraryId, out var watcherList))
        {
            foreach (var watcher in watcherList)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
        }
    }

    public bool IsWatching(Guid libraryId) => _watchers.ContainsKey(libraryId);

    public void Dispose()
    {
        foreach (var watcherList in _watchers.Values)
        {
            foreach (var watcher in watcherList) watcher.Dispose();
        }
        _watchers.Clear();
    }
}
