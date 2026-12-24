using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Extensions;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Plugins.Interfaces;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresRestrictedMusicTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly MusicAccessFilter CleanOnly = new() { AllowedRatings = ["Clean"] };

    private sealed record Shelf(
        string Tag, Guid ProfileId, Artist Open, Artist Closed, Album OpenAlbum, Album ClosedAlbum,
        Track Clean, Track ExplicitOnOpen, Track ExplicitOnClosed, Movie Film);

    private async Task<Shelf> SeedAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = database.NewContext();
        var library = new MediaLibrary { Name = "Music " + tag, Type = LibraryType.Music, FolderPaths = ["/music/" + tag] };
        var films = new MediaLibrary { Name = "Films " + tag, Type = LibraryType.Movie, FolderPaths = ["/films/" + tag] };
        var user = new User { Email = $"{tag}@example.com", DisplayName = tag };
        var listener = new UserProfile { Name = "Listener", UserId = user.Id };
        var other = new UserProfile { Name = "Other", UserId = user.Id };
        var open = new Artist { Name = "Sunny " + tag, LibraryId = library.Id, MusicBrainzId = "mb-open-" + tag };
        var closed = new Artist { Name = "Shouty " + tag, LibraryId = library.Id, MusicBrainzId = "mb-closed-" + tag, ArtworkUrl = "/shouty.jpg" };
        var openAlbum = new Album { Title = "Bright " + tag, ArtistId = open.Id, LibraryId = library.Id, ArtworkUrl = "/bright.jpg" };
        var closedAlbum = new Album { Title = "Loud " + tag, ArtistId = closed.Id, LibraryId = library.Id, ArtworkUrl = "/loud.jpg" };
        var clean = new Track { Title = "Morning " + tag, AlbumId = openAlbum.Id, LibraryId = library.Id, ContentRating = "Clean", TrackNumber = 1, DiscNumber = 1 };
        var explicitOnOpen = new Track { Title = "Night " + tag, AlbumId = openAlbum.Id, LibraryId = library.Id, ContentRating = "Explicit", TrackNumber = 2, DiscNumber = 1 };
        var explicitOnClosed = new Track { Title = "Scream " + tag, AlbumId = closedAlbum.Id, LibraryId = library.Id, ContentRating = "Explicit", TrackNumber = 1, DiscNumber = 1 };
        var film = new Movie { Title = "Heat " + tag, LibraryId = films.Id, ContentRating = "R" };

        db.AddRange(library, films, user, listener, other, open, closed, openAlbum, closedAlbum, clean, explicitOnOpen, explicitOnClosed, film);
        var now = DateTime.UtcNow;
        foreach (var profile in new[] { listener, other })
        {
            db.Add(new TrackPlayHistory { ProfileId = profile.Id, TrackId = clean.Id, PlayedAt = now.AddHours(-1), DurationListenedSeconds = 200, Completed = true });
            db.Add(new TrackPlayHistory { ProfileId = profile.Id, TrackId = explicitOnClosed.Id, PlayedAt = now.AddHours(-2), DurationListenedSeconds = 200, Completed = true });
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new Shelf(tag, listener.Id, open, closed, openAlbum, closedAlbum, clean, explicitOnOpen, explicitOnClosed, film);
    }

    private static MusicManager Manager(VoraDbContext db) => new(
        new MusicRepository(db),
        Substitute.For<IUserRepository>(),
        Array.Empty<IMusicArtworkProvider>(),
        new MusicDataSources(Array.Empty<IListeningDataProvider>(), Array.Empty<IArtistInfoProvider>(), Substitute.For<ISystemSettingsRepository>()),
        Substitute.For<IClientNotifier>(),
        Options.Create(new StoragePathsOptions()),
        new NullTaskProgressReporter(),
        NullLogger<MusicManager>.Instance);

    [Fact]
    public async Task Search_finds_no_artist_or_album_the_viewer_cannot_play()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shelf = await SeedAsync();
        await using var db = database.NewContext();
        var repository = new MusicRepository(db);

        var restricted = await repository.SearchAsync(shelf.Tag, CleanOnly, 20);
        var everything = await repository.SearchAsync(shelf.Tag, MusicAccessFilter.Unrestricted, 20);

        restricted.Select(r => (r.Type, r.Id)).Should().BeEquivalentTo(new[]
        {
            ("Artist", shelf.Open.Id), ("Album", shelf.OpenAlbum.Id), ("Track", shelf.Clean.Id)
        });
        everything.Select(r => r.Id).Should().Contain(new[] { shelf.Closed.Id, shelf.ClosedAlbum.Id, shelf.ExplicitOnClosed.Id });
    }

    [Fact]
    public async Task An_artist_or_album_with_nothing_the_viewer_can_play_is_not_found()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shelf = await SeedAsync();
        await using var db = database.NewContext();
        var manager = Manager(db);
        var repository = new MusicRepository(db);

        (await manager.GetArtistDetailAsync(shelf.Closed.Id, shelf.ProfileId, CleanOnly)).Should().BeNull();
        (await manager.GetAlbumDetailAsync(shelf.ClosedAlbum.Id, shelf.ProfileId, CleanOnly)).Should().BeNull();
        (await repository.GetArtistByIdAsync(shelf.Closed.Id, CleanOnly)).Should().BeNull();
        (await repository.GetAlbumByIdAsync(shelf.ClosedAlbum.Id, CleanOnly)).Should().BeNull();
        (await manager.GetArtistDetailAsync(shelf.Closed.Id, shelf.ProfileId, MusicAccessFilter.Unrestricted)).Should().NotBeNull();
        (await manager.GetAlbumDetailAsync(shelf.ClosedAlbum.Id, shelf.ProfileId, MusicAccessFilter.Unrestricted)).Should().NotBeNull();

        var openAlbum = await manager.GetAlbumDetailAsync(shelf.OpenAlbum.Id, shelf.ProfileId, CleanOnly);
        openAlbum.Should().NotBeNull();
        openAlbum?.Tracks.Select(t => t.Id).Should().Equal(shelf.Clean.Id);
        var openArtist = await manager.GetArtistDetailAsync(shelf.Open.Id, shelf.ProfileId, CleanOnly);
        openArtist?.Albums.Select(a => a.Id).Should().Equal(shelf.OpenAlbum.Id);
        (await manager.GetTracksForArtistAsync(shelf.Open.Id, shelf.ProfileId, CleanOnly)).Select(t => t.Id).Should().Equal(shelf.Clean.Id);
    }

    [Fact]
    public async Task Top_also_played_and_similar_artists_leave_out_one_the_viewer_cannot_play()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shelf = await SeedAsync();
        await using var db = database.NewContext();
        var music = new MusicRepository(db);
        var recommendations = new MusicRecommendationRepository(db);

        (await music.GetTopPlayedArtistsAsync(shelf.ProfileId, CleanOnly, 10)).Select(a => a.Id).Should().Equal(shelf.Open.Id);
        (await music.GetTopPlayedArtistsAsync(shelf.ProfileId, MusicAccessFilter.Unrestricted, 10)).Select(a => a.Id).Should().BeEquivalentTo(new[] { shelf.Open.Id, shelf.Closed.Id });
        (await music.GetCoPlayedArtistsAsync(shelf.Open.Id, CleanOnly, 10)).Should().BeEmpty();
        (await music.GetCoPlayedArtistsAsync(shelf.Open.Id, MusicAccessFilter.Unrestricted, 10)).Select(a => a.Id).Should().Equal(shelf.Closed.Id);

        var byName = await recommendations.GetArtistsByNamesAsync(new[] { shelf.Open.Name, shelf.Closed.Name }, CleanOnly);
        var byMusicBrainzId = await recommendations.GetArtistsByMusicBrainzIdsAsync(new[] { shelf.Open.MusicBrainzId ?? "", shelf.Closed.MusicBrainzId ?? "" }, CleanOnly);
        byName.Values.Select(a => a.Id).Should().Equal(shelf.Open.Id);
        byMusicBrainzId.Values.Select(a => a.Id).Should().Equal(shelf.Open.Id);
        (await recommendations.GetArtistsByNamesAsync(new[] { shelf.Closed.Name }, MusicAccessFilter.Unrestricted)).Should().ContainKey(shelf.Closed.Name);

        (await recommendations.GetTopArtistsForProfileAsync(shelf.ProfileId, CleanOnly, 30, 10)).Select(a => a.ArtistId).Should().Equal(shelf.Open.Id);
    }

    [Fact]
    public async Task Mix_cover_art_and_playlist_adds_follow_the_music_allowlist()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shelf = await SeedAsync();
        await using var db = database.NewContext();
        var clean = new PlaylistAccessFilter { AllowedMusicRatings = ["Clean"] };

        var art = await new AiPlaylistRepository(db).GetTrackArtAsync(new[] { shelf.Clean.Id, shelf.ExplicitOnClosed.Id }, CleanOnly);
        var playlists = new PlaylistRepository(db);

        art.Select(a => (a.TrackId, a.ArtworkUrl)).Should().Equal((shelf.Clean.Id, "/bright.jpg"));
        (await playlists.IsVisibleAsync(shelf.Clean.Id, clean)).Should().BeTrue();
        (await playlists.IsVisibleAsync(shelf.ExplicitOnClosed.Id, clean)).Should().BeFalse();
        (await playlists.IsVisibleAsync(shelf.ExplicitOnClosed.Id, PlaylistAccessFilter.Unrestricted)).Should().BeTrue();
        (await playlists.IsVisibleAsync(Guid.NewGuid(), PlaylistAccessFilter.Unrestricted)).Should().BeFalse();
    }

    [Fact]
    public async Task The_media_rule_holds_songs_to_the_music_allowlist_and_leaves_films_alone()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shelf = await SeedAsync();
        await using var db = database.NewContext();
        var ids = new[] { shelf.Clean.Id, shelf.ExplicitOnOpen.Id, shelf.Film.Id };

        var musicOnly = await db.MediaItems.ApplyAccessFilters(new MediaAccessFilter { AllowedMusicRatings = ["Clean"] })
            .Where(m => ids.Contains(m.Id)).Select(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);
        var everything = await db.MediaItems.ApplyAccessFilters(MediaAccessFilter.Everything)
            .Where(m => ids.Contains(m.Id)).Select(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);

        musicOnly.Should().BeEquivalentTo(new[] { shelf.Clean.Id, shelf.Film.Id });
        everything.Should().BeEquivalentTo(ids);
    }
}
