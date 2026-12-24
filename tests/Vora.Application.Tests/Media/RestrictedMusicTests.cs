using System.Linq.Expressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Ai;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Media.Ai;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Media.ViewModels;
using Vora.Application.Playlists;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media;

public class RestrictedMusicTests
{
    private static readonly MusicAccessFilter CleanOnly = new() { AllowedRatings = new List<string> { "Clean" } };

    private readonly IMusicRepository _music = Substitute.For<IMusicRepository>();
    private readonly IMusicRecommendationRepository _recommendations = Substitute.For<IMusicRecommendationRepository>();
    private readonly IAiPlaylistRepository _ai = Substitute.For<IAiPlaylistRepository>();
    private readonly Guid _profileId = Guid.NewGuid();

    private static Track Song(string title, string? rating, string cover)
    {
        var album = new Album { Id = Guid.NewGuid(), Title = title + " album", ArtworkUrl = cover };
        return new Track { Id = Guid.NewGuid(), Title = title, Artist = title + " artist", ContentRating = rating, AlbumId = album.Id, Album = album, DurationSeconds = 200 };
    }

    private MusicRecommendationManager Recommendations() => new(
        _recommendations,
        _music,
        Substitute.For<IUserRepository>(),
        Substitute.For<ISystemSettingsRepository>(),
        Substitute.For<IClientNotifier>(),
        MusicDataSourcesFixture.None(),
        Substitute.For<IArtistMusicBrainzIds>(),
        Substitute.For<IMusicBrainzIdCache>(),
        NullLogger<MusicRecommendationManager>.Instance);

    private MusicManager Music() => new(
        _music,
        Substitute.For<IUserRepository>(),
        Array.Empty<IMusicArtworkProvider>(),
        MusicDataSourcesFixture.None(),
        Substitute.For<IClientNotifier>(),
        Options.Create(new StoragePathsOptions()),
        new NullTaskProgressReporter(),
        NullLogger<MusicManager>.Instance);

    private void Openable(params Track[] tracks)
    {
        _recommendations.GetTracksByIdsAsync(Arg.Any<IEnumerable<Guid>>(), Arg.Any<MusicAccessFilter>())
            .Returns(call => call.Arg<IEnumerable<Guid>>().Select(id => tracks.FirstOrDefault(t => t.Id == id)).OfType<Track>().ToList());
        _music.GetTracksByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<MusicAccessFilter>())
            .Returns(call => tracks.Where(t => call.Arg<IReadOnlyCollection<Guid>>().Contains(t.Id)).ToList());
        _ai.GetTrackArtAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<MusicAccessFilter>())
            .Returns(call => tracks.Where(t => call.Arg<IReadOnlyCollection<Guid>>().Contains(t.Id))
                .Select(t => new AiTrackCandidate(t.Id, t.Artist ?? string.Empty, t.Album?.ArtworkUrl)).ToList());
    }

    [Fact]
    public void A_restricted_mix_keeps_only_the_songs_the_viewer_can_open()
    {
        var hidden = Song("Hidden", "Explicit", "/hidden.jpg");
        var shown = Song("Shown", "Clean", "/shown.jpg");
        var mix = new GeneratedMix { Name = "Mix", Kind = GeneratedMixKind.Requested, ArtworkUrl = "/hidden.jpg", TrackOrder = new List<Guid> { hidden.Id, shown.Id } };
        var art = MixReach.ArtOf(new[] { shown });

        var reach = MixReach.For(mix, art, CleanOnly);

        reach.Should().NotBeNull();
        reach?.TrackOrder.Should().Equal(shown.Id);
        reach?.ArtworkUrl.Should().Be("/shown.jpg");
        reach?.ArtworkUrls.Should().Equal("/shown.jpg");
        MixReach.For(new GeneratedMix { Name = "Mix", Kind = GeneratedMixKind.DailyMix, TrackOrder = new List<Guid> { hidden.Id } }, art, CleanOnly).Should().BeNull();
    }

    [Fact]
    public void An_unrestricted_mix_is_left_as_it_was_stored()
    {
        var mix = new GeneratedMix { Name = "Mix", Kind = GeneratedMixKind.DailyMix, ArtworkUrl = "/stored.jpg", TrackOrder = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() } };

        var reach = MixReach.For(mix, new Dictionary<Guid, AiTrackCandidate>(), MusicAccessFilter.Unrestricted);

        reach.Should().BeEquivalentTo(new MixInReach(mix.TrackOrder, "/stored.jpg", new List<string>()));
        MixReach.TracksToLookUp(new[] { mix }, MusicAccessFilter.Unrestricted).Should().BeEmpty();
        MixReach.TracksToLookUp(new[] { mix }, CleanOnly).Should().Equal(mix.TrackOrder);
    }

    [Fact]
    public async Task Mixes_count_and_draw_only_the_songs_a_restricted_viewer_can_open()
    {
        var hidden = Song("Hidden", "Explicit", "/hidden.jpg");
        var shown = Song("Shown", "Clean", "/shown.jpg");
        var mixed = new GeneratedMix { Id = Guid.NewGuid(), ProfileId = _profileId, Name = "Daily Mix 1", Kind = GeneratedMixKind.DailyMix, ArtworkUrl = "/hidden.jpg", TrackOrder = new List<Guid> { hidden.Id, shown.Id } };
        var allHidden = new GeneratedMix { Id = Guid.NewGuid(), ProfileId = _profileId, Name = "Daily Mix 2", Kind = GeneratedMixKind.DailyMix, ArtworkUrl = "/hidden.jpg", TrackOrder = new List<Guid> { hidden.Id } };
        _recommendations.GetMixesForProfileAsync(_profileId, GeneratedMixKind.DailyMix).Returns(new List<GeneratedMix> { mixed, allHidden });
        _recommendations.GetMixesForProfileAsync(_profileId, Arg.Is<GeneratedMixKind>(k => k != GeneratedMixKind.DailyMix)).Returns(new List<GeneratedMix>());
        _recommendations.GetMixByIdAsync(Arg.Any<Guid>(), _profileId).Returns(call => new[] { mixed, allHidden }.FirstOrDefault(m => m.Id == call.ArgAt<Guid>(0)));
        _music.GetLikedTrackIdsAsync(_profileId, Arg.Any<IEnumerable<Guid>>()).Returns(new HashSet<Guid>());
        Openable(shown);
        var manager = Recommendations();

        var mixes = await manager.GetMixesForProfileAsync(_profileId, CleanOnly);
        var detail = await manager.GetMixDetailAsync(mixed.Id, _profileId, CleanOnly);

        mixes.Should().ContainSingle().Which.Should().BeEquivalentTo(new { mixed.Id, TrackCount = 1, ArtworkUrl = "/shown.jpg" });
        detail?.ArtworkUrl.Should().Be("/shown.jpg");
        detail?.Tracks.Select(t => t.Id).Should().Equal(shown.Id);
        (await manager.GetMixDetailAsync(allHidden.Id, _profileId, CleanOnly)).Should().BeNull();
    }

    [Fact]
    public async Task An_unrestricted_viewer_sees_mixes_as_stored_without_another_lookup()
    {
        var mix = new GeneratedMix { Id = Guid.NewGuid(), ProfileId = _profileId, Name = "Daily Mix 1", Kind = GeneratedMixKind.DailyMix, ArtworkUrl = "/stored.jpg", TrackOrder = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() } };
        _recommendations.GetMixesForProfileAsync(_profileId, Arg.Any<GeneratedMixKind>()).Returns(call => call.Arg<GeneratedMixKind>() == GeneratedMixKind.DailyMix ? new List<GeneratedMix> { mix } : new List<GeneratedMix>());

        var mixes = await Recommendations().GetMixesForProfileAsync(_profileId, MusicAccessFilter.Unrestricted);

        mixes.Should().ContainSingle().Which.Should().BeEquivalentTo(new { TrackCount = 2, ArtworkUrl = "/stored.jpg" });
        await _recommendations.DidNotReceive().GetTracksByIdsAsync(Arg.Any<IEnumerable<Guid>>(), Arg.Any<MusicAccessFilter>());
    }

    [Fact]
    public async Task A_station_whose_seed_the_viewer_cannot_open_is_left_out_and_cannot_be_made()
    {
        var hiddenArtist = Guid.NewGuid();
        var shownArtist = new Artist { Id = Guid.NewGuid(), Name = "Shown", ArtworkUrl = "/shown.jpg" };
        var hiddenTrack = Guid.NewGuid();
        _music.GetArtistByIdAsync(shownArtist.Id, CleanOnly).Returns(shownArtist);
        _music.GetArtistByIdAsync(hiddenArtist, CleanOnly).Returns((Artist?)null);
        _music.GetTrackByIdAsync(hiddenTrack, CleanOnly).Returns((Track?)null);
        _recommendations.GetStationsForProfileAsync(_profileId).Returns(new List<Station>
        {
            new() { Id = Guid.NewGuid(), ProfileId = _profileId, Name = "Shown Radio", SeedKind = StationSeedKind.Artist, SeedArtistId = shownArtist.Id },
            new() { Id = Guid.NewGuid(), ProfileId = _profileId, Name = "Hidden Radio", SeedKind = StationSeedKind.Artist, SeedArtistId = hiddenArtist },
            new() { Id = Guid.NewGuid(), ProfileId = _profileId, Name = "Hidden Song Radio", SeedKind = StationSeedKind.Track, SeedTrackId = hiddenTrack },
            new() { Id = Guid.NewGuid(), ProfileId = _profileId, Name = "Jazz Radio", SeedKind = StationSeedKind.Genre, SeedGenre = "Jazz" }
        });
        var manager = Recommendations();

        var stations = await manager.GetStationsForProfileAsync(_profileId, CleanOnly);
        var made = await manager.SaveStationAsync(_profileId, CleanOnly, "Mine", new RadioSeed { Kind = StationSeedKind.Artist, ArtistId = hiddenArtist });
        var madeFromSong = await manager.SaveStationAsync(_profileId, CleanOnly, "Mine", new RadioSeed { Kind = StationSeedKind.Track, TrackId = hiddenTrack });

        stations.Select(s => s.Name).Should().Equal("Shown Radio", "Jazz Radio");
        stations[0].ArtworkUrl.Should().Be("/shown.jpg");
        made.Should().BeNull();
        madeFromSong.Should().BeNull();
        await _recommendations.DidNotReceive().AddStationAsync(Arg.Any<Station>());
    }

    [Fact]
    public async Task Likes_ratings_and_plays_of_music_out_of_reach_are_refused()
    {
        var hidden = Song("Hidden", "Explicit", "/hidden.jpg");
        var albumId = Guid.NewGuid();
        var artistId = Guid.NewGuid();
        _music.GetTrackByIdAsync(hidden.Id, CleanOnly).Returns((Track?)null);
        _music.GetTrackByIdAsync(hidden.Id, Arg.Is<MusicAccessFilter>(a => !a.IsRestricted)).Returns(hidden);
        _music.GetAlbumByIdAsync(albumId, CleanOnly).Returns((Album?)null);
        _music.GetArtistByIdAsync(artistId, CleanOnly).Returns((Artist?)null);
        var manager = Music();

        (await manager.SetTrackLikedAsync(_profileId, hidden.Id, true, CleanOnly)).Should().BeFalse();
        (await manager.SetTrackLikedAsync(_profileId, hidden.Id, true, MusicAccessFilter.Unrestricted)).Should().BeTrue();
        (await manager.SetAlbumRatingAsync(_profileId, albumId, 8m, false, CleanOnly)).Found.Should().BeFalse();
        (await manager.SetArtistRatingAsync(_profileId, artistId, 8m, false, CleanOnly)).Found.Should().BeFalse();
        (await manager.RecordTrackPlayAsync(_profileId, hidden.Id, 200, true, CleanOnly)).Should().Be(RecordPlayOutcome.UnknownTrack);

        await _music.Received(1).SetTrackLikedAsync(_profileId, hidden.Id, true);
        await _music.DidNotReceiveWithAnyArgs().SetAlbumRatingAsync(default, default, default, default);
        await _music.DidNotReceiveWithAnyArgs().SetArtistRatingAsync(default, default, default, default);
        await _music.DidNotReceiveWithAnyArgs().RecordPlayAsync(default, default, default, default);
    }

    [Fact]
    public async Task A_restricted_resume_point_keeps_only_the_songs_the_viewer_can_open()
    {
        var points = Substitute.For<IMusicResumeRepository>();
        var shownBefore = Song("Before", "Clean", "/a.jpg");
        var hidden = Song("Hidden", "Explicit", "/b.jpg");
        var current = Song("Current", "Clean", "/c.jpg");
        Openable(shownBefore, current);
        var manager = new MusicResumeManager(points, _music, Substitute.For<IRecentlyPlayedManager>(), Substitute.For<IClientNotifier>(), NullLogger<MusicResumeManager>.Instance);
        var sourceId = Guid.NewGuid();

        var onHidden = await manager.SaveAsync(_profileId, CleanOnly, MusicPlaySource.Playlist, sourceId, null, new[] { shownBefore.Id, hidden.Id, current.Id }, 1, 30);
        var onShown = await manager.SaveAsync(_profileId, CleanOnly, MusicPlaySource.Playlist, sourceId, null, new[] { shownBefore.Id, hidden.Id, current.Id }, 2, 30);

        onHidden.Should().Be(MusicResumeSaveOutcome.NotFound);
        onShown.Should().Be(MusicResumeSaveOutcome.Saved);
        await points.Received(1).SaveAsync(_profileId, MusicPlaySource.Playlist, sourceId, null,
            Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { shownBefore.Id, current.Id })), 1, 30);
    }

    [Fact]
    public async Task Ai_playlists_and_recently_played_mixes_show_only_songs_in_reach()
    {
        var users = Substitute.For<IUserRepository>();
        var settings = Substitute.For<ISystemSettingsRepository>();
        var openAi = Substitute.For<IOpenAiClient>();
        users.GetProfileByIdAsync(_profileId).Returns(new UserProfile { Id = _profileId, Name = "Kid", AiMusicPlaylistsEnabled = true });
        settings.GetSettingsAsync().Returns(new ServerSetting { EnableAiMusicPlaylists = true, EnableForYou = true });
        openAi.IsConfiguredAsync().Returns(true);
        openAi.GetEmbeddingModelAsync().Returns("text-embedding-3-small");
        var hidden = Song("Hidden", "Explicit", "/hidden.jpg");
        var shown = Song("Shown", "Clean", "/shown.jpg");
        var mixed = new GeneratedMix { Id = Guid.NewGuid(), Name = "Party", Kind = GeneratedMixKind.Requested, ArtworkUrl = "/hidden.jpg", TrackOrder = new List<Guid> { hidden.Id, shown.Id } };
        var allHidden = new GeneratedMix { Id = Guid.NewGuid(), Name = "After Dark", Kind = GeneratedMixKind.Requested, ArtworkUrl = "/hidden.jpg", TrackOrder = new List<Guid> { hidden.Id } };
        _ai.GetAiMixesAsync(_profileId).Returns(new List<GeneratedMix> { mixed, allHidden });
        _ai.GetBlendPartnersAsync(_profileId).Returns(new List<BlendPartner>());
        _recommendations.GetMixesByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), _profileId).Returns(new List<GeneratedMix> { mixed, allHidden });
        var playlists = Substitute.For<IPlaylistRepository>();
        playlists.GetVisibleSummariesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), _profileId, Arg.Any<PlaylistAccessFilter>()).Returns(new List<Vora.Application.Playlists.ViewModels.PlaylistSummaryVM>());
        Openable(shown);
        var service = new AiPlaylistService(_ai, _recommendations, users, openAi, settings, new NullTaskProgressReporter(), NullLogger<AiPlaylistService>.Instance);
        var recentlyPlayed = new RecentlyPlayedManager(_music, _recommendations, _ai, playlists, Substitute.For<ISmartPlaylistRepository>());

        var lists = await service.GetForProfileAsync(_profileId, CleanOnly);
        var tiles = await recentlyPlayed.TilesAsync(_profileId, new PlaylistAccessFilter { AllowedMusicRatings = new List<string> { "Clean" } },
            new[] { (RecentlyPlayedKind.Mix, mixed.Id), (RecentlyPlayedKind.Mix, allHidden.Id) });

        lists.Requests.Should().ContainSingle().Which.Should().BeEquivalentTo(new { mixed.Id, TrackCount = 1, ArtworkUrl = "/shown.jpg" });
        lists.Requests[0].ArtworkUrls.Should().Equal("/shown.jpg");
        tiles[0].Should().BeEquivalentTo(new { TrackCount = 1, ArtworkUrl = "/shown.jpg" });
        tiles[0]?.ArtworkUrls.Should().Equal("/shown.jpg");
        tiles[1].Should().BeNull();
    }

    [Fact]
    public async Task Listening_now_shows_only_the_viewers_account_and_songs_it_can_open()
    {
        var tracker = new ServerPlaybackTracker();
        var myAccount = Guid.NewGuid();
        var me = Guid.NewGuid();
        var sibling = Guid.NewGuid();
        var parent = Guid.NewGuid();
        var neighbour = Guid.NewGuid();
        var clean = Song("Clean", "Clean", "/clean.jpg");
        var explicitSong = Song("Explicit", "Explicit", "/explicit.jpg");
        ServerPlaybackHeartbeat Beat(Guid profile, Guid account, Track track) => new() { ProfileId = profile, AccountId = account, ProfileName = "p", TrackId = track.Id, TrackTitle = track.Title };
        tracker.Heartbeat(Beat(me, myAccount, clean));
        tracker.Heartbeat(Beat(sibling, myAccount, clean));
        tracker.Heartbeat(Beat(parent, myAccount, explicitSong));
        tracker.Heartbeat(Beat(neighbour, Guid.NewGuid(), clean));
        Openable(clean);
        var manager = new ListeningNowManager(tracker, _music);

        var restricted = await manager.GetAsync(me, myAccount, CleanOnly);
        var ownAccount = await manager.GetAsync(me, myAccount, MusicAccessFilter.Unrestricted);
        var admin = await manager.GetAsync(me, null, MusicAccessFilter.Unrestricted);

        restricted.Select(s => s.ProfileId).Should().Equal(sibling);
        ownAccount.Select(s => s.ProfileId).Should().BeEquivalentTo(new[] { sibling, parent });
        admin.Select(s => s.ProfileId).Should().BeEquivalentTo(new[] { sibling, parent, neighbour });
    }

    [Fact]
    public async Task A_playlist_takes_nothing_the_viewer_cannot_open()
    {
        var repository = Substitute.For<IPlaylistRepository>();
        var playlistId = Guid.NewGuid();
        var hidden = Guid.NewGuid();
        var shown = Guid.NewGuid();
        var access = new PlaylistAccessFilter { AllowedMusicRatings = new List<string> { "Clean" } };
        repository.IsVisibleAsync(hidden, access).Returns(false);
        repository.IsVisibleAsync(shown, access).Returns(true);
        repository.IsPlaylistOwnerAsync(playlistId, _profileId).Returns(true);
        var manager = new PlaylistManager(repository, Substitute.For<IPlaylistImageStore>());

        (await manager.AddToPlaylistAsync(playlistId, _profileId, hidden, access)).Should().BeFalse();
        (await manager.AddToPlaylistAsync(playlistId, _profileId, shown, access)).Should().BeTrue();

        await repository.Received(1).AddPlaylistItemAsync(Arg.Is<PlaylistItem>(i => i.MediaItemId == shown));
        await repository.DidNotReceive().AddPlaylistItemAsync(Arg.Is<PlaylistItem>(i => i.MediaItemId == hidden));
    }

    private static Func<MediaItem, bool> Visible(MediaAccessFilter access)
    {
        Expression<Func<MediaItem, bool>> rule = MediaAccessRules.Visible(access);
        return rule.Compile();
    }

    [Fact]
    public void The_media_rule_holds_songs_to_the_music_allowlist_and_leaves_video_alone()
    {
        var musicOnly = Visible(new MediaAccessFilter { AllowedMusicRatings = new List<string> { "Clean" } });
        var blockUnrated = Visible(new MediaAccessFilter { AllowedMusicRatings = new List<string> { "Clean" }, BlockUnratedContent = true });
        var everything = Visible(MediaAccessFilter.Everything);

        var cleanSong = new Track { Title = "a", ContentRating = "Clean" };
        var explicitSong = new Track { Title = "b", ContentRating = "Explicit" };
        var untaggedSong = new Track { Title = "c" };
        var rMovie = new Movie { Title = "d", ContentRating = "R" };
        var unratedMovie = new Movie { Title = "e" };
        var show = new TvShow { Title = "f", ContentRating = "TV-MA" };

        musicOnly(cleanSong).Should().BeTrue();
        musicOnly(explicitSong).Should().BeFalse();
        musicOnly(untaggedSong).Should().BeTrue();
        musicOnly(rMovie).Should().BeTrue();
        musicOnly(unratedMovie).Should().BeTrue();
        musicOnly(show).Should().BeTrue();
        blockUnrated(untaggedSong).Should().BeFalse();
        blockUnrated(unratedMovie).Should().BeFalse();
        everything(explicitSong).Should().BeTrue();
        new MediaAccessFilter { AllowedMusicRatings = new List<string> { "Clean" } }.IsRestricted().Should().BeFalse();
    }
}
