using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Search;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Search;

public class LiveTvSearchTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 15, 0, 0, DateTimeKind.Utc);

    private readonly IIptvRepository _iptv = Substitute.For<IIptvRepository>();
    private readonly IIptvEpgService _epg = Substitute.For<IIptvEpgService>();
    private readonly IProgramReminderRepository _reminders = Substitute.For<IProgramReminderRepository>();
    private readonly IUserManager _users = Substitute.For<IUserManager>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly ServerSetting _serverSetting = new() { EnableLiveTv = true };
    private readonly Dictionary<string, List<IptvProgramDto>> _guide = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IptvPlaylist> _playlists = [];
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly UserVM _user;
    private readonly UserProfileVM _profile;
    private readonly LiveTvSearch _search;

    public LiveTvSearchTests()
    {
        _profile = new UserProfileVM { Id = _profileId, HasAllIptvAccess = true, HasAllLibraryAccess = true };
        _user = new UserVM { Id = _accountId, HasAllIptvAccess = true, Profiles = [_profile] };
        _users.GetUserAccountAsync(_accountId).Returns(_user);
        _settings.GetSettingsAsync().Returns(_serverSetting);
        _iptv.GetAllPlaylistsAsync().Returns(_ => _playlists);
        _iptv.GetSessionsForProfileAsync(_profileId).Returns(new List<IptvRecordingSession>());
        _epg.GetProgramsForChannels(Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(call => call.Arg<List<string>>().ToDictionary(id => id, id => _guide.GetValueOrDefault(id) ?? [], StringComparer.OrdinalIgnoreCase));
        _reminders.ListEndingAfterAsync(Arg.Any<Guid>(), Arg.Any<DateTime>()).Returns(new List<ProgramReminder>());
        _search = new LiveTvSearch(_iptv, _epg, _reminders, _users, _settings, new FixedClock(Now));
    }

    private LiveTvSearchViewer Viewer(string? deviceId = null, bool isAdmin = false) => new(_accountId, _profileId, deviceId, isAdmin);

    [Fact]
    public async Task A_guide_programme_comes_back_with_its_channel_ready_to_play()
    {
        var playlist = Playlist("Sky");
        var channel = AddChannel(playlist, "sky.sports", "Sky Sports Main Event", "401");
        AddProgram("sky.sports", "Live Premier League", Now.AddHours(2), "Arsenal v Chelsea");

        var results = await _search.SearchAsync("arsenal", Viewer(), cancellationToken: TestContext.Current.CancellationToken);

        var result = results.Should().ContainSingle().Subject;
        result.Channel.Id.Should().Be(channel.Id);
        result.Channel.ChannelNumber.Should().Be("401");
        result.Channel.StreamUrl.Should().Be("vora-channel:" + channel.Id);
        result.Channel.PlaylistName.Should().Be("Sky");
        result.Program?.Title.Should().Be("Live Premier League");
        result.IsLive.Should().BeFalse();
        result.RecordingScheduled.Should().BeFalse();
    }

    [Fact]
    public async Task Channels_the_guide_would_not_show_are_left_out()
    {
        var playlist = Playlist("Main");
        playlist.CountryFilter = "GB";
        AddChannel(playlist, "hidden", "Arsenal Hidden", "1", c => c.IsHiddenByAdmin = true);
        AddChannel(playlist, "down", "Arsenal Down", "2", c => c.IsHealthy = false);
        AddChannel(playlist, "radio", "Arsenal Radio", "3", c => c.Kind = IptvChannelKind.Radio);
        AddChannel(playlist, "abroad", "Arsenal Abroad", "4", c => c.CountryCode = "US");
        AddChannel(playlist, "home", "Arsenal Home", "5", c => c.CountryCode = "GB");
        var inactive = Playlist("Off");
        inactive.IsActive = false;
        AddChannel(inactive, "off", "Arsenal Off", "6");

        var results = await _search.SearchAsync("arsenal", Viewer(), cancellationToken: TestContext.Current.CancellationToken);

        results.Select(r => r.Channel.Name).Should().Equal("Arsenal Home");
    }

    [Fact]
    public async Task Playlists_the_account_or_profile_cannot_reach_are_left_out()
    {
        var allowed = Playlist("Allowed");
        var blocked = Playlist("Blocked");
        AddChannel(allowed, "a", "Arsenal A", "1");
        AddChannel(blocked, "b", "Arsenal B", "2");
        _profile.HasAllIptvAccess = false;
        _profile.AllowedIptvPlaylistIds = [allowed.Id];

        var results = await _search.SearchAsync("arsenal", Viewer(), cancellationToken: TestContext.Current.CancellationToken);

        results.Select(r => r.Channel.Name).Should().Equal("Arsenal A");
    }

    [Fact]
    public async Task The_devices_hidden_channels_and_turned_off_providers_are_left_out()
    {
        var shown = Playlist("Shown");
        var turnedOff = Playlist("Turned off");
        AddChannel(shown, "keep", "Arsenal Keep", "1");
        AddChannel(shown, "hide", "Arsenal Hide", "2");
        AddChannel(turnedOff, "other", "Arsenal Other", "3");
        _users.GetProfileDeviceIptvPrefsAsync(_profileId, "tv-1")
            .Returns($$"""{"enabledProviders":["{{shown.Id}}"],"hiddenChannels":["hide"],"favoriteChannels":[]}""");

        var results = await _search.SearchAsync("arsenal", Viewer("tv-1"), cancellationToken: TestContext.Current.CancellationToken);

        results.Select(r => r.Channel.Name).Should().Equal("Arsenal Keep");
    }

    [Fact]
    public async Task Parental_controls_keep_restricted_programmes_out_and_hide_them_on_a_channel_match()
    {
        var playlist = Playlist("Main");
        AddChannel(playlist, "horror", "Horror Channel", "13");
        AddProgram("horror", "Midnight Slasher", Now.AddMinutes(-20), rating: "TV-MA");
        AddProgram("horror", "Slasher Season", Now.AddHours(3), rating: "TV-MA");
        _profile.HasAllLibraryAccess = false;
        _profile.AllowedTvRatings = ["TV-PG"];

        (await _search.SearchAsync("slasher", Viewer(), cancellationToken: TestContext.Current.CancellationToken)).Should().BeEmpty();

        var channelHit = (await _search.SearchAsync("horror channel", Viewer(), cancellationToken: TestContext.Current.CancellationToken)).Should().ContainSingle().Subject;
        channelHit.Program?.Title.Should().Be("Restricted Content");
    }

    [Fact]
    public async Task A_profile_with_every_library_still_keeps_to_its_tv_ratings()
    {
        var playlist = Playlist("Main");
        AddChannel(playlist, "horror", "Horror Channel", "13");
        AddProgram("horror", "Midnight Slasher", Now.AddMinutes(-20), rating: "TV-MA");
        _profile.HasAllLibraryAccess = true;
        _profile.AllowedTvRatings = ["TV-PG"];

        (await _search.SearchAsync("slasher", Viewer(), cancellationToken: TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_profile_limited_to_some_libraries_but_not_ratings_finds_rated_programmes()
    {
        var playlist = Playlist("Main");
        AddChannel(playlist, "horror", "Horror Channel", "13");
        AddProgram("horror", "Midnight Slasher", Now.AddMinutes(-20), rating: "TV-MA");
        _profile.HasAllLibraryAccess = false;
        _profile.AllowedTvRatings = [];

        (await _search.SearchAsync("slasher", Viewer(), cancellationToken: TestContext.Current.CancellationToken)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_programme_already_set_to_record_says_so()
    {
        var playlist = Playlist("Main");
        AddChannel(playlist, "c1", "Sports", "1");
        var program = AddProgram("c1", "Darts Final", Now.AddHours(1));
        _iptv.GetSessionsForProfileAsync(_profileId).Returns(new List<IptvRecordingSession>
        {
            new() { ExternalProgramId = program.Id, Status = IptvRecordingSessionStatus.Pending }
        });

        (await _search.SearchAsync("darts", Viewer(), cancellationToken: TestContext.Current.CancellationToken)).Should().ContainSingle().Which.RecordingScheduled.Should().BeTrue();
    }

    [Fact]
    public async Task A_programme_with_a_reminder_carries_its_id_and_one_on_now_does_not()
    {
        var playlist = Playlist("Main");
        var channel = AddChannel(playlist, "C1", "Sports", "1");
        var later = AddProgram("C1", "Darts Final", Now.AddHours(1));
        var onNow = AddProgram("C1", "Darts Semi", Now.AddMinutes(-30));
        var laterReminder = new ProgramReminder { ProfileId = _profileId, ChannelId = channel.Id, Channel = channel, ProgramId = later.Id, Title = later.Title, StartTime = later.StartTime, EndTime = later.EndTime };
        var onNowReminder = new ProgramReminder { ProfileId = _profileId, ChannelId = channel.Id, Channel = channel, ProgramId = onNow.Id, Title = onNow.Title, StartTime = onNow.StartTime, EndTime = onNow.EndTime };
        _reminders.ListEndingAfterAsync(_profileId, Now).Returns(new List<ProgramReminder> { laterReminder, onNowReminder });

        var results = await _search.SearchAsync("darts", Viewer(), cancellationToken: TestContext.Current.CancellationToken);

        results.Single(r => r.Program?.Title == "Darts Final").ReminderId.Should().Be(laterReminder.Id);
        results.Single(r => r.Program?.Title == "Darts Semi").ReminderId.Should().BeNull();
    }

    [Fact]
    public async Task Nothing_comes_back_when_live_tv_is_off_except_for_an_admin()
    {
        var playlist = Playlist("Main");
        AddChannel(playlist, "c1", "Arsenal TV", "1");
        _serverSetting.EnableLiveTv = false;

        (await _search.SearchAsync("arsenal", Viewer(), cancellationToken: TestContext.Current.CancellationToken)).Should().BeEmpty();
        (await _search.SearchAsync("arsenal", Viewer(isAdmin: true), cancellationToken: TestContext.Current.CancellationToken)).Should().ContainSingle();
    }

    [Fact]
    public async Task Nothing_comes_back_without_an_account()
    {
        var playlist = Playlist("Main");
        AddChannel(playlist, "c1", "Arsenal TV", "1");

        (await _search.SearchAsync("arsenal", new LiveTvSearchViewer(null, null, null, false), cancellationToken: TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_channel_in_two_playlists_is_listed_once()
    {
        AddChannel(Playlist("One"), "same", "Arsenal TV", "1");
        AddChannel(Playlist("Two"), "same", "Arsenal TV", "1");

        (await _search.SearchAsync("arsenal", Viewer(), cancellationToken: TestContext.Current.CancellationToken)).Should().ContainSingle();
    }

    private IptvPlaylist Playlist(string name)
    {
        var playlist = new IptvPlaylist { Id = Guid.NewGuid(), Name = name, Channels = [] };
        _playlists.Add(playlist);
        return playlist;
    }

    private static IptvChannel AddChannel(IptvPlaylist playlist, string externalId, string name, string number, Action<IptvChannel>? change = null)
    {
        var channel = new IptvChannel
        {
            ExternalChannelId = externalId,
            Name = name,
            ChannelNumber = number,
            StreamUrl = "http://example.com/" + externalId,
            Kind = IptvChannelKind.Tv,
            PlaylistId = playlist.Id
        };
        change?.Invoke(channel);
        playlist.Channels.Add(channel);
        return channel;
    }

    private IptvProgramDto AddProgram(string channelId, string title, DateTime start, string? description = null, string rating = "NR")
    {
        var program = new IptvProgramDto
        {
            Id = $"{channelId}-{start.Ticks}",
            ChannelId = channelId,
            Title = title,
            Description = description,
            StartTime = start,
            EndTime = start.AddHours(1),
            ContentRating = rating
        };
        if (!_guide.TryGetValue(channelId, out var list)) _guide[channelId] = list = [];
        list.Add(program);
        return program;
    }

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }
}
