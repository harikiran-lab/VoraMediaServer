using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Libraries;

namespace Vora.Application.Media;

public sealed record LocalExtraFile(Guid PartId, string FilePath);

public sealed record MissingUnderPath(int Missing, IReadOnlyList<Guid> TitlesWithRemovedExtras);

public interface IDeletedExtrasManager
{
    Task<int> RemoveDeletedExtrasAsync(Guid libraryId, Guid? titleId = null, CancellationToken cancellationToken = default);
}

public sealed class DeletedExtrasManager(
    IMediaRepository media,
    ILibraryRepository libraries,
    IClientNotifier notifier,
    ILogger<DeletedExtrasManager> logger) : IDeletedExtrasManager
{
    public Task<int> RemoveDeletedExtrasAsync(Guid libraryId, Guid? titleId = null, CancellationToken cancellationToken = default) =>
        RemoveDeletedExtrasAsync(libraryId, titleId, LibraryFolders.CanOpen, DeletedExtraFiles.ListFolder, DeletedExtraFiles.PathComparer, cancellationToken);

    internal async Task<int> RemoveDeletedExtrasAsync(
        Guid libraryId,
        Guid? titleId,
        Func<string, bool> canOpen,
        Func<string, IReadOnlyCollection<string>?> listFolder,
        StringComparer comparer,
        CancellationToken cancellationToken)
    {
        var folders = await libraries.GetProjectedByIdAsync(libraryId, l => l.FolderPaths);
        if (folders == null || folders.Count == 0) return 0;

        var files = await media.GetLocalExtraFilesAsync(libraryId, titleId);
        if (files.Count == 0) return 0;

        cancellationToken.ThrowIfCancellationRequested();
        var gone = DeletedExtraFiles.Find(files, folders, canOpen, listFolder, comparer);
        if (gone.Count == 0) return 0;

        var titles = await media.RemoveExtraPartsAsync(gone);
        foreach (var title in titles)
        {
            await notifier.NotifyMediaItemUpdatedAsync(title);
        }

        logger.LogInformation("Removed {Count} extra file(s) that are gone from disk, from {Titles} title(s) in library {LibraryId}.", gone.Count, titles.Count, libraryId);
        return gone.Count;
    }
}

public static class DeletedExtraFiles
{
    public static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static IReadOnlyCollection<string>? ListFolder(string folder)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder).Select(entry => Path.GetFileName(entry)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public static List<Guid> Find(
        IEnumerable<LocalExtraFile> files,
        IEnumerable<string> libraryFolders,
        Func<string, bool> canOpen,
        Func<string, IReadOnlyCollection<string>?> listFolder,
        StringComparer comparer)
    {
        var roots = libraryFolders.Where(folder => !string.IsNullOrWhiteSpace(folder)).ToList();
        var openRoots = roots.Where(canOpen).Select(Normalized).ToHashSet(comparer);
        var normalizedRoots = roots.Select(Normalized).ToList();
        var folders = new Dictionary<string, FolderState>(comparer);
        var gone = new List<Guid>();

        foreach (var group in files.GroupBy(file => Normalized(Path.GetDirectoryName(file.FilePath) ?? string.Empty), comparer))
        {
            var root = normalizedRoots
                .Where(candidate => IsUnder(group.Key, candidate, comparer))
                .OrderByDescending(candidate => candidate.Length)
                .FirstOrDefault();
            if (root == null || !openRoots.Contains(root)) continue;

            var state = StateOf(group.Key, root, folders, listFolder, comparer);
            if (state.Gone)
            {
                gone.AddRange(group.Select(file => file.PartId));
            }
            else if (state.Names is { } names)
            {
                gone.AddRange(group.Where(file => !names.Contains(Path.GetFileName(file.FilePath))).Select(file => file.PartId));
            }
        }

        return gone;
    }

    private sealed record FolderState(HashSet<string>? Names, bool Gone)
    {
        public static readonly FolderState Unknown = new(null, false);
        public static readonly FolderState Missing = new(null, true);
    }

    private static FolderState StateOf(string folder, string root, Dictionary<string, FolderState> folders, Func<string, IReadOnlyCollection<string>?> listFolder, StringComparer comparer)
    {
        if (folders.TryGetValue(folder, out var known)) return known;

        var state = ReadState(folder, root, folders, listFolder, comparer);
        folders[folder] = state;
        return state;
    }

    private static FolderState ReadState(string folder, string root, Dictionary<string, FolderState> folders, Func<string, IReadOnlyCollection<string>?> listFolder, StringComparer comparer)
    {
        if (listFolder(folder) is { } entries) return new FolderState(entries.ToHashSet(comparer), false);
        if (comparer.Equals(folder, root)) return FolderState.Unknown;

        var parent = Path.GetDirectoryName(folder);
        if (parent == null || !IsUnder(Normalized(parent), root, comparer)) return FolderState.Unknown;

        var above = StateOf(Normalized(parent), root, folders, listFolder, comparer);
        if (above.Gone) return FolderState.Missing;
        return above.Names is { } names && !names.Contains(Path.GetFileName(folder)) ? FolderState.Missing : FolderState.Unknown;
    }

    private static string Normalized(string folder)
    {
        var path = folder.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar);
        return trimmed.Length == 0 || trimmed.EndsWith(':') ? path : trimmed;
    }

    private static bool IsUnder(string folder, string root, StringComparer comparer)
    {
        if (comparer.Equals(folder, root)) return true;
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return folder.Length > prefix.Length && comparer.Equals(folder[..prefix.Length], prefix);
    }
}
