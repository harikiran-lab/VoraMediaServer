using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Xunit;

namespace Vora.Infrastructure.Tests;

public sealed class ExtrasWithMissingFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-extras-").FullName;
    private readonly string _folder;
    private readonly VoraDbContext _db = new(new DbContextOptionsBuilder<VoraDbContext>()
        .UseInMemoryDatabase("extras-missing-" + Guid.NewGuid().ToString("N"))
        .Options);
    private readonly Guid _libraryId = Guid.NewGuid();
    private readonly Guid _movieId = Guid.NewGuid();

    public ExtrasWithMissingFilesTests()
    {
        _folder = Directory.CreateDirectory(Path.Combine(_root, "Fargo (2014)")).FullName;
        _db.MediaLibraries.Add(new MediaLibrary { Id = _libraryId, Name = "Shows", FolderPaths = [_root] });
        _db.Set<Movie>().Add(new Movie { Id = _movieId, Title = "Fargo", LibraryId = _libraryId });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private MediaRepository Repository() => new(NullLogger<MediaRepository>.Instance, _db);

    private Guid AddExtra(string filePath)
    {
        var extra = new MediaExtra { Id = Guid.NewGuid(), MediaItemId = _movieId, Title = Path.GetFileNameWithoutExtension(filePath), ExtraType = MediaExtraType.Trailer };
        _db.MediaExtras.Add(extra);
        _db.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), MediaExtraId = extra.Id, FilePath = filePath, Container = "mp4" });
        _db.SaveChanges();
        return extra.Id;
    }

    private string ExistingFile(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "video");
        return path;
    }

    [Fact]
    public async Task A_scan_drops_a_trailer_whose_file_was_renamed_and_keeps_the_one_on_disk()
    {
        var renamed = AddExtra(Path.Combine(_folder, "Fargo (2014).mp4"));
        var onDisk = AddExtra(ExistingFile("Fargo (2014)-trailer.mp4"));

        var removed = await Repository().RemoveExtrasWhoseFilesAreGoneAsync(_libraryId);

        Assert.Equal(1, removed);
        Assert.Equal([onDisk], await _db.MediaExtras.Select(e => e.Id).ToListAsync());
        Assert.DoesNotContain(await _db.MediaParts.Select(p => p.MediaExtraId).ToListAsync(), id => id == renamed);
    }

    [Fact]
    public async Task A_trailer_left_in_a_renamed_folder_is_dropped()
    {
        var oldFolder = AddExtra(Path.Combine(_root, "Fargo Season 1 to 5 Mp4 1080p", "Fargo-trailer.mp4"));
        var oldCase = AddExtra(Path.Combine(_root, "fargo (2014)", "Fargo (2014)-trailer.mp4"));
        var onDisk = AddExtra(ExistingFile("Fargo (2014)-trailer.mp4"));

        var removed = await Repository().RemoveExtrasWhoseFilesAreGoneAsync(_libraryId);

        Assert.Equal(2, removed);
        Assert.Equal([onDisk], await _db.MediaExtras.Select(e => e.Id).ToListAsync());
        Assert.DoesNotContain(oldFolder, await _db.MediaExtras.Select(e => e.Id).ToListAsync());
        Assert.DoesNotContain(oldCase, await _db.MediaExtras.Select(e => e.Id).ToListAsync());
    }

    [Fact]
    public async Task Nothing_is_dropped_while_the_library_folder_cannot_be_seen()
    {
        var library = await _db.MediaLibraries.SingleAsync();
        library.FolderPaths = [Path.Combine(_root, "offline-share")];
        await _db.SaveChangesAsync();
        var offline = AddExtra(Path.Combine(_root, "offline-share", "Fargo (2014)", "Fargo (2014)-trailer.mp4"));

        var removed = await Repository().RemoveExtrasWhoseFilesAreGoneAsync(_libraryId);

        Assert.Equal(0, removed);
        Assert.Equal([offline], await _db.MediaExtras.Select(e => e.Id).ToListAsync());
    }

    [Fact]
    public async Task Nothing_is_dropped_while_the_library_folder_is_empty()
    {
        var emptyMount = Directory.CreateDirectory(Path.Combine(_root, "unmounted")).FullName;
        var library = await _db.MediaLibraries.SingleAsync();
        library.FolderPaths = [emptyMount];
        await _db.SaveChangesAsync();
        var extra = AddExtra(Path.Combine(emptyMount, "Fargo (2014)", "Fargo (2014)-trailer.mp4"));

        var removed = await Repository().RemoveExtrasWhoseFilesAreGoneAsync(_libraryId);

        Assert.Equal(0, removed);
        Assert.Equal([extra], await _db.MediaExtras.Select(e => e.Id).ToListAsync());
    }

    [Fact]
    public async Task Another_librarys_trailers_are_not_touched()
    {
        var otherMovie = Guid.NewGuid();
        _db.Set<Movie>().Add(new Movie { Id = otherMovie, Title = "Other", LibraryId = Guid.NewGuid() });
        var extra = new MediaExtra { Id = Guid.NewGuid(), MediaItemId = otherMovie, Title = "Other", ExtraType = MediaExtraType.Trailer };
        _db.MediaExtras.Add(extra);
        _db.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), MediaExtraId = extra.Id, FilePath = Path.Combine(_folder, "gone.mp4"), Container = "mp4" });
        await _db.SaveChangesAsync();

        await Repository().RemoveExtrasWhoseFilesAreGoneAsync(_libraryId);

        Assert.Equal([extra.Id], await _db.MediaExtras.Select(e => e.Id).ToListAsync());
    }

    [Fact]
    public async Task Deleting_a_trailer_file_removes_its_extra()
    {
        var path = ExistingFile("Fargo (2014)-trailer.mp4");
        AddExtra(path);
        File.Delete(path);

        await Repository().MarkMediaMissingByFilePathAsync(path);

        Assert.Empty(await _db.MediaExtras.ToListAsync());
        Assert.Empty(await _db.MediaParts.ToListAsync());
    }
}
