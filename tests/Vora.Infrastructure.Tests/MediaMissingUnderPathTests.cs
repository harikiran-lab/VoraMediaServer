using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests;

public sealed class MediaMissingUnderPathTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-under-").FullName;
    private readonly VoraDbContext _db = new(new DbContextOptionsBuilder<VoraDbContext>()
        .UseInMemoryDatabase("missing-under-" + Guid.NewGuid().ToString("N"))
        .Options);

    private readonly MediaLibrary _library = new() { Id = Guid.NewGuid(), Name = "Shows", Type = LibraryType.TvShow, FolderPaths = new List<string> { "/tv" } };

    public void Dispose()
    {
        _db.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private MediaRepository Repo() => new(NullLogger<MediaRepository>.Instance, _db);

    private Episode Episode(string folder, string file, bool onDisk, int number)
    {
        var show = new TvShow { Id = Guid.NewGuid(), Title = folder + number, LibraryId = _library.Id, AddedAt = DateTime.UtcNow };
        var season = new Season { Id = Guid.NewGuid(), Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = _library.Id, AddedAt = show.AddedAt };
        var episode = new Episode { Id = Guid.NewGuid(), Title = "Episode " + number, EpisodeNumber = number, SeasonId = season.Id, LibraryId = _library.Id, AddedAt = show.AddedAt };

        var path = Path.Combine(_root, folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (onDisk) File.WriteAllText(path, "x");
        episode.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = path, MediaItemId = episode.Id });

        _db.AddRange(show, season, episode);
        return episode;
    }

    private async Task<DateTime?> MissingSinceAsync(Episode episode)
    {
        _db.ChangeTracker.Clear();
        return (await _db.Set<Episode>().AsNoTracking().SingleAsync(e => e.Id == episode.Id, TestContext.Current.CancellationToken)).MissingSince;
    }

    [Fact]
    public async Task Only_the_files_that_are_really_gone_from_under_the_folder_go_to_the_trash()
    {
        _db.Add(_library);
        var present = Episode("Show", "e1.mkv", onDisk: true, number: 1);
        var goneOne = Episode("Show", "e2.mkv", onDisk: false, number: 2);
        var goneTwo = Episode("Show", Path.Combine("Season 2", "e3.mkv"), onDisk: false, number: 3);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var trashed = await Repo().MarkMediaMissingUnderPathAsync(Path.Combine(_root, "Show"));

        trashed.Missing.Should().Be(2);
        (await MissingSinceAsync(present)).Should().BeNull();
        (await MissingSinceAsync(goneOne)).Should().NotBeNull();
        (await MissingSinceAsync(goneTwo)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_folder_that_only_shares_a_name_prefix_is_left_alone()
    {
        _db.Add(_library);
        var neighbour = Episode("Show Two", "e1.mkv", onDisk: false, number: 1);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var trashed = await Repo().MarkMediaMissingUnderPathAsync(Path.Combine(_root, "Show"));

        trashed.Missing.Should().Be(0);
        (await MissingSinceAsync(neighbour)).Should().BeNull();
    }

    [Fact]
    public async Task A_trailing_separator_on_the_folder_makes_no_difference()
    {
        _db.Add(_library);
        var gone = Episode("Show", "e1.mkv", onDisk: false, number: 1);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var trashed = await Repo().MarkMediaMissingUnderPathAsync(Path.Combine(_root, "Show") + Path.DirectorySeparatorChar);

        trashed.Missing.Should().Be(1);
        (await MissingSinceAsync(gone)).Should().NotBeNull();
    }

    private string MovieFile(string folder, string file, bool onDisk)
    {
        var path = Path.Combine(_root, folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? _root);
        if (onDisk) File.WriteAllText(path, "x");
        return path;
    }

    private Movie MovieWithExtra(string folder, bool trailerOnDisk, out MediaExtra trailer)
    {
        var movie = new Movie { Id = Guid.NewGuid(), Title = folder, LibraryId = _library.Id, AddedAt = DateTime.UtcNow };
        movie.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = MovieFile(folder, folder + ".mkv", onDisk: true), MediaItemId = movie.Id });
        trailer = new MediaExtra { Id = Guid.NewGuid(), Title = "Trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = movie.Id };
        trailer.Parts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = MovieFile(folder, folder + "-trailer.mp4", trailerOnDisk), MediaExtraId = trailer.Id });
        _db.AddRange(movie, trailer);
        return movie;
    }

    [Fact]
    public async Task Deleting_a_trailer_file_removes_the_extra_and_leaves_its_movie_and_the_movies_file()
    {
        _db.Add(_library);
        var movie = MovieWithExtra("Heat (1995)", trailerOnDisk: false, out var trailer);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var trailerPath = trailer.Parts.Single().FilePath;
        _db.ChangeTracker.Clear();

        var changed = await Repo().MarkMediaMissingByFilePathAsync(trailerPath);

        changed.Should().Be(movie.Id);
        _db.ChangeTracker.Clear();
        (await _db.MediaExtras.AnyAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
        (await _db.MediaParts.AnyAsync(p => p.FilePath == trailerPath, TestContext.Current.CancellationToken)).Should().BeFalse();
        var kept = await _db.Set<Movie>().Include(m => m.MediaParts).SingleAsync(TestContext.Current.CancellationToken);
        kept.MissingSince.Should().BeNull();
        kept.MediaParts.Should().ContainSingle();
    }

    [Fact]
    public async Task A_trailer_whose_file_is_still_there_stays()
    {
        _db.Add(_library);
        MovieWithExtra("Heat (1995)", trailerOnDisk: true, out var trailer);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();

        var changed = await Repo().MarkMediaMissingByFilePathAsync(trailer.Parts.Single().FilePath);

        changed.Should().BeNull();
        (await _db.MediaExtras.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task An_extra_keeps_its_other_file_when_one_of_its_files_is_deleted()
    {
        _db.Add(_library);
        var movie = MovieWithExtra("Heat (1995)", trailerOnDisk: false, out var trailer);
        trailer.Parts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = MovieFile("Heat (1995)", "Heat (1995)-trailer-4k.mp4", onDisk: true), MediaExtraId = trailer.Id });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var gonePath = trailer.Parts.First(p => !File.Exists(p.FilePath)).FilePath;
        _db.ChangeTracker.Clear();

        var changed = await Repo().MarkMediaMissingByFilePathAsync(gonePath);

        changed.Should().Be(movie.Id);
        _db.ChangeTracker.Clear();
        var left = await _db.MediaExtras.Include(e => e.Parts).SingleAsync(TestContext.Current.CancellationToken);
        left.Parts.Select(p => p.FilePath).Should().Equal(Path.Combine(_root, "Heat (1995)", "Heat (1995)-trailer-4k.mp4"));
    }

    [Fact]
    public async Task A_folder_removed_under_a_webhook_takes_its_trailers_and_names_their_titles()
    {
        _db.Add(_library);
        var movie = MovieWithExtra("Heat (1995)", trailerOnDisk: false, out _);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();

        var missing = await Repo().MarkMediaMissingUnderPathAsync(Path.Combine(_root, "Heat (1995)"));

        missing.Missing.Should().Be(1);
        missing.TitlesWithRemovedExtras.Should().Equal(movie.Id);
        (await _db.MediaExtras.AnyAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    [Fact]
    public async Task A_titles_local_extras_include_those_of_its_seasons_and_episodes_and_no_other_titles()
    {
        _db.Add(_library);
        var episode = Episode("Show", "e1.mkv", onDisk: true, number: 1);
        var season = _db.Set<Season>().Local.Single(s => s.Id == episode.SeasonId);
        var other = Episode("Other", "e1.mkv", onDisk: true, number: 2);
        MediaExtra ExtraOf(Guid owner, string name)
        {
            var extra = new MediaExtra { Id = Guid.NewGuid(), Title = name, ExtraType = MediaExtraType.Featurette, MediaItemId = owner };
            extra.Parts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = Path.Combine(_root, name + ".mp4"), MediaExtraId = extra.Id });
            _db.Add(extra);
            return extra;
        }
        var showExtra = ExtraOf(season.TvShowId, "show");
        var seasonExtra = ExtraOf(season.Id, "season");
        var episodeExtra = ExtraOf(episode.Id, "episode");
        ExtraOf(other.Id, "other");
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();

        var files = await Repo().GetLocalExtraFilesAsync(_library.Id, season.TvShowId);

        files.Select(f => f.PartId).Should().BeEquivalentTo(new[] { showExtra, seasonExtra, episodeExtra }.Select(e => e.Parts.Single().Id));
        (await Repo().GetLocalExtraFilesAsync(_library.Id)).Should().HaveCount(4);
    }

    [Fact]
    public async Task The_repository_knows_whether_anything_is_kept_under_a_folder()
    {
        _db.Add(_library);
        Episode("Show", "e1.mkv", onDisk: false, number: 1);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await Repo().AnyMediaUnderPathAsync(Path.Combine(_root, "Show"))).Should().BeTrue();
        (await Repo().AnyMediaUnderPathAsync(Path.Combine(_root, "Sho"))).Should().BeFalse();
        (await Repo().AnyMediaUnderPathAsync(Path.Combine(_root, "Other"))).Should().BeFalse();
    }
}
