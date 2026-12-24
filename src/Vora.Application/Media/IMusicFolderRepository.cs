namespace Vora.Application.Media;

public sealed record MusicFolderLibrary(Guid Id, string Name, List<string> FolderPaths);

public sealed record MusicFolderFile(Guid TrackId, string FilePath);

public interface IMusicFolderRepository
{
    Task<List<MusicFolderLibrary>> GetLibrariesAsync(MusicAccessFilter access);
    Task<List<MusicFolderFile>> GetFilesAsync(Guid libraryId, IReadOnlyCollection<string> pathPrefixes, MusicAccessFilter access);
}
