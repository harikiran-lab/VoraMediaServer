using Vora.Application.Media;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresRowLimitOrderTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private sealed record Shelf(Guid ProfileId, Guid ArtistId, string Genre, Track Unplayed, Track Popular, Track Known, Track Niche);

    private async Task<Shelf> SeedMusicAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = database.NewContext();
        var library = new MediaLibrary { Name = "Music " + tag, Type = LibraryType.Music, FolderPaths = ["/music"] };
        var user = new User { Email = $"{tag}@example.com", DisplayName = tag };
        var profile = new UserProfile { Name = "Listener", UserId = user.Id };
        var artist = new Artist { Name = "Artist " + tag, LibraryId = library.Id };
        var genre = "Rock " + tag;
        var album = new Album { Title = "Album " + tag, ArtistId = artist.Id, LibraryId = library.Id, Genre = genre };
        Track Song(int number, long? globalPlays) => new()
        {
            Title = $"Song {number} {tag}",
            AlbumId = album.Id,
            LibraryId = library.Id,
            DiscNumber = 1,
            TrackNumber = number,
            GlobalPlays = globalPlays
        };
        var unplayed = Song(1, null);
        var popular = Song(2, 5000);
        var known = Song(3, 800);
        var niche = Song(4, 20);
        var now = DateTime.UtcNow;

        db.AddRange(library, user, profile, artist, album, unplayed, popular, known, niche);
        db.AddRange(
            new TrackLike { ProfileId = profile.Id, TrackId = unplayed.Id, LikedAt = now.AddDays(-3) },
            new TrackLike { ProfileId = profile.Id, TrackId = popular.Id, LikedAt = now.AddDays(-2) },
            new TrackLike { ProfileId = profile.Id, TrackId = niche.Id, LikedAt = now.AddDays(-1) });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new Shelf(profile.Id, artist.Id, genre, unplayed, popular, known, niche);
    }

    [Fact]
    public async Task Liked_tracks_by_artist_and_by_genre_come_most_recently_liked_first_with_their_album_and_artist()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shelf = await SeedMusicAsync();
        await using var db = database.NewContext();
        var repository = new MusicRecommendationRepository(db);

        var byArtist = await repository.GetLikedTracksByArtistsAsync(shelf.ProfileId, [shelf.ArtistId], MusicAccessFilter.Unrestricted, 2);
        var byGenre = await repository.GetLikedTracksByGenreAsync(shelf.ProfileId, [shelf.Genre], MusicAccessFilter.Unrestricted, 10);

        byArtist.Select(t => t.Id).Should().Equal(shelf.Niche.Id, shelf.Popular.Id);
        byGenre.Select(t => t.Id).Should().Equal(shelf.Niche.Id, shelf.Popular.Id, shelf.Unplayed.Id);
        byGenre.Should().OnlyContain(t => t.Album != null && t.Album.Artist.Id == shelf.ArtistId);
    }

    [Fact]
    public async Task Top_tracks_by_genre_draw_from_the_most_played()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shelf = await SeedMusicAsync();
        await using var db = database.NewContext();
        var repository = new MusicRecommendationRepository(db);

        for (var draw = 0; draw < 5; draw++)
        {
            var picked = await repository.GetTopTracksByGenresAsync([shelf.Genre], MusicAccessFilter.Unrestricted, null, [], 1);
            new[] { shelf.Popular.Id, shelf.Known.Id, shelf.Niche.Id }.Should().Contain(picked.Should().ContainSingle().Which.Id);
        }
    }

    [Fact]
    public async Task Genre_radio_samples_the_whole_genre()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shelf = await SeedMusicAsync();
        await using var db = database.NewContext();

        var tracks = await new MusicRecommendationRepository(db).GetTracksByGenreAsync(shelf.Genre, MusicAccessFilter.Unrestricted, [shelf.Known.Id], 10);

        tracks.Select(t => t.Id).Should().BeEquivalentTo([shelf.Unplayed.Id, shelf.Popular.Id, shelf.Niche.Id]);
    }

    [Fact]
    public async Task A_genre_page_lists_its_most_played_songs_first()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shelf = await SeedMusicAsync();
        await using var db = database.NewContext();

        var content = await new MusicRepository(db).GetGenreContentAsync(shelf.Genre, MusicAccessFilter.Unrestricted);

        content.Tracks.Select(t => t.Id).Should().Equal(shelf.Popular.Id, shelf.Known.Id, shelf.Niche.Id, shelf.Unplayed.Id);
    }

    [Fact]
    public async Task More_from_this_director_lists_the_newest_films_first()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var tag = Guid.NewGuid().ToString("N")[..8];
        Movie current;
        await using (var seed = database.NewContext())
        {
            var library = new MediaLibrary { Name = "Movies " + tag, Type = LibraryType.Movie, FolderPaths = ["/movies"] };
            current = new Movie { Title = "Current " + tag, LibraryId = library.Id, ReleaseDate = new DateOnly(2016, 5, 1) };
            var older = new Movie { Title = "Older " + tag, LibraryId = library.Id, ReleaseDate = new DateOnly(2009, 3, 1) };
            var newer = new Movie { Title = "Newer " + tag, LibraryId = library.Id, ReleaseDate = new DateOnly(2022, 7, 1) };
            var undated = new Movie { Title = "Undated " + tag, LibraryId = library.Id };
            var director = new Actor { Name = "Director " + tag };
            seed.AddRange(library, current, older, newer, undated, director);
            seed.AddRange(
                new MediaCastMember { ActorId = director.Id, MediaItemId = current.Id, Roles = MediaCastRole.Director, Order = 0 },
                new MediaCastMember { ActorId = director.Id, MediaItemId = older.Id, Roles = MediaCastRole.Director, Order = 0 },
                new MediaCastMember { ActorId = director.Id, MediaItemId = undated.Id, Roles = MediaCastRole.Director, Order = 0 },
                new MediaCastMember { ActorId = director.Id, MediaItemId = newer.Id, Roles = MediaCastRole.Director, Order = 0 });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var db = database.NewContext();
        var result = await new UserMediaStateRepository(db).GetUpNextAsync(current.Id, null, null, null, MediaAccessFilter.Everything);

        result.RelatedLists.Should().ContainSingle(list => list.Title == "More from this Director")
            .Which.Items.Select(item => item.Title).Should().Equal("Newer " + tag, "Older " + tag, "Undated " + tag);
    }
}
