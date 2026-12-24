using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Settings;
using Vora.Application.Media;
using Vora.Application.Users;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.LastFm;
using Vora.Plugins.Providers.ListenBrainz;

namespace Vora.Application.Tests.Media;

public class ListenBrainzLinkTests
{
    private readonly IMusicRepository _music = Substitute.For<IMusicRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IMusicDataSources _sources = Substitute.For<IMusicDataSources>();
    private readonly IUserTokenScrobblingProvider _listenBrainz = Substitute.For<IUserTokenScrobblingProvider>();
    private readonly IWebAuthScrobblingProvider _lastFm = Substitute.For<IWebAuthScrobblingProvider>();
    private readonly UserProfile _profile = new() { Id = Guid.NewGuid(), Name = "Andy" };
    private readonly MusicManager _manager;

    public ListenBrainzLinkTests()
    {
        _listenBrainz.Id.Returns(ListenBrainzListeningDataProvider.PluginId);
        _lastFm.Id.Returns(LastFmListeningDataProvider.PluginId);
        _users.GetProfileByIdAsync(_profile.Id).Returns(_profile);
        _sources.FindAsync<IUserTokenScrobblingProvider>(ListenBrainzListeningDataProvider.PluginId, Arg.Any<CancellationToken>()).Returns(_listenBrainz);
        _sources.ScrobblersAsync(Arg.Any<CancellationToken>()).Returns(new IScrobblingProvider[] { _listenBrainz, _lastFm });
        _sources.FindAsync<IWebAuthScrobblingProvider>(LastFmListeningDataProvider.PluginId, Arg.Any<CancellationToken>()).Returns((IWebAuthScrobblingProvider?)null);
        _manager = new MusicManager(
            _music,
            _users,
            Array.Empty<IMusicArtworkProvider>(),
            _sources,
            Substitute.For<IClientNotifier>(),
            Options.Create(new StoragePathsOptions()),
            new NullTaskProgressReporter(),
            NullLogger<MusicManager>.Instance);
    }

    [Fact]
    public async Task A_valid_token_is_stored_with_the_user_name_it_belongs_to()
    {
        _listenBrainz.ValidateTokenAsync("good-token", Arg.Any<CancellationToken>()).Returns(new UserTokenCheck { Outcome = UserTokenOutcome.Valid, UserName = "andy" });

        var result = await _manager.LinkListenBrainzAsync(_profile.Id, "  good-token  ", TestContext.Current.CancellationToken);

        result.Should().Be(ListenBrainzLinkResult.Linked("andy"));
        _profile.ListenBrainzToken.Should().Be("good-token");
        _profile.ListenBrainzUsername.Should().Be("andy");
        await _users.Received(1).UpdateProfileAsync(_profile);
    }

    [Fact]
    public async Task A_rejected_token_is_not_stored()
    {
        _listenBrainz.ValidateTokenAsync("bad-token", Arg.Any<CancellationToken>()).Returns(UserTokenCheck.Invalid);

        var result = await _manager.LinkListenBrainzAsync(_profile.Id, "bad-token", TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(ListenBrainzLinkOutcome.Rejected);
        _profile.ListenBrainzToken.Should().BeNull();
        await _users.DidNotReceive().UpdateProfileAsync(Arg.Any<UserProfile>());
    }

    [Fact]
    public async Task ListenBrainz_not_answering_is_reported_as_unreachable_not_rejected()
    {
        _listenBrainz.ValidateTokenAsync("token", Arg.Any<CancellationToken>()).Returns(UserTokenCheck.Unavailable);

        (await _manager.LinkListenBrainzAsync(_profile.Id, "token", TestContext.Current.CancellationToken)).Outcome.Should().Be(ListenBrainzLinkOutcome.Unreachable);
    }

    [Fact]
    public async Task An_oversized_token_is_rejected_without_asking_listenbrainz()
    {
        var result = await _manager.LinkListenBrainzAsync(_profile.Id, new string('x', ScrobbleAccounts.MaxTokenLength + 1), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(ListenBrainzLinkOutcome.Rejected);
        await _listenBrainz.DidNotReceiveWithAnyArgs().ValidateTokenAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Linking_is_refused_when_the_plugin_is_off()
    {
        _sources.FindAsync<IUserTokenScrobblingProvider>(ListenBrainzListeningDataProvider.PluginId, Arg.Any<CancellationToken>()).Returns((IUserTokenScrobblingProvider?)null);

        (await _manager.LinkListenBrainzAsync(_profile.Id, "token", TestContext.Current.CancellationToken)).Outcome.Should().Be(ListenBrainzLinkOutcome.ServiceOff);
    }

    [Fact]
    public async Task Unlinking_forgets_the_token_and_user_name()
    {
        _profile.ListenBrainzToken = "token";
        _profile.ListenBrainzUsername = "andy";

        await _manager.UnlinkListenBrainzAsync(_profile.Id);

        _profile.ListenBrainzToken.Should().BeNull();
        _profile.ListenBrainzUsername.Should().BeNull();
        await _users.Received(1).UpdateProfileAsync(_profile);
    }

    [Fact]
    public async Task The_status_names_the_linked_user_and_never_carries_the_token()
    {
        _profile.ListenBrainzToken = "secret-token";
        _profile.ListenBrainzUsername = "andy";

        var status = await _manager.GetScrobblingStatusAsync(_profile.Id, TestContext.Current.CancellationToken);

        status.Should().NotBeNull();
        status?.ListenBrainz.Available.Should().BeTrue();
        status?.ListenBrainz.Linked.Should().BeTrue();
        status?.ListenBrainz.Username.Should().Be("andy");
        status?.LastFm.Available.Should().BeFalse();
        System.Text.Json.JsonSerializer.Serialize(status).Should().NotContain("secret-token");
    }

    [Fact]
    public async Task A_completed_play_is_sent_to_each_service_the_profile_linked_with_its_ids()
    {
        var trackId = Guid.NewGuid();
        var albumId = Guid.NewGuid();
        var artist = new Artist { Name = "Radiohead", MusicBrainzId = "a74b1b7f-71a5-4011-9441-d0b5e4122711" };
        _music.GetTrackByIdAsync(trackId, Arg.Any<MusicAccessFilter>()).Returns(new Track
        {
            Id = trackId,
            Title = "Karma Police",
            AlbumId = albumId,
            DurationSeconds = 262,
            MusicBrainzRecordingId = "9e2ad5bc-c6f9-40d2-a36f-3122ee2072a3",
        });
        _music.GetAlbumByIdAsync(albumId, Arg.Any<MusicAccessFilter>()).Returns(new Album
        {
            Id = albumId,
            Title = "OK Computer",
            Artist = artist,
            MusicBrainzId = "b1392450-e666-3926-a536-22c65f834433",
        });
        _profile.ListenBrainzToken = "lb-token";

        await _manager.RecordTrackPlayAsync(_profile.Id, trackId, 262, completed: true, MusicAccessFilter.Unrestricted);

        await _listenBrainz.Received(1).ScrobbleAsync("lb-token", Arg.Is<ScrobbleTrack>(t =>
            t.Artist == "Radiohead"
            && t.Title == "Karma Police"
            && t.Album == "OK Computer"
            && t.RecordingMusicBrainzId == "9e2ad5bc-c6f9-40d2-a36f-3122ee2072a3"
            && t.ReleaseGroupMusicBrainzId == "b1392450-e666-3926-a536-22c65f834433"
            && t.ArtistMusicBrainzId == "a74b1b7f-71a5-4011-9441-d0b5e4122711"), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await _lastFm.DidNotReceiveWithAnyArgs().ScrobbleAsync(default!, default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_profile_with_no_linked_service_asks_no_service()
    {
        var trackId = Guid.NewGuid();
        _music.GetTrackByIdAsync(trackId, Arg.Any<MusicAccessFilter>()).Returns(new Track { Id = trackId, Title = "Creep", Artist = "Radiohead", DurationSeconds = 200 });

        await _manager.RecordTrackPlayAsync(_profile.Id, trackId, 200, completed: true, MusicAccessFilter.Unrestricted);

        await _sources.DidNotReceive().ScrobblersAsync(Arg.Any<CancellationToken>());
    }
}
