using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresDeletedExtrasTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly string _root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "vora-deleted-extras-" + Guid.NewGuid().ToString("N")));
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string PathOf(params string[] parts) => Path.Combine(_root, Path.Combine(parts));

    private string Write(params string[] parts)
    {
        var path = PathOf(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? _root);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private static MediaExtra Extra(Guid owner, string filePath)
    {
        var extra = new MediaExtra { Title = Path.GetFileNameWithoutExtension(filePath), ExtraType = MediaExtraType.Trailer, MediaItemId = owner };
        var part = new MediaPart { FilePath = filePath, MediaExtraId = extra.Id };
        part.AudioTracks.Add(new MediaAudioTrack { Codec = "aac", Channels = 2, MediaPartId = part.Id });
        extra.Parts.Add(part);
        return extra;
    }

    private Task<(Guid LibraryId, Movie Movie)> SeedAsync(string folder, params MediaExtra[] extras) =>
        SeedAsync(_root, Write(folder, folder + ".mkv"), extras);

    private async Task<(Guid LibraryId, Movie Movie)> SeedAsync(string libraryFolder, string movieFile, params MediaExtra[] extras)
    {
        var library = new MediaLibrary { Name = "Movies " + Guid.NewGuid().ToString("N")[..8], Type = LibraryType.Movie, FolderPaths = [libraryFolder] };
        var movie = new Movie { Title = Path.GetFileNameWithoutExtension(movieFile), LibraryId = library.Id };
        movie.MediaParts.Add(new MediaPart { FilePath = movieFile, MediaItemId = movie.Id });
        foreach (var extra in extras) extra.MediaItemId = movie.Id;
        await using var db = database.NewContext();
        db.Add(library);
        db.Add(movie);
        db.AddRange(extras);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (library.Id, movie);
    }

    private async Task<int> RemoveAsync(Guid libraryId, Guid? titleId = null)
    {
        await using var db = database.NewContext();
        var manager = new DeletedExtrasManager(
            new MediaRepository(NullLogger<MediaRepository>.Instance, db),
            new LibraryRepository(db, Substitute.For<IOverlaySweepService>()),
            _notifier,
            NullLogger<DeletedExtrasManager>.Instance);
        return await manager.RemoveDeletedExtrasAsync(libraryId, titleId, TestContext.Current.CancellationToken);
    }

    private async Task<List<string>> ExtraFilesOfAsync(Guid movieId)
    {
        await using var db = database.NewContext();
        return await db.MediaParts.AsNoTracking()
            .Where(p => p.MediaExtra != null && p.MediaExtra.MediaItemId == movieId)
            .OrderBy(p => p.FilePath)
            .Select(p => p.FilePath)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_scan_removes_the_trailer_deleted_from_disk_and_keeps_the_movie_and_the_trailer_still_there()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var gone = Extra(Guid.Empty, PathOf("Heat (1995)", "Heat (1995)-trailer.mp4"));
        var kept = Extra(Guid.Empty, Write("Heat (1995)", "Heat (1995)-featurette.mp4"));
        var (libraryId, movie) = await SeedAsync("Heat (1995)", gone, kept);

        var removed = await RemoveAsync(libraryId);

        removed.Should().Be(1);
        (await ExtraFilesOfAsync(movie.Id)).Should().Equal(kept.Parts.Single().FilePath);
        await using var db = database.NewContext();
        (await db.MediaExtras.AnyAsync(e => e.Id == gone.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await db.Set<MediaAudioTrack>().AnyAsync(t => t.MediaPartId == gone.Parts.Single().Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        var film = await db.Set<Movie>().AsNoTracking().Include(m => m.MediaParts).SingleAsync(m => m.Id == movie.Id, TestContext.Current.CancellationToken);
        film.MissingSince.Should().BeNull();
        film.MediaParts.Should().ContainSingle();
        await _notifier.Received(1).NotifyMediaItemUpdatedAsync(movie.Id);
    }

    [Fact]
    public async Task A_deleted_trailers_folder_takes_its_extras_with_it()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var teaser = Extra(Guid.Empty, PathOf("Arrival (2016)", "Trailers", "Teaser.mp4"));
        var trailer = Extra(Guid.Empty, PathOf("Arrival (2016)", "Trailers", "Trailer.mp4"));
        var (libraryId, movie) = await SeedAsync("Arrival (2016)", teaser, trailer);

        var removed = await RemoveAsync(libraryId);

        removed.Should().Be(2);
        (await ExtraFilesOfAsync(movie.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_library_folder_that_cannot_be_opened_loses_no_extras()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var unmounted = _root + "-unmounted";
        var gone = Extra(Guid.Empty, Path.Combine(unmounted, "Ronin (1998)", "Ronin (1998)-trailer.mp4"));
        var (libraryId, movie) = await SeedAsync(unmounted, Path.Combine(unmounted, "Ronin (1998)", "Ronin (1998).mkv"), gone);

        var removed = await RemoveAsync(libraryId);

        removed.Should().Be(0);
        (await ExtraFilesOfAsync(movie.Id)).Should().Equal(gone.Parts.Single().FilePath);
        await _notifier.DidNotReceive().NotifyMediaItemUpdatedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task Scanning_one_title_removes_only_its_own_deleted_extras()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var mine = Extra(Guid.Empty, PathOf("Heat (1995)", "Heat (1995)-trailer.mp4"));
        var (libraryId, heat) = await SeedAsync("Heat (1995)", mine);
        var theirs = Extra(Guid.Empty, PathOf("Collateral (2004)", "Collateral (2004)-trailer.mp4"));
        var collateral = new Movie { Title = "Collateral", LibraryId = libraryId };
        collateral.MediaParts.Add(new MediaPart { FilePath = Write("Collateral (2004)", "Collateral (2004).mkv"), MediaItemId = collateral.Id });
        theirs.MediaItemId = collateral.Id;
        await using (var db = database.NewContext())
        {
            db.Add(collateral);
            db.Add(theirs);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var removed = await RemoveAsync(libraryId, heat.Id);

        removed.Should().Be(1);
        (await ExtraFilesOfAsync(heat.Id)).Should().BeEmpty();
        (await ExtraFilesOfAsync(collateral.Id)).Should().Equal(theirs.Parts.Single().FilePath);
    }

    [Fact]
    public async Task The_watcher_removes_a_deleted_trailer_through_its_file_path()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var gone = Extra(Guid.Empty, PathOf("Thief (1981)", "Thief (1981)-trailer.mp4"));
        var (_, movie) = await SeedAsync("Thief (1981)", gone);

        await using var db = database.NewContext();
        var changed = await new MediaRepository(NullLogger<MediaRepository>.Instance, db).MarkMediaMissingByFilePathAsync(gone.Parts.Single().FilePath);

        changed.Should().Be(movie.Id);
        (await ExtraFilesOfAsync(movie.Id)).Should().BeEmpty();
    }
}
