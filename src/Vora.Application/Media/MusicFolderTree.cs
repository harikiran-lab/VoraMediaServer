using System.Globalization;

namespace Vora.Application.Media;

public sealed record MusicSubfolder(string Path, string Name, List<Guid> TrackIds);

public sealed record MusicFolderListing(List<MusicSubfolder> Folders, List<Guid> TrackIds, List<Guid> AllTrackIds);

public static class MusicFolderTree
{
    private static readonly StringComparer Names =
        StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    private sealed record PlacedFile(Guid TrackId, string[] Segments);

    public static string NormalizePath(string? path) => (path ?? string.Empty).Trim('/');

    public static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    public static List<string> PathPrefixes(IEnumerable<string> roots, string path) =>
        roots
            .Where(root => !string.IsNullOrWhiteSpace(root))
            .Select(root =>
            {
                var separator = SeparatorOf(root);
                var prefix = root.TrimEnd(separator) + separator;
                return path.Length == 0 ? prefix : prefix + path.Replace('/', separator) + separator;
            })
            .Distinct(StringComparer.Ordinal)
            .ToList();

    public static MusicFolderListing List(IEnumerable<string> roots, string path, IEnumerable<MusicFolderFile> files)
    {
        var prefixes = PathPrefixes(roots, string.Empty).OrderByDescending(p => p.Length).ToList();
        var depth = path.Length == 0 ? 0 : path.Split('/').Length;
        var inside = path.Length == 0 ? string.Empty : path + '/';

        var placed = files
            .Select(file => (file.TrackId, Relative: RelativePath(prefixes, file.FilePath)))
            .Where(file => file.Relative != null && file.Relative.StartsWith(inside, StringComparison.Ordinal))
            .Select(file => new PlacedFile(file.TrackId, (file.Relative ?? string.Empty).Split('/')[depth..]))
            .ToList();
        placed.Sort(CompareFiles);

        var folders = placed
            .Where(file => file.Segments.Length > 1)
            .GroupBy(file => file.Segments[0], StringComparer.Ordinal)
            .Select(group => new MusicSubfolder(inside + group.Key, group.Key, DistinctTracks(group)))
            .ToList();

        return new MusicFolderListing(folders, DistinctTracks(placed.Where(file => file.Segments.Length == 1)), DistinctTracks(placed));
    }

    private static char SeparatorOf(string root) => root.Contains('\\') && !root.StartsWith('/') ? '\\' : '/';

    private static string? RelativePath(List<string> prefixes, string filePath)
    {
        var prefix = prefixes.FirstOrDefault(p => filePath.StartsWith(p, StringComparison.Ordinal));
        if (prefix == null) return null;
        var relative = filePath[prefix.Length..];
        return prefix[^1] == '\\' ? relative.Replace('\\', '/') : relative;
    }

    private static List<Guid> DistinctTracks(IEnumerable<PlacedFile> files) => files.Select(file => file.TrackId).Distinct().ToList();

    private static int CompareFiles(PlacedFile left, PlacedFile right)
    {
        for (var i = 0; ; i++)
        {
            var leftIsFile = i == left.Segments.Length - 1;
            var rightIsFile = i == right.Segments.Length - 1;
            if (leftIsFile != rightIsFile) return leftIsFile ? -1 : 1;

            var byName = Names.Compare(left.Segments[i], right.Segments[i]);
            if (byName == 0) byName = string.CompareOrdinal(left.Segments[i], right.Segments[i]);
            if (byName != 0) return byName;
            if (leftIsFile) return left.TrackId.CompareTo(right.TrackId);
        }
    }
}
