using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Application.Media;
using Vora.Application.Playlists.ViewModels;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public class MusicRestrictedAccessEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;

    public MusicRestrictedAccessEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private sealed record Shelf(Guid CleanTrackId, Guid ExplicitTrackId, Guid ExplicitArtistId);

    private async Task<Shelf> SeedMusicAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        var library = new MediaLibrary { Id = Guid.NewGuid(), Name = "Restricted music", Type = LibraryType.Music, FolderPaths = new List<string> { "/music" } };
        var cleanArtist = new Artist { Id = Guid.NewGuid(), Name = "Clean Artist", LibraryId = library.Id };
        var explicitArtist = new Artist { Id = Guid.NewGuid(), Name = "Explicit Artist", LibraryId = library.Id };
        var cleanAlbum = new Album { Id = Guid.NewGuid(), Title = "Clean Album", ArtistId = cleanArtist.Id, LibraryId = library.Id };
        var explicitAlbum = new Album { Id = Guid.NewGuid(), Title = "Explicit Album", ArtistId = explicitArtist.Id, LibraryId = library.Id };
        var clean = new Track { Id = Guid.NewGuid(), Title = "Clean Song", AlbumId = cleanAlbum.Id, LibraryId = library.Id, ContentRating = "Clean" };
        var explicitTrack = new Track { Id = Guid.NewGuid(), Title = "Explicit Song", AlbumId = explicitAlbum.Id, LibraryId = library.Id, ContentRating = "Explicit" };
        db.AddRange(library, cleanArtist, explicitArtist, cleanAlbum, explicitAlbum, clean, explicitTrack);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new Shelf(clean.Id, explicitTrack.Id, explicitArtist.Id);
    }

    private async Task<(Guid AccountId, Guid ProfileId)> SeedProfileAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        var user = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Listener" };
        var profile = new UserProfile { Name = "Listener", UserId = user.Id };
        db.AddRange(user, profile);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (user.Id, profile.Id);
    }

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private HttpClient CleanOnly() => Client(JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), allowedMusicRatings: ["Clean"]));

    private HttpClient Everything() => Client(JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid()));

    private async Task<List<Guid>> PlaylistSongsAsync(Guid playlistId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        return await db.PlaylistItems.AsNoTracking()
            .Where(i => i.PlaylistId == playlistId)
            .OrderBy(i => i.Order)
            .Select(i => i.MediaItemId)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_playlist_keeps_only_the_songs_the_profile_can_play()
    {
        var shelf = await SeedMusicAsync();
        var (accountId, profileId) = await SeedProfileAsync();
        var ct = TestContext.Current.CancellationToken;
        using var client = Client(JwtTestHelpers.IssueProfileToken(accountId, profileId, allowedMusicRatings: ["Clean"]));

        using var created = await client.PostAsJsonAsync("/api/playlists", new
        {
            Name = "Mix",
            MediaType = "Music",
            MediaItemIds = new[] { shelf.CleanTrackId, shelf.ExplicitTrackId }
        }, ct);
        created.StatusCode.Should().Be(HttpStatusCode.OK);
        var playlist = await created.Content.ReadFromJsonAsync<CreatePlaylistResponse>(ct);

        using var added = await client.PostAsync($"/api/playlists/{playlist!.Id}/items/{shelf.ExplicitTrackId}", null, ct);

        added.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await PlaylistSongsAsync(playlist.Id)).Should().Equal(shelf.CleanTrackId);
    }

    [Fact]
    public async Task Liking_a_song_out_of_reach_is_not_found()
    {
        var shelf = await SeedMusicAsync();
        using var client = CleanOnly();
        var ct = TestContext.Current.CancellationToken;

        using var hidden = await client.PostAsync($"/api/music/tracks/{shelf.ExplicitTrackId}/like", null, ct);
        using var unlikeHidden = await client.DeleteAsync($"/api/music/tracks/{shelf.ExplicitTrackId}/like", ct);
        using var open = await client.PostAsync($"/api/music/tracks/{shelf.CleanTrackId}/like", null, ct);

        hidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
        unlikeHidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
        open.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_song_beyond_the_music_ratings_is_not_found_as_a_title()
    {
        var shelf = await SeedMusicAsync();
        var ct = TestContext.Current.CancellationToken;
        using var restricted = CleanOnly();
        using var everything = Everything();

        using var hidden = await restricted.GetAsync($"/api/media/{shelf.ExplicitTrackId}", ct);
        using var open = await restricted.GetAsync($"/api/media/{shelf.CleanTrackId}", ct);
        using var shown = await everything.GetAsync($"/api/media/{shelf.ExplicitTrackId}", ct);

        hidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
        open.StatusCode.Should().Be(shown.StatusCode);
        shown.StatusCode.Should().NotBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_artist_with_nothing_the_profile_can_play_is_not_found()
    {
        var shelf = await SeedMusicAsync();
        var ct = TestContext.Current.CancellationToken;
        using var restricted = CleanOnly();
        using var everything = Everything();

        using var hidden = await restricted.GetAsync($"/api/music/artists/{shelf.ExplicitArtistId}", ct);
        using var shown = await everything.GetAsync($"/api/music/artists/{shelf.ExplicitArtistId}", ct);

        hidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
        shown.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_resume_point_on_a_song_out_of_reach_is_not_found()
    {
        var shelf = await SeedMusicAsync();
        using var client = CleanOnly();

        using var response = await client.PutAsJsonAsync("/api/music/resume", new
        {
            Source = MusicPlaySource.Album,
            SourceId = Guid.NewGuid(),
            SourceName = "Explicit Album",
            TrackIds = new[] { shelf.ExplicitTrackId },
            Index = 0,
            PositionSeconds = 12.0
        }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Listening_now_shows_another_account_only_to_an_admin()
    {
        var shelf = await SeedMusicAsync();
        var (accountId, profileId) = await SeedProfileAsync();
        var ct = TestContext.Current.CancellationToken;
        using var player = Client(JwtTestHelpers.IssueProfileToken(accountId, profileId));
        using var heartbeat = await player.PostAsJsonAsync("/api/music/playback/heartbeat", new
        {
            TrackId = shelf.CleanTrackId,
            TrackTitle = "Clean Song",
            DurationSeconds = 200,
            CurrentTimeSeconds = 10.0
        }, ct);
        heartbeat.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var stranger = Everything();
        using var admin = Client(JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true));
        using var housemate = Client(JwtTestHelpers.IssueProfileToken(accountId, Guid.NewGuid()));

        var seenByStranger = await stranger.GetFromJsonAsync<List<ServerPlaybackSessionVM>>("/api/music/playback/active", ct) ?? [];
        var seenByAdmin = await admin.GetFromJsonAsync<List<ServerPlaybackSessionVM>>("/api/music/playback/active", ct) ?? [];
        var seenByHousemate = await housemate.GetFromJsonAsync<List<ServerPlaybackSessionVM>>("/api/music/playback/active", ct) ?? [];

        seenByStranger.Should().NotContain(s => s.ProfileId == profileId);
        seenByAdmin.Should().Contain(s => s.ProfileId == profileId);
        seenByHousemate.Should().Contain(s => s.ProfileId == profileId);
    }

    [Fact]
    public async Task Listening_now_hides_a_song_the_viewer_cannot_open()
    {
        var shelf = await SeedMusicAsync();
        var (accountId, profileId) = await SeedProfileAsync();
        var ct = TestContext.Current.CancellationToken;
        using var player = Client(JwtTestHelpers.IssueProfileToken(accountId, profileId));
        using var heartbeat = await player.PostAsJsonAsync("/api/music/playback/heartbeat", new
        {
            TrackId = shelf.ExplicitTrackId,
            TrackTitle = "Explicit Song"
        }, ct);
        heartbeat.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var child = Client(JwtTestHelpers.IssueProfileToken(accountId, Guid.NewGuid(), allowedMusicRatings: ["Clean"]));
        using var parent = Client(JwtTestHelpers.IssueProfileToken(accountId, Guid.NewGuid()));

        var seenByChild = await child.GetFromJsonAsync<List<ServerPlaybackSessionVM>>("/api/music/playback/active", ct) ?? [];
        var seenByParent = await parent.GetFromJsonAsync<List<ServerPlaybackSessionVM>>("/api/music/playback/active", ct) ?? [];

        seenByChild.Should().NotContain(s => s.ProfileId == profileId);
        seenByParent.Should().Contain(s => s.ProfileId == profileId);
    }
}
