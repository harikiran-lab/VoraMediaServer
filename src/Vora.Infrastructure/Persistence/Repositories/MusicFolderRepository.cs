using Microsoft.EntityFrameworkCore;
using Vora.Application.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class MusicFolderRepository(VoraDbContext context) : IMusicFolderRepository
{
    public async Task<List<MusicFolderLibrary>> GetLibrariesAsync(MusicAccessFilter access)
    {
        var query = context.MediaLibraries.AsNoTracking().Where(l => l.Type == LibraryType.Music);
        if (!access.HasAllLibraryAccess)
        {
            var allowed = access.AllowedLibraryIds;
            query = query.Where(l => allowed.Contains(l.Id));
        }

        return await query
            .OrderBy(l => l.Name)
            .ThenBy(l => l.Id)
            .Select(l => new MusicFolderLibrary(l.Id, l.Name, l.FolderPaths))
            .ToListAsync();
    }

    public async Task<List<MusicFolderFile>> GetFilesAsync(Guid libraryId, IReadOnlyCollection<string> pathPrefixes, MusicAccessFilter access)
    {
        var tracks = context.Tracks.AsNoTracking().Where(t => t.LibraryId == libraryId).ApplyMusicAccess(access);
        var files = new Dictionary<(Guid, string), MusicFolderFile>();
        foreach (var prefix in pathPrefixes)
        {
            var found = await tracks
                .SelectMany(t => t.MediaParts.Where(p => p.FilePath.StartsWith(prefix)).Select(p => new MusicFolderFile(t.Id, p.FilePath)))
                .ToListAsync();
            foreach (var file in found) files[(file.TrackId, file.FilePath)] = file;
        }
        return files.Values.ToList();
    }
}
