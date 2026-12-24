using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests;

public sealed class TrashedTitlesWithFilesTests : IDisposable
{
    private static readonly DateTime Trashed = new(2026, 12, 23, 7, 49, 45, DateTimeKind.Utc);

    private readonly VoraDbContext _db = new(new DbContextOptionsBuilder<VoraDbContext>()
        .UseInMemoryDatabase("trashed-with-files-" + Guid.NewGuid().ToString("N"))
        .Options);

    private readonly MediaLibrary _movies = new() { Id = Guid.NewGuid(), Name = "Test Movies", Type = LibraryType.Movie, FolderPaths = new List<string> { "/media/movies/Test" } };

    public void Dispose() => _db.Dispose();

    private MediaRepository Repo() => new(NullLogger<MediaRepository>.Instance, _db);

    private Movie Movie(string title, Guid libraryId, DateTime? missingSince, string? file)
    {
        var movie = new Movie { Id = Guid.NewGuid(), Title = title, LibraryId = libraryId, AddedAt = Trashed, MissingSince = missingSince };
        if (file != null) movie.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = file, MediaItemId = movie.Id });
        _db.Add(movie);
        return movie;
    }

    private async Task<DateTime?> MissingSinceAsync(Guid id)
    {
        _db.ChangeTracker.Clear();
        return (await _db.MediaItems.AsNoTracking().SingleAsync(m => m.Id == id, TestContext.Current.CancellationToken)).MissingSince;
    }

    [Fact]
    public async Task A_movie_trashed_while_it_holds_its_renamed_file_comes_back()
    {
        _db.Add(_movies);
        var renamed = Movie("Accepted", _movies.Id, Trashed, "/media/movies/Test/1080p/Accepted (2006)/Accepted (2006) {imdb-tt0384793} [Remux-1080p][EAC3 5.1][VC1].mkv");
        var gone = Movie("Gone", _movies.Id, Trashed, file: null);
        var present = Movie("Present", _movies.Id, missingSince: null, "/media/movies/Test/1080p/Present (2001)/Present.mkv");
        var otherLibrary = Movie("Elsewhere", Guid.NewGuid(), Trashed, "/media/movies/1080p/Elsewhere (2010)/Elsewhere.mkv");
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var restored = await Repo().RestoreTrashedTitlesWithFilesAsync(_movies.Id);

        restored.Should().Be(1);
        (await MissingSinceAsync(renamed.Id)).Should().BeNull();
        (await MissingSinceAsync(gone.Id)).Should().Be(Trashed);
        (await MissingSinceAsync(present.Id)).Should().BeNull();
        (await MissingSinceAsync(otherLibrary.Id)).Should().Be(Trashed);
    }

    [Fact]
    public async Task An_episode_that_comes_back_brings_its_season_and_show_back()
    {
        var library = new MediaLibrary { Id = Guid.NewGuid(), Name = "Test Shows", Type = LibraryType.TvShow, FolderPaths = new List<string> { "/tv/Test" } };
        var show = new TvShow { Id = Guid.NewGuid(), Title = "Seinfeld", LibraryId = library.Id, AddedAt = Trashed, MissingSince = Trashed };
        var season = new Season { Id = Guid.NewGuid(), Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id, AddedAt = Trashed, MissingSince = Trashed };
        var episode = new Episode { Id = Guid.NewGuid(), Title = "The Stake Out", EpisodeNumber = 2, SeasonId = season.Id, LibraryId = library.Id, AddedAt = Trashed, MissingSince = Trashed };
        episode.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = "/tv/Test/Seinfeld/Season 01/S01E02.mkv", MediaItemId = episode.Id });
        _db.AddRange(library, show, season, episode);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var restored = await Repo().RestoreTrashedTitlesWithFilesAsync(library.Id);

        restored.Should().Be(1);
        (await MissingSinceAsync(episode.Id)).Should().BeNull();
        (await MissingSinceAsync(season.Id)).Should().BeNull();
        (await MissingSinceAsync(show.Id)).Should().BeNull();
    }

    [Fact]
    public async Task Cleaning_up_a_renamed_files_old_name_keeps_the_movie_that_holds_the_new_one()
    {
        _db.Add(_movies);
        var movie = Movie("Accepted", _movies.Id, missingSince: null, "/media/movies/Test/1080p/Accepted (2006)/Accepted-GROUP.mkv");
        var newName = Path.Combine(Path.GetTempPath(), "vora-renamed-" + Guid.NewGuid().ToString("N") + ".mkv");
        movie.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = newName, MediaItemId = movie.Id });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await Repo().MarkMediaMissingByFilePathAsync("/media/movies/Test/1080p/Accepted (2006)/Accepted-GROUP.mkv");

        (await MissingSinceAsync(movie.Id)).Should().BeNull();
        _db.MediaParts.AsNoTracking().Where(p => p.MediaItemId == movie.Id).Select(p => p.FilePath).Should().Equal(newName);
    }
}
