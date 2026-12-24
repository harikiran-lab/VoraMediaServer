using Vora.Application.Media.ViewModels;

namespace Vora.Application.Media;

public interface IMusicFolderManager
{
    Task<MusicFolderVM?> GetFolderAsync(Guid? libraryId, string? path, Guid? profileId, MusicAccessFilter access, int skip, int take);
    Task<List<ArtistTrackVM>?> GetPlayableTracksAsync(Guid libraryId, string? path, bool shuffle, Guid? profileId, MusicAccessFilter access, int count);
}

public class MusicFolderManager(IMusicFolderRepository folders, IMusicRepository music) : IMusicFolderManager
{
    public const int DefaultTracks = 100;
    public const int MaxTracks = 200;
    public const int MaxQueue = MusicResumeLimits.MaxAccepted;

    public async Task<MusicFolderVM?> GetFolderAsync(Guid? libraryId, string? path, Guid? profileId, MusicAccessFilter access, int skip, int take)
    {
        var libraries = await folders.GetLibrariesAsync(access);
        if (libraryId == null && libraries.Count != 1) return await LibrariesAsync(libraries, access);

        var library = libraryId == null ? libraries[0] : libraries.FirstOrDefault(l => l.Id == libraryId);
        if (library == null) return null;

        var folder = MusicFolderTree.NormalizePath(path);
        var listing = await ListAsync(library, folder, access);
        if (folder.Length > 0 && listing.AllTrackIds.Count == 0) return null;

        var page = listing.TrackIds.Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, MaxTracks)).ToList();
        return new MusicFolderVM
        {
            LibraryId = library.Id,
            Path = folder,
            Name = folder.Length == 0 ? library.Name : MusicFolderTree.NameOf(folder),
            TotalTrackCount = listing.AllTrackIds.Count,
            Folders = await EntriesAsync(listing.Folders.Select(f => (library.Id, f.Path, f.Name, f.TrackIds)).ToList(), access),
            TrackCount = listing.TrackIds.Count,
            Tracks = await TracksAsync(page, profileId, access)
        };
    }

    public async Task<List<ArtistTrackVM>?> GetPlayableTracksAsync(Guid libraryId, string? path, bool shuffle, Guid? profileId, MusicAccessFilter access, int count)
    {
        var library = (await folders.GetLibrariesAsync(access)).FirstOrDefault(l => l.Id == libraryId);
        if (library == null) return null;

        var trackIds = (await ListAsync(library, MusicFolderTree.NormalizePath(path), access)).AllTrackIds;
        if (trackIds.Count == 0) return null;

        var limit = Math.Clamp(count, 1, MaxQueue);
        var chosen = shuffle ? trackIds.OrderBy(_ => Random.Shared.Next()).Take(limit) : trackIds.Take(limit);
        return await TracksAsync(chosen.ToList(), profileId, access);
    }

    private async Task<MusicFolderVM> LibrariesAsync(List<MusicFolderLibrary> libraries, MusicAccessFilter access)
    {
        var entries = new List<(Guid, string, string, List<Guid>)>();
        foreach (var library in libraries)
        {
            var listing = await ListAsync(library, string.Empty, access);
            entries.Add((library.Id, string.Empty, library.Name, listing.AllTrackIds));
        }

        return new MusicFolderVM
        {
            TotalTrackCount = entries.Sum(e => e.Item4.Count),
            Folders = await EntriesAsync(entries, access)
        };
    }

    private async Task<MusicFolderListing> ListAsync(MusicFolderLibrary library, string path, MusicAccessFilter access)
    {
        var files = await folders.GetFilesAsync(library.Id, MusicFolderTree.PathPrefixes(library.FolderPaths, path), access);
        return MusicFolderTree.List(library.FolderPaths, path, files);
    }

    private async Task<List<MusicFolderEntryVM>> EntriesAsync(List<(Guid LibraryId, string Path, string Name, List<Guid> TrackIds)> entries, MusicAccessFilter access)
    {
        var firstTracks = entries.Where(e => e.TrackIds.Count > 0).Select(e => e.TrackIds[0]).Distinct().ToList();
        var covers = (await music.GetTracksByIdsAsync(firstTracks, access)).ToDictionary(t => t.Id, t => AlbumCoverArt.For(t.Album));
        return entries
            .Select(e => new MusicFolderEntryVM
            {
                LibraryId = e.LibraryId,
                Path = e.Path,
                Name = e.Name,
                TrackCount = e.TrackIds.Count,
                ArtworkUrl = e.TrackIds.Count > 0 ? covers.GetValueOrDefault(e.TrackIds[0]) : null
            })
            .ToList();
    }

    private async Task<List<ArtistTrackVM>> TracksAsync(List<Guid> trackIds, Guid? profileId, MusicAccessFilter access)
    {
        if (trackIds.Count == 0) return new List<ArtistTrackVM>();
        var tracks = (await music.GetTracksByIdsAsync(trackIds, access)).ToDictionary(t => t.Id);
        var marks = profileId.HasValue
            ? await music.GetTrackMarksAsync(profileId.Value, trackIds)
            : new Dictionary<Guid, TrackMarks>();

        var songs = new List<ArtistTrackVM>();
        foreach (var id in trackIds)
        {
            if (!tracks.TryGetValue(id, out var track)) continue;
            var viewed = marks.TryGetValue(id, out var m) ? new ViewerTrack(track, m.IsLiked, m.MyRating) : new ViewerTrack(track, false, null);
            songs.Add(MusicManager.ArtistTrack(viewed));
        }
        return songs;
    }
}
