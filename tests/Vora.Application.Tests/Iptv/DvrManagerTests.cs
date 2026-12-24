using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Iptv;

public class DvrManagerTests
{
    private readonly IIptvRepository _repo;
    private readonly IIptvEpgService _epg;
    private readonly IClientNotifier _notifier;
    private readonly ISystemSettingsRepository _settingsRepo;
    private readonly IUserManager _users;
    private readonly IDvrRecordingService _recordings;
    private readonly IDvrConversions _conversions = Substitute.For<IDvrConversions>();
    private readonly DvrManager _manager;

    public DvrManagerTests()
    {
        _repo = Substitute.For<IIptvRepository>();
        _epg = Substitute.For<IIptvEpgService>();
        _notifier = Substitute.For<IClientNotifier>();
        _settingsRepo = Substitute.For<ISystemSettingsRepository>();
        _users = Substitute.For<IUserManager>();
        _recordings = Substitute.For<IDvrRecordingService>();
        _manager = new DvrManager(_repo, _epg, _users, NullLogger<DvrManager>.Instance, _notifier, _settingsRepo, _recordings, _conversions);
        _repo.GetUserWithQuotaAsync(Arg.Any<Guid>()).Returns(call => RecordingAccount(call.Arg<Guid>()));
        _repo.GetUserProfileAsync(ScheduleProfileId).Returns(new UserProfile { Id = ScheduleProfileId, Name = "p", UserId = ScheduleAccountId, IsAdmin = true });
        _users.GetUserAccountAsync(ScheduleAccountId).Returns(new UserVM
        {
            Id = ScheduleAccountId,
            HasAllIptvAccess = true,
            Profiles = new List<UserProfileVM> { new() { Id = ScheduleProfileId, HasAllIptvAccess = true } }
        });
    }

    private static readonly Guid ScheduleAccountId = Guid.NewGuid();
    private static readonly Guid ScheduleProfileId = Guid.NewGuid();

    private static User RecordingAccount(Guid id, bool canRecord = true) =>
        new() { Id = id, Email = "viewer@example.com", DisplayName = "Viewer", CanRecordLiveTv = canRecord };

    private void AllowChannel(UserProfile profile, Guid channelId, Guid playlistId, bool accountAllowsPlaylist, bool profileAllowsPlaylist = true)
    {
        _repo.GetChannelByIdAsync(channelId).Returns(new IptvChannel { Id = channelId, ExternalChannelId = "ch1", Name = "Channel", StreamUrl = "https://iptv.example.com/ch1.ts", PlaylistId = playlistId });
        _users.GetUserAccountAsync(profile.UserId).Returns(new UserVM
        {
            Id = profile.UserId,
            HasAllIptvAccess = false,
            AllowedIptvPlaylistIds = accountAllowsPlaylist ? new List<Guid> { playlistId } : new List<Guid>(),
            Profiles = new List<UserProfileVM>
            {
                new() { Id = profile.Id, HasAllIptvAccess = false, AllowedIptvPlaylistIds = profileAllowsPlaylist ? new List<Guid> { playlistId } : new List<Guid>() }
            }
        });
    }

    [Fact]
    public async Task ScheduleRecordingAsync_refuses_a_channel_on_a_playlist_the_account_may_not_watch()
    {
        var profile = MakeProfile(isAdmin: false, canRecord: true);
        _repo.GetUserProfileAsync(profile.Id).Returns(profile);
        var channelId = Guid.NewGuid();
        AllowChannel(profile, channelId, Guid.NewGuid(), accountAllowsPlaylist: false);

        var act = async () => await _manager.ScheduleRecordingAsync(profile.Id, channelId, "Title", null, false);

        await act.Should().ThrowAsync<UnauthorizedAccessException>().WithMessage("*access to the channel's playlist*");
        await _repo.DidNotReceiveWithAnyArgs().CreateRecordingScheduleAsync(default!);
    }

    [Fact]
    public async Task ScheduleRecordingAsync_refuses_a_channel_on_a_playlist_the_profile_may_not_watch()
    {
        var profile = MakeProfile(isAdmin: false, canRecord: true);
        _repo.GetUserProfileAsync(profile.Id).Returns(profile);
        var channelId = Guid.NewGuid();
        AllowChannel(profile, channelId, Guid.NewGuid(), accountAllowsPlaylist: true, profileAllowsPlaylist: false);

        var act = async () => await _manager.ScheduleRecordingAsync(profile.Id, channelId, "Title", null, false);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        await _repo.DidNotReceiveWithAnyArgs().CreateRecordingScheduleAsync(default!);
    }

    [Fact]
    public async Task ScheduleRecordingAsync_records_a_channel_both_allowlists_include()
    {
        var profile = MakeProfile(isAdmin: false, canRecord: true);
        _repo.GetUserProfileAsync(profile.Id).Returns(profile);
        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule>());
        var channelId = Guid.NewGuid();
        AllowChannel(profile, channelId, Guid.NewGuid(), accountAllowsPlaylist: true);
        GuideLists(Program("now", "Title", -30, 30));

        await _manager.ScheduleRecordingAsync(profile.Id, channelId, "Title", null, false);

        await _repo.Received(1).CreateRecordingScheduleAsync(Arg.Is<IptvRecordingSchedule>(s => s.ChannelId == channelId));
    }

    [Fact]
    public async Task ScheduleRecordingAsync_records_the_programme_on_now_when_a_player_sends_no_programme()
    {
        var channelId = ChannelForRecording();
        GuideLists(Program("earlier", "Traitor", -150, -30), Program("now", "Traitor", -30, 90), Program("later", "Traitor", 300, 420));

        var schedule = await _manager.ScheduleRecordingAsync(_recordingProfile.Id, channelId, "Traitor", null, false);

        schedule.ProgramId.Should().Be("now");
        schedule.Title.Should().Be("Traitor");
    }

    [Fact]
    public async Task ScheduleRecordingAsync_records_the_next_showing_when_the_title_is_not_on_now()
    {
        var channelId = ChannelForRecording();
        GuideLists(Program("now", "Cold Pursuit", -30, 90), Program("later", "The Commuter", 120, 240));

        var schedule = await _manager.ScheduleRecordingAsync(_recordingProfile.Id, channelId, "the commuter", null, false);

        schedule.ProgramId.Should().Be("later");
        schedule.Title.Should().Be("The Commuter");
    }

    [Fact]
    public async Task ScheduleRecordingAsync_records_what_is_on_now_when_the_player_sent_the_channel_name()
    {
        var channelId = ChannelForRecording();
        GuideLists(Program("now", "Football Replay", -30, 90));

        var schedule = await _manager.ScheduleRecordingAsync(_recordingProfile.Id, channelId, "Channel", null, false);

        schedule.ProgramId.Should().Be("now");
        schedule.Title.Should().Be("Football Replay");
    }

    [Fact]
    public async Task ScheduleRecordingAsync_refuses_an_episode_the_guide_cannot_place()
    {
        var channelId = ChannelForRecording();
        GuideLists();

        var act = async () => await _manager.ScheduleRecordingAsync(_recordingProfile.Id, channelId, "Traitor", null, false);

        await act.Should().ThrowAsync<NothingToRecordException>().WithMessage("*Channel*");
        await _repo.DidNotReceiveWithAnyArgs().CreateRecordingScheduleAsync(default!);
    }

    [Fact]
    public async Task ScheduleRecordingAsync_keeps_a_series_by_title_without_a_programme()
    {
        var channelId = ChannelForRecording();
        GuideLists();

        var schedule = await _manager.ScheduleRecordingAsync(_recordingProfile.Id, channelId, "Traitor", null, true);

        schedule.ProgramId.Should().BeNull();
        schedule.Title.Should().Be("Traitor");
    }

    private readonly UserProfile _recordingProfile = MakeProfile(isAdmin: true);

    private Guid ChannelForRecording()
    {
        _repo.GetUserProfileAsync(_recordingProfile.Id).Returns(_recordingProfile);
        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule>());
        var channelId = Guid.NewGuid();
        AllowChannel(_recordingProfile, channelId, Guid.NewGuid(), accountAllowsPlaylist: true);
        return channelId;
    }

    private void GuideLists(params IptvProgramDto[] programs)
    {
        _epg.GetProgramsForChannels(Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>> { ["ch1"] = programs.ToList() });
    }

    private static IptvProgramDto Program(string id, string title, int startMinutes, int endMinutes) => new()
    {
        Id = id,
        ChannelId = "ch1",
        Title = title,
        StartTime = DateTime.UtcNow.AddMinutes(startMinutes),
        EndTime = DateTime.UtcNow.AddMinutes(endMinutes)
    };

    private static UserProfile MakeProfile(bool isAdmin = false, bool canRecord = false)
    {
        return new UserProfile
        {
            Id = Guid.NewGuid(),
            Name = "p",
            UserId = Guid.NewGuid(),
            IsAdmin = isAdmin,
            CanRecordLiveTv = canRecord
        };
    }

    [Fact]
    public async Task ScheduleRecordingAsync_throws_when_profile_missing()
    {
        _repo.GetUserProfileAsync(Arg.Any<Guid>()).Returns((UserProfile?)null);

        var act = async () => await _manager.ScheduleRecordingAsync(Guid.NewGuid(), Guid.NewGuid(), "Title", null, false);

        await act.Should().ThrowAsync<UnauthorizedAccessException>()
            .WithMessage("*Profile not found*");
    }

    [Fact]
    public async Task ScheduleRecordingAsync_throws_when_profile_lacks_dvr_permission()
    {
        var profile = MakeProfile(isAdmin: false, canRecord: false);
        _repo.GetUserProfileAsync(profile.Id).Returns(profile);

        var act = async () => await _manager.ScheduleRecordingAsync(profile.Id, Guid.NewGuid(), "Title", null, false);

        await act.Should().ThrowAsync<UnauthorizedAccessException>()
            .WithMessage("*does not have DVR permissions*");
    }

    [Fact]
    public async Task ScheduleRecordingAsync_persists_schedule_when_admin_overrides_permission()
    {
        var profile = MakeProfile(isAdmin: true, canRecord: false);
        _repo.GetUserProfileAsync(profile.Id).Returns(profile);
        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule>());
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting());

        var channelId = Guid.NewGuid();
        AllowChannel(profile, channelId, Guid.NewGuid(), accountAllowsPlaylist: true);
        var schedule = await _manager.ScheduleRecordingAsync(profile.Id, channelId, "Title", "prog-1", true, keepMaxEpisodes: 5);

        schedule.Title.Should().Be("Title");
        schedule.ChannelId.Should().Be(channelId);
        schedule.ProgramId.Should().Be("prog-1");
        schedule.IsSeriesRecording.Should().BeTrue();
        schedule.KeepMaxEpisodes.Should().Be(5);
        schedule.UserId.Should().Be(profile.UserId);
        schedule.ProfileId.Should().Be(profile.Id);
        await _repo.Received(1).CreateRecordingScheduleAsync(Arg.Any<IptvRecordingSchedule>());
    }

    [Fact]
    public async Task ProcessSchedulesIntoSessionsAsync_creates_session_for_matching_series_program()
    {
        var schedule = MakeSchedule("Severance", isSeries: true, externalChannelId: "ch1");
        var program = new IptvProgramDto
        {
            Id = "prog-1",
            ChannelId = "ch1",
            Title = "Severance S02E01",
            StartTime = DateTime.UtcNow.AddHours(2),
            EndTime = DateTime.UtcNow.AddHours(3)
        };

        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule> { schedule });
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting { DvrPreRollSeconds = 60, DvrPostRollSeconds = 120 });
        _epg.GetProgramsForChannels(Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>> { ["ch1"] = new() { program } });
        _repo.SessionExistsForProgramAsync(schedule.Id, program.Id).Returns(false);

        await _manager.ProcessSchedulesIntoSessionsAsync(TestContext.Current.CancellationToken);

        await _repo.Received(1).CreateRecordingSessionAsync(Arg.Is<IptvRecordingSession>(s =>
            s.ScheduleId == schedule.Id &&
            s.Title == program.Title &&
            s.ExternalProgramId == program.Id &&
            s.StartTime == program.StartTime.AddSeconds(-60) &&
            s.EndTime == program.EndTime.AddSeconds(120)));
    }

    [Fact]
    public async Task ProcessSchedulesIntoSessionsAsync_skips_program_when_session_already_exists()
    {
        var schedule = MakeSchedule("Severance", isSeries: true, externalChannelId: "ch1");
        var program = new IptvProgramDto
        {
            Id = "prog-1",
            ChannelId = "ch1",
            Title = "Severance S02E01",
            StartTime = DateTime.UtcNow.AddHours(2),
            EndTime = DateTime.UtcNow.AddHours(3)
        };

        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule> { schedule });
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting());
        _epg.GetProgramsForChannels(Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>> { ["ch1"] = new() { program } });
        _repo.SessionExistsForProgramAsync(schedule.Id, program.Id).Returns(true);

        await _manager.ProcessSchedulesIntoSessionsAsync(TestContext.Current.CancellationToken);

        await _repo.DidNotReceive().CreateRecordingSessionAsync(Arg.Any<IptvRecordingSession>());
    }

    [Fact]
    public async Task ProcessSchedulesIntoSessionsAsync_matches_one_off_recording_by_program_id()
    {
        var schedule = MakeSchedule("Different Title", isSeries: false, externalChannelId: "ch1", programId: "prog-7");
        var program = new IptvProgramDto
        {
            Id = "prog-7",
            ChannelId = "ch1",
            Title = "Some Movie",
            StartTime = DateTime.UtcNow.AddHours(1),
            EndTime = DateTime.UtcNow.AddHours(3)
        };

        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule> { schedule });
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting());
        _epg.GetProgramsForChannels(Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>> { ["ch1"] = new() { program } });

        await _manager.ProcessSchedulesIntoSessionsAsync(TestContext.Current.CancellationToken);

        await _repo.Received(1).CreateRecordingSessionAsync(Arg.Any<IptvRecordingSession>());
    }

    [Fact]
    public async Task ProcessSchedulesIntoSessionsAsync_skips_series_program_in_past()
    {
        var schedule = MakeSchedule("Severance", isSeries: true, externalChannelId: "ch1");
        var pastProgram = new IptvProgramDto
        {
            Id = "prog-old",
            ChannelId = "ch1",
            Title = "Severance S01E01",
            StartTime = DateTime.UtcNow.AddHours(-2),
            EndTime = DateTime.UtcNow.AddHours(-1)
        };

        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule> { schedule });
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting());
        _epg.GetProgramsForChannels(Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>> { ["ch1"] = new() { pastProgram } });

        await _manager.ProcessSchedulesIntoSessionsAsync(TestContext.Current.CancellationToken);

        await _repo.DidNotReceive().CreateRecordingSessionAsync(Arg.Any<IptvRecordingSession>());
    }

    [Fact]
    public async Task ProcessSchedulesIntoSessionsAsync_drops_new_session_when_conflict_policy_is_drop_newest()
    {
        var playlistId = Guid.NewGuid();
        var schedule = MakeSchedule("Severance", isSeries: true, externalChannelId: "ch1", playlistId: playlistId);
        var program = new IptvProgramDto
        {
            Id = "prog-1",
            ChannelId = "ch1",
            Title = "Severance S02E01",
            StartTime = DateTime.UtcNow.AddHours(2),
            EndTime = DateTime.UtcNow.AddHours(3)
        };

        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule> { schedule });
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting { DvrConflictPolicy = DvrConflictPolicy.DropNewest });
        _epg.GetProgramsForChannels(Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>> { ["ch1"] = new() { program } });
        _repo.GetConnectionLimitAsync(playlistId).Returns(1);
        _repo.GetPendingSessionsOverlappingAsync(playlistId, Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new List<IptvRecordingSession>
            {
                new() { Id = Guid.NewGuid(), Title = "Existing", Status = IptvRecordingSessionStatus.Pending }
            });

        await _manager.ProcessSchedulesIntoSessionsAsync(TestContext.Current.CancellationToken);

        await _repo.DidNotReceive().CreateRecordingSessionAsync(Arg.Any<IptvRecordingSession>());
    }

    [Fact]
    public async Task ProcessSchedulesIntoSessionsAsync_drops_oldest_and_creates_new_when_drop_oldest_policy()
    {
        var playlistId = Guid.NewGuid();
        var schedule = MakeSchedule("Severance", isSeries: true, externalChannelId: "ch1", playlistId: playlistId);
        var program = new IptvProgramDto
        {
            Id = "prog-1",
            ChannelId = "ch1",
            Title = "Severance S02E01",
            StartTime = DateTime.UtcNow.AddHours(2),
            EndTime = DateTime.UtcNow.AddHours(3)
        };

        var oldestId = Guid.NewGuid();
        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule> { schedule });
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting { DvrConflictPolicy = DvrConflictPolicy.DropOldest });
        _epg.GetProgramsForChannels(Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>> { ["ch1"] = new() { program } });
        _repo.GetConnectionLimitAsync(playlistId).Returns(1);
        _repo.GetPendingSessionsOverlappingAsync(playlistId, Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new List<IptvRecordingSession>
            {
                new() { Id = oldestId, Title = "Older", StartTime = DateTime.UtcNow.AddHours(1), Status = IptvRecordingSessionStatus.Pending }
            });

        await _manager.ProcessSchedulesIntoSessionsAsync(TestContext.Current.CancellationToken);

        await _repo.Received(1).UpdateSessionStatusAsync(oldestId, IptvRecordingSessionStatus.Cancelled, Arg.Any<string?>(), Arg.Is<string?>(m => m != null && m.Contains("Severance S02E01")));
        await _repo.DidNotReceive().DeleteSessionAsync(oldestId);
        await _repo.Received(1).CreateRecordingSessionAsync(Arg.Any<IptvRecordingSession>());
    }

    [Fact]
    public async Task ProcessSchedulesIntoSessionsAsync_stops_rather_than_cancels_an_oldest_recording_already_running()
    {
        var playlistId = Guid.NewGuid();
        var schedule = MakeSchedule("Severance", isSeries: true, externalChannelId: "ch1", playlistId: playlistId);
        var program = new IptvProgramDto { Id = "prog-1", ChannelId = "ch1", Title = "Severance S02E01", StartTime = DateTime.UtcNow.AddMinutes(10), EndTime = DateTime.UtcNow.AddHours(1) };
        var runningId = Guid.NewGuid();
        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule> { schedule });
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting { DvrConflictPolicy = DvrConflictPolicy.DropOldest });
        _epg.GetProgramsForChannels(Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>> { ["ch1"] = new() { program } });
        _repo.GetConnectionLimitAsync(playlistId).Returns(1);
        _repo.GetPendingSessionsOverlappingAsync(playlistId, Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new List<IptvRecordingSession> { new() { Id = runningId, Title = "Older", StartTime = DateTime.UtcNow.AddMinutes(-20), Status = IptvRecordingSessionStatus.Recording } });

        await _manager.ProcessSchedulesIntoSessionsAsync(TestContext.Current.CancellationToken);

        await _recordings.Received(1).StopEarlyAsync(runningId);
        await _repo.DidNotReceive().UpdateSessionStatusAsync(runningId, Arg.Any<IptvRecordingSessionStatus>(), Arg.Any<string?>(), Arg.Any<string?>());
        await _repo.DidNotReceive().DeleteSessionAsync(runningId);
    }

    [Fact]
    public async Task EnforceRetentionPolicyAsync_noop_when_keep_max_episodes_is_zero()
    {
        var schedule = MakeSchedule("Doc", isSeries: true, externalChannelId: "ch1");
        schedule.KeepMaxEpisodes = 0;
        _repo.GetScheduleWithSessionsAsync(schedule.Id).Returns(schedule);

        await _manager.EnforceRetentionPolicyAsync(schedule.Id);

        await _repo.DidNotReceive().DeleteSessionAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task EnforceRetentionPolicyAsync_deletes_oldest_completed_when_count_exceeds_keep()
    {
        var schedule = MakeSchedule("Doc", isSeries: true, externalChannelId: "ch1");
        schedule.KeepMaxEpisodes = 2;
        var newest = new IptvRecordingSession { Id = Guid.NewGuid(), Title = "S2", StartTime = DateTime.UtcNow.AddDays(-1), Status = IptvRecordingSessionStatus.Completed, OutputFilePath = "/tmp/newest.mp4" };
        var middle = new IptvRecordingSession { Id = Guid.NewGuid(), Title = "S1", StartTime = DateTime.UtcNow.AddDays(-2), Status = IptvRecordingSessionStatus.Completed, OutputFilePath = "/tmp/middle.mp4" };
        var oldest = new IptvRecordingSession { Id = Guid.NewGuid(), Title = "S0", StartTime = DateTime.UtcNow.AddDays(-3), Status = IptvRecordingSessionStatus.Completed, OutputFilePath = "/tmp/oldest.mp4" };
        schedule.Sessions = new List<IptvRecordingSession> { middle, newest, oldest };
        _repo.GetScheduleWithSessionsAsync(schedule.Id).Returns(schedule);

        await _manager.EnforceRetentionPolicyAsync(schedule.Id);

        await _repo.Received(1).DeleteSessionAsync(oldest.Id);
        await _repo.DidNotReceive().DeleteSessionAsync(newest.Id);
        await _repo.DidNotReceive().DeleteSessionAsync(middle.Id);
    }

    [Fact]
    public async Task EnforceRetentionPolicyAsync_ignores_incomplete_sessions_for_count()
    {
        var schedule = MakeSchedule("Doc", isSeries: true, externalChannelId: "ch1");
        schedule.KeepMaxEpisodes = 1;
        var inProgress = new IptvRecordingSession { Id = Guid.NewGuid(), Status = IptvRecordingSessionStatus.Recording, OutputFilePath = "/tmp/x.mp4" };
        var completed = new IptvRecordingSession { Id = Guid.NewGuid(), StartTime = DateTime.UtcNow.AddDays(-1), Status = IptvRecordingSessionStatus.Completed, OutputFilePath = "/tmp/done.mp4" };
        schedule.Sessions = new List<IptvRecordingSession> { inProgress, completed };
        _repo.GetScheduleWithSessionsAsync(schedule.Id).Returns(schedule);

        await _manager.EnforceRetentionPolicyAsync(schedule.Id);

        await _repo.DidNotReceive().DeleteSessionAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task DeleteRecordingAsync_returns_silently_when_session_missing()
    {
        _repo.GetSessionByIdAsync(Arg.Any<Guid>()).Returns((IptvRecordingSession?)null);

        await _manager.DeleteRecordingAsync(Guid.NewGuid());

        await _repo.DidNotReceive().DeleteSessionAsync(Arg.Any<Guid>());
        await _repo.DidNotReceive().UpdateSessionStatusAsync(Arg.Any<Guid>(), Arg.Any<IptvRecordingSessionStatus>(), Arg.Any<string?>(), Arg.Any<string?>());
        await _notifier.DidNotReceive().NotifyDvrSessionsUpdatedAsync();
    }

    [Fact]
    public async Task DeleteRecordingAsync_cancels_pending_session_and_notifies()
    {
        var session = new IptvRecordingSession { Id = Guid.NewGuid(), Status = IptvRecordingSessionStatus.Pending };
        _repo.GetSessionByIdAsync(session.Id).Returns(session);

        await _manager.DeleteRecordingAsync(session.Id);

        await _repo.Received(1).UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Cancelled, Arg.Any<string?>(), Arg.Any<string?>());
        await _repo.DidNotReceive().DeleteSessionAsync(session.Id);
        await _notifier.Received(1).NotifyDvrSessionsUpdatedAsync();
    }

    [Fact]
    public async Task DeleteRecordingAsync_hard_deletes_completed_session()
    {
        var session = new IptvRecordingSession { Id = Guid.NewGuid(), Status = IptvRecordingSessionStatus.Completed };
        _repo.GetSessionByIdAsync(session.Id).Returns(session);

        await _manager.DeleteRecordingAsync(session.Id);

        await _repo.Received(1).DeleteSessionAsync(session.Id);
        await _notifier.Received(1).NotifyDvrSessionsUpdatedAsync();
    }

    [Fact]
    public async Task Deleting_a_recording_in_progress_stops_it_before_its_file_and_row_go()
    {
        var sessionId = Guid.NewGuid();
        var recording = new IptvRecordingSession { Id = sessionId, Status = IptvRecordingSessionStatus.Recording };
        var stopped = new IptvRecordingSession { Id = sessionId, Status = IptvRecordingSessionStatus.Completed };
        _repo.GetSessionByIdAsync(sessionId).Returns(recording, stopped);

        await _manager.DeleteRecordingAsync(sessionId);

        Received.InOrder(() =>
        {
            _recordings.StopEarlyAsync(sessionId);
            _repo.DeleteSessionAsync(sessionId);
        });
        await _notifier.Received(1).NotifyDvrSessionsUpdatedAsync();
    }

    [Theory]
    [InlineData(IptvRecordingSessionStatus.PostProcessing)]
    [InlineData(IptvRecordingSessionStatus.DetectingCommercials)]
    public async Task Deleting_a_recording_being_converted_stops_the_conversion_and_removes_both_files(IptvRecordingSessionStatus status)
    {
        var folder = Directory.CreateTempSubdirectory("vora-dvr-delete-");
        try
        {
            var original = Path.Combine(folder.FullName, "News_20261219_145840.ts");
            var converted = Path.Combine(folder.FullName, "News_20261219_145840.mp4");
            await File.WriteAllBytesAsync(original, [0x47], TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(converted, [0, 0, 0, 24], TestContext.Current.CancellationToken);
            var session = new IptvRecordingSession { Id = Guid.NewGuid(), Status = status, OutputFilePath = original };
            _repo.GetSessionByIdAsync(session.Id).Returns(session);

            await _manager.DeleteRecordingAsync(session.Id);

            Received.InOrder(() =>
            {
                _conversions.StopAsync(session.Id);
                _repo.DeleteSessionAsync(session.Id);
            });
            File.Exists(original).Should().BeFalse();
            File.Exists(converted).Should().BeFalse();
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Deleting_a_finished_recording_does_not_ask_to_stop_a_conversion()
    {
        var session = new IptvRecordingSession { Id = Guid.NewGuid(), Status = IptvRecordingSessionStatus.Completed };
        _repo.GetSessionByIdAsync(session.Id).Returns(session);

        await _manager.DeleteRecordingAsync(session.Id);

        await _conversions.DidNotReceive().StopAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task Stopping_a_recording_in_progress_stops_it_early_and_keeps_it()
    {
        var session = new IptvRecordingSession { Id = Guid.NewGuid(), Status = IptvRecordingSessionStatus.Recording };
        _repo.GetSessionByIdAsync(session.Id).Returns(session);

        await _manager.StopRecordingAsync(session.Id);

        await _recordings.Received(1).StopEarlyAsync(session.Id);
        await _repo.DidNotReceive().DeleteSessionAsync(Arg.Any<Guid>());
    }

    [Theory]
    [InlineData(IptvRecordingSessionStatus.Pending)]
    [InlineData(IptvRecordingSessionStatus.Completed)]
    [InlineData(IptvRecordingSessionStatus.Failed)]
    public async Task Stopping_a_recording_that_is_not_running_does_nothing(IptvRecordingSessionStatus status)
    {
        var session = new IptvRecordingSession { Id = Guid.NewGuid(), Status = status };
        _repo.GetSessionByIdAsync(session.Id).Returns(session);

        await _manager.StopRecordingAsync(session.Id);

        await _recordings.DidNotReceiveWithAnyArgs().StopEarlyAsync(default);
        await _repo.DidNotReceiveWithAnyArgs().UpdateSessionStatusAsync(default, default);
    }

    private static IptvRecordingSession SessionOf(IptvRecordingSessionStatus status, bool isSeries, int endsInMinutes)
    {
        var schedule = new IptvRecordingSchedule { Id = Guid.NewGuid(), Title = "Cold Pursuit", IsSeriesRecording = isSeries };
        return new IptvRecordingSession
        {
            Id = Guid.NewGuid(),
            ScheduleId = schedule.Id,
            Schedule = schedule,
            Title = "Cold Pursuit",
            Status = status,
            StartTime = DateTime.UtcNow.AddMinutes(endsInMinutes - 120),
            EndTime = DateTime.UtcNow.AddMinutes(endsInMinutes)
        };
    }

    [Theory]
    [InlineData(IptvRecordingSessionStatus.Completed)]
    [InlineData(IptvRecordingSessionStatus.Failed)]
    [InlineData(IptvRecordingSessionStatus.Cancelled)]
    [InlineData(IptvRecordingSessionStatus.Pending)]
    public async Task Deleting_a_single_episode_switches_its_schedule_off_so_it_is_not_recorded_again(IptvRecordingSessionStatus status)
    {
        var session = SessionOf(status, isSeries: false, endsInMinutes: 60);
        _repo.GetSessionByIdAsync(session.Id).Returns(session);

        await _manager.DeleteRecordingAsync(session.Id);

        await _repo.Received(1).DisableScheduleAsync(session.ScheduleId);
    }

    [Fact]
    public async Task Deleting_a_single_episode_whose_schedule_is_already_off_leaves_it_alone()
    {
        var session = SessionOf(IptvRecordingSessionStatus.Cancelled, isSeries: false, endsInMinutes: 60);
        session.Schedule.IsActive = false;
        _repo.GetSessionByIdAsync(session.Id).Returns(session);

        await _manager.DeleteRecordingAsync(session.Id);

        await _repo.DidNotReceive().DisableScheduleAsync(Arg.Any<Guid>());
        await _repo.Received(1).DeleteSessionAsync(session.Id);
    }

    [Theory]
    [InlineData(IptvRecordingSessionStatus.Completed)]
    [InlineData(IptvRecordingSessionStatus.Cancelled)]
    [InlineData(IptvRecordingSessionStatus.Failed)]
    public async Task Deleting_a_series_episode_still_to_air_keeps_it_out_of_sight_so_the_series_does_not_record_it_again(IptvRecordingSessionStatus status)
    {
        var session = SessionOf(status, isSeries: true, endsInMinutes: 60);
        _repo.GetSessionByIdAsync(session.Id).Returns(session);

        await _manager.DeleteRecordingAsync(session.Id);

        await _repo.Received(1).UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Dismissed, Arg.Any<string?>(), Arg.Any<string?>());
        await _repo.DidNotReceive().DeleteSessionAsync(Arg.Any<Guid>());
        await _repo.DidNotReceive().DisableScheduleAsync(Arg.Any<Guid>());
        await _notifier.Received(1).NotifyDvrSessionsUpdatedAsync();
    }

    [Fact]
    public async Task Deleting_a_series_episode_that_has_aired_removes_it()
    {
        var session = SessionOf(IptvRecordingSessionStatus.Completed, isSeries: true, endsInMinutes: -10);
        _repo.GetSessionByIdAsync(session.Id).Returns(session);

        await _manager.DeleteRecordingAsync(session.Id);

        await _repo.Received(1).DeleteSessionAsync(session.Id);
        await _repo.DidNotReceive().UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Dismissed, Arg.Any<string?>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task ScheduleRecordingAsync_keeps_the_schedule_already_recording_the_programme()
    {
        var channelId = ChannelForRecording();
        GuideLists(Program("now", "Cold Pursuit", -30, 90));
        var existing = new IptvRecordingSchedule { Id = Guid.NewGuid(), Title = "Cold Pursuit", ProgramId = "now", ChannelId = channelId };
        _repo.FindActiveScheduleAsync(_recordingProfile.Id, channelId, "Cold Pursuit", "now", false).Returns(existing);

        var schedule = await _manager.ScheduleRecordingAsync(_recordingProfile.Id, channelId, "Cold Pursuit", null, false);

        schedule.Should().BeSameAs(existing);
        await _repo.DidNotReceiveWithAnyArgs().CreateRecordingScheduleAsync(default!);
    }

    [Fact]
    public async Task ScheduleRecordingAsync_keeps_a_series_already_scheduled()
    {
        var channelId = ChannelForRecording();
        var existing = new IptvRecordingSchedule { Id = Guid.NewGuid(), Title = "Traitor", IsSeriesRecording = true, ChannelId = channelId };
        _repo.FindActiveScheduleAsync(_recordingProfile.Id, channelId, "Traitor", null, true).Returns(existing);

        var schedule = await _manager.ScheduleRecordingAsync(_recordingProfile.Id, channelId, "Traitor", null, true);

        schedule.Should().BeSameAs(existing);
        await _repo.DidNotReceiveWithAnyArgs().CreateRecordingScheduleAsync(default!);
    }

    [Fact]
    public async Task CancelSeriesAsync_disables_schedule_and_deletes_pending_sessions()
    {
        var scheduleId = Guid.NewGuid();
        var triggerSession = new IptvRecordingSession { Id = Guid.NewGuid(), ScheduleId = scheduleId, Status = IptvRecordingSessionStatus.Pending };
        var pendingA = new IptvRecordingSession { Id = Guid.NewGuid(), ScheduleId = scheduleId, Status = IptvRecordingSessionStatus.Pending };
        var pendingB = new IptvRecordingSession { Id = Guid.NewGuid(), ScheduleId = scheduleId, Status = IptvRecordingSessionStatus.Pending };
        var alreadyDone = new IptvRecordingSession { Id = Guid.NewGuid(), ScheduleId = scheduleId, Status = IptvRecordingSessionStatus.Completed };

        var schedule = new IptvRecordingSchedule
        {
            Id = scheduleId,
            Sessions = new List<IptvRecordingSession> { pendingA, pendingB, alreadyDone }
        };

        _repo.GetSessionByIdAsync(triggerSession.Id).Returns(triggerSession);
        _repo.GetScheduleWithSessionsAsync(scheduleId).Returns(schedule);

        await _manager.CancelSeriesAsync(triggerSession.Id);

        await _repo.Received(1).DisableScheduleAsync(scheduleId);
        await _repo.Received(1).DeleteSessionAsync(pendingA.Id);
        await _repo.Received(1).DeleteSessionAsync(pendingB.Id);
        await _repo.DidNotReceive().DeleteSessionAsync(alreadyDone.Id);
        await _notifier.Received(1).NotifyDvrSessionsUpdatedAsync();
    }

    private static IptvRecordingSchedule MakeSchedule(string title, bool isSeries, string externalChannelId, string? programId = null, Guid? playlistId = null)
    {
        var channel = new IptvChannel
        {
            Id = Guid.NewGuid(),
            ExternalChannelId = externalChannelId,
            Name = externalChannelId,
            StreamUrl = "http://example.com/stream.m3u8",
            PlaylistId = playlistId ?? Guid.NewGuid()
        };

        return new IptvRecordingSchedule
        {
            Id = Guid.NewGuid(),
            Title = title,
            IsSeriesRecording = isSeries,
            ProgramId = programId,
            ChannelId = channel.Id,
            Channel = channel,
            UserId = ScheduleAccountId,
            ProfileId = ScheduleProfileId
        };
    }

    [Fact]
    public async Task ScheduleRecordingAsync_refuses_the_main_profile_of_an_account_that_may_not_record()
    {
        var profile = MakeProfile(isAdmin: true);
        _repo.GetUserProfileAsync(profile.Id).Returns(profile);
        _repo.GetUserWithQuotaAsync(profile.UserId).Returns(RecordingAccount(profile.UserId, canRecord: false));

        var act = async () => await _manager.ScheduleRecordingAsync(profile.Id, Guid.NewGuid(), "Title", null, false);

        await act.Should().ThrowAsync<UnauthorizedAccessException>().WithMessage("*does not have DVR permissions*");
    }

    [Fact]
    public async Task ScheduleRecordingAsync_refuses_a_programme_rated_beyond_the_profile()
    {
        var profile = MakeProfile(canRecord: true);
        profile.AllowedTvRatings = ["TV-Y", "TV-PG"];
        _repo.GetUserProfileAsync(profile.Id).Returns(profile);
        var channelId = Guid.NewGuid();
        AllowChannel(profile, channelId, Guid.NewGuid(), accountAllowsPlaylist: true);
        var late = Program("late", "Late Show", 60, 120);
        late.ContentRating = "TV-MA";
        GuideLists(late);

        var act = async () => await _manager.ScheduleRecordingAsync(profile.Id, channelId, "Late Show", "late", false);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        await _repo.DidNotReceive().CreateRecordingScheduleAsync(Arg.Any<IptvRecordingSchedule>());
    }

    [Fact]
    public async Task ProcessSchedulesIntoSessionsAsync_records_nothing_for_an_account_that_lost_the_dvr()
    {
        var schedule = MakeSchedule("Severance", isSeries: true, externalChannelId: "ch1");
        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule> { schedule });
        _repo.GetUserWithQuotaAsync(ScheduleAccountId).Returns(RecordingAccount(ScheduleAccountId, canRecord: false));
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting());
        GuideLists(Program("prog-1", "Severance S02E01", 60, 120));

        await _manager.ProcessSchedulesIntoSessionsAsync(TestContext.Current.CancellationToken);

        await _repo.DidNotReceive().CreateRecordingSessionAsync(Arg.Any<IptvRecordingSession>());
    }

    [Fact]
    public async Task ProcessSchedulesIntoSessionsAsync_skips_episodes_rated_beyond_the_profile()
    {
        var schedule = MakeSchedule("Severance", isSeries: true, externalChannelId: "ch1");
        _repo.GetAllActiveSchedulesAsync().Returns(new List<IptvRecordingSchedule> { schedule });
        _repo.GetUserProfileAsync(ScheduleProfileId).Returns(new UserProfile { Id = ScheduleProfileId, Name = "p", UserId = ScheduleAccountId, IsAdmin = true, AllowedTvRatings = ["TV-PG"] });
        _settingsRepo.GetSettingsAsync().Returns(new ServerSetting());
        var allowed = Program("prog-1", "Severance S02E01", 60, 120);
        allowed.ContentRating = "TV-PG";
        var ratedOut = Program("prog-2", "Severance S02E02", 180, 240);
        ratedOut.ContentRating = "TV-MA";
        GuideLists(allowed, ratedOut);

        await _manager.ProcessSchedulesIntoSessionsAsync(TestContext.Current.CancellationToken);

        await _repo.Received(1).CreateRecordingSessionAsync(Arg.Is<IptvRecordingSession>(s => s.ExternalProgramId == "prog-1"));
        await _repo.DidNotReceive().CreateRecordingSessionAsync(Arg.Is<IptvRecordingSession>(s => s.ExternalProgramId == "prog-2"));
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, true, false, false)]
    public async Task GetPermissionsAsync_needs_the_account_and_the_profile_to_allow_recording(bool accountMayRecord, bool profileMayRecord, bool mainProfile, bool expected)
    {
        var profile = MakeProfile(isAdmin: mainProfile, canRecord: profileMayRecord);
        _repo.GetUserProfileAsync(profile.Id).Returns(profile);
        _repo.GetUserWithQuotaAsync(profile.UserId).Returns(RecordingAccount(profile.UserId, accountMayRecord));

        var permissions = await _manager.GetPermissionsAsync(profile.Id);

        permissions.CanRecord.Should().Be(expected);
    }
}
