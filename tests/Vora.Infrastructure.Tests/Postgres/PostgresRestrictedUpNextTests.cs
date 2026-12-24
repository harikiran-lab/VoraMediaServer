using Vora.Application.Media;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresRestrictedUpNextTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    private MediaLibrary Library(LibraryType type) =>
        new() { Name = $"{type} {_tag}", Type = type, FolderPaths = new List<string> { $"/{type}/{_tag}" } };

    [Fact]
    public async Task Related_films_leave_out_libraries_and_ratings_the_viewer_cannot_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var family = Library(LibraryType.Movie);
        var grownUp = Library(LibraryType.Movie);
        var genre = new Genre { Id = 900000 + Random.Shared.Next(99999), Name = "Adventure " + _tag };
        var director = new Actor { Name = "Director " + _tag };
        var current = new Movie { Title = "Current " + _tag, LibraryId = family.Id, ContentRating = "PG", Genres = [genre] };
        var allowed = new Movie { Title = "Allowed " + _tag, LibraryId = family.Id, ContentRating = "PG", Genres = [genre] };
        var ratedOut = new Movie { Title = "Rated R " + _tag, LibraryId = family.Id, ContentRating = "R", Genres = [genre] };
        var otherLibrary = new Movie { Title = "Other library " + _tag, LibraryId = grownUp.Id, ContentRating = "PG", Genres = [genre] };
        var trashed = new Movie { Title = "Trashed " + _tag, LibraryId = family.Id, ContentRating = "PG", Genres = [genre], MissingSince = DateTime.UtcNow };
        db.AddRange(family, grownUp, genre, director, current, allowed, ratedOut, otherLibrary, trashed);
        foreach (var film in new[] { current, allowed, ratedOut, otherLibrary, trashed })
            db.Add(new MediaCastMember { ActorId = director.Id, MediaItemId = film.Id, Roles = MediaCastRole.Director });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var child = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [family.Id], AllowedMovieRatings = ["G", "PG"] };

        var forChild = await new UserMediaStateRepository(db).GetUpNextAsync(current.Id, null, null, null, child);
        var forAdult = await new UserMediaStateRepository(db).GetUpNextAsync(current.Id, null, null, null, MediaAccessFilter.Everything);

        forChild.RelatedLists.Should().HaveCount(2).And.OnlyContain(list => list.Items.Select(i => i.Id).SequenceEqual(new[] { allowed.Id }));
        forAdult.RelatedLists.Should().OnlyContain(list => list.Items.Select(i => i.Id).ToHashSet().SetEquals(new[] { allowed.Id, ratedOut.Id, otherLibrary.Id }));
    }

    [Fact]
    public async Task Next_and_previous_episodes_skip_those_the_viewer_cannot_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = Library(LibraryType.TvShow);
        var show = new TvShow { Title = "Show " + _tag, LibraryId = library.Id, ContentRating = "TV-PG" };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id };
        Episode Ep(int n, string? rating = null, DateTime? missing = null) =>
            new() { Title = $"E{n}", EpisodeNumber = n, SeasonId = season.Id, LibraryId = library.Id, ContentRating = rating, MissingSince = missing };
        var e1 = Ep(1);
        var e2 = Ep(2, missing: DateTime.UtcNow);
        var e3 = Ep(3);
        var e4 = Ep(4, "TV-MA");
        var e5 = Ep(5);
        db.AddRange(library, show, season, e1, e2, e3, e4, e5);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var child = new MediaAccessFilter { AllowedTvRatings = ["TV-Y", "TV-PG"] };

        var fromE3 = await new UserMediaStateRepository(db).GetUpNextAsync(e3.Id, null, null, null, child);

        fromE3.PreviousItem!.Id.Should().Be(e1.Id);
        fromE3.NextItem!.Id.Should().Be(e5.Id);
    }

    [Fact]
    public async Task A_playlist_context_needs_a_playlist_the_viewer_owns_or_one_that_is_shared()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = Library(LibraryType.Movie);
        var first = new Movie { Title = "First " + _tag, LibraryId = library.Id, ContentRating = "PG" };
        var ratedOut = new Movie { Title = "Rated R " + _tag, LibraryId = library.Id, ContentRating = "R" };
        var last = new Movie { Title = "Last " + _tag, LibraryId = library.Id, ContentRating = "PG" };
        var owner = Guid.NewGuid();
        var mine = new Playlist { Name = "Mine " + _tag, ProfileId = owner, MediaType = PlaylistMediaType.Movies };
        var shared = new Playlist { Name = "Shared " + _tag, ProfileId = owner, MediaType = PlaylistMediaType.Movies, IsShared = true };
        db.AddRange(library, first, ratedOut, last, mine, shared);
        foreach (var playlist in new[] { mine, shared })
        {
            db.AddRange(
                new PlaylistItem { PlaylistId = playlist.Id, MediaItemId = first.Id, Order = 0 },
                new PlaylistItem { PlaylistId = playlist.Id, MediaItemId = ratedOut.Id, Order = 1 },
                new PlaylistItem { PlaylistId = playlist.Id, MediaItemId = last.Id, Order = 2 });
        }
        var account = new User { Email = $"{_tag}@example.com", DisplayName = "Owner " + _tag };
        db.AddRange(account, new UserProfile { Id = owner, Name = "Owner", UserId = account.Id });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var child = new MediaAccessFilter { AllowedMovieRatings = ["G", "PG"] };
        var repository = new UserMediaStateRepository(db);

        (await repository.GetUpNextAsync(first.Id, "playlist", mine.Id, owner, child)).NextItem!.Id.Should().Be(last.Id);
        (await repository.GetUpNextAsync(first.Id, "playlist", mine.Id, Guid.NewGuid(), child)).NextItem.Should().BeNull();
        (await repository.GetUpNextAsync(first.Id, "playlist", shared.Id, Guid.NewGuid(), child)).NextItem!.Id.Should().Be(last.Id);
    }
}
