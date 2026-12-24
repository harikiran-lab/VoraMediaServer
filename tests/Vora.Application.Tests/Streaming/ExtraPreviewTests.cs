using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Analysis.Results;
using Vora.Application.Devices;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Streaming;

public class ExtraPreviewTests
{
    private const string DeviceId = "web-1";

    private readonly IStreamRepository _repository = Substitute.For<IStreamRepository>();
    private readonly IBestPathDecisionManager _decisions = Substitute.For<IBestPathDecisionManager>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IMediaAnalyzerService _analyzer = Substitute.For<IMediaAnalyzerService>();
    private readonly Guid _mediaId = Guid.NewGuid();
    private readonly Guid _extraId = Guid.NewGuid();
    private readonly ClientDevice _device = new() { DeviceId = DeviceId, LastIpAddress = "192.168.1.20", Location = ClientAddress.LocalNetwork };

    public ExtraPreviewTests()
    {
        var stream = new MediaStreamInfoDto { Id = _extraId, Parts = [new MediaPartStreamInfoDto { Id = Guid.NewGuid(), FilePath = ExtraFiles.OnDisk, Resolution = "1080p" }] };
        _repository.GetClientDeviceAsync(DeviceId).Returns(_device);
        _repository.CreateSessionAsync(Arg.Any<StreamSession>()).Returns(call => call.Arg<StreamSession>());
        _repository.GetNowPlayingSessionsAsync(Arg.Any<DateTime>()).Returns([]);
        _repository.GetMediaExtraAsync(_extraId).Returns(new MediaExtra { Id = _extraId, MediaItemId = _mediaId });
        _repository.GetExtraStreamInfoAsync(_extraId).Returns(stream);
        _settings.GetSettingsAsync().Returns(new ServerSetting());
        Decide(StreamStrategy.DirectPlay);
    }

    private void Decide(StreamStrategy strategy) =>
        _decisions.DetermineBestPathAsync(default!, default!, default, default!).ReturnsForAnyArgs(new StreamDecisionDto { Strategy = strategy });

    private StreamManager Manager() => new(
        _repository,
        _decisions,
        _settings,
        Substitute.For<IStreamingTokenSigner>(),
        _notifier,
        Substitute.For<ITranscodeService>(),
        Options.Create(new StoragePathsOptions()),
        Substitute.For<IClientLocationResolver>(),
        _analyzer,
        Substitute.For<IHardwareCapabilityService>(),
        Substitute.For<IWatchlistManager>());

    [Fact]
    public async Task A_preview_leaves_the_devices_other_streams_playing()
    {
        var started = await Manager().StartExtraPreviewAsync(_extraId, DeviceId, Guid.NewGuid(), Guid.NewGuid());

        started.Should().NotBeNull();
        started!.Session.ExtraId.Should().Be(_extraId);
        started.Session.MediaItemId.Should().Be(_mediaId);
        await _repository.DidNotReceive().EndActiveSessionsForDeviceAsync(Arg.Any<Guid>());
        await _repository.Received(1).EndActiveExtraSessionsForDeviceAsync(_device.Id);
    }

    [Fact]
    public async Task A_preview_that_would_need_a_transcode_starts_nothing()
    {
        Decide(StreamStrategy.Transcode);

        var started = await Manager().StartExtraPreviewAsync(_extraId, DeviceId, Guid.NewGuid(), Guid.NewGuid());

        started.Should().BeNull();
        await _repository.DidNotReceive().CreateSessionAsync(Arg.Any<StreamSession>());
        await _repository.DidNotReceive().EndActiveSessionsForDeviceAsync(Arg.Any<Guid>());
        await _repository.DidNotReceive().EndActiveExtraSessionsForDeviceAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_preview_copied_into_hls_plays()
    {
        Decide(StreamStrategy.Remux);

        var started = await Manager().StartExtraPreviewAsync(_extraId, DeviceId, Guid.NewGuid(), Guid.NewGuid());

        started.Should().NotBeNull();
        started!.Session.Strategy.Should().Be("Remux");
    }

    [Fact]
    public async Task An_extra_opened_in_the_player_ends_the_devices_other_streams_and_may_transcode()
    {
        Decide(StreamStrategy.Transcode);

        var started = await Manager().StartExtraSessionAsync(_extraId, DeviceId, Guid.NewGuid(), Guid.NewGuid(), 0);

        started.Session.Strategy.Should().Be("Transcode");
        await _repository.Received(1).EndActiveSessionsForDeviceAsync(_device.Id);
    }

    [Fact]
    public async Task Stopping_an_extra_forgets_it_rather_than_keeping_it_as_a_play()
    {
        var session = new StreamSession { MediaItemId = _mediaId, ExtraId = _extraId, UserProfileId = Guid.NewGuid() };
        _repository.GetSessionAsync(session.Id).Returns(session);

        await Manager().StopSessionAsync(session.Id);

        await _repository.Received(1).DeleteSessionAsync(session.Id);
        await _repository.DidNotReceive().UpdateSessionAsync(Arg.Any<StreamSession>());
        await _notifier.DidNotReceive().NotifyUserMediaStateUpdatedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task Stopping_a_title_keeps_it_as_a_play()
    {
        var profileId = Guid.NewGuid();
        var session = new StreamSession { MediaItemId = _mediaId, UserProfileId = profileId };
        _repository.GetSessionAsync(session.Id).Returns(session);

        await Manager().StopSessionAsync(session.Id);

        session.EndedAt.Should().NotBeNull();
        await _repository.Received(1).UpdateSessionAsync(session);
        await _repository.DidNotReceive().DeleteSessionAsync(Arg.Any<Guid>());
        await _notifier.Received(1).NotifyUserMediaStateUpdatedAsync(profileId);
    }

    [Fact]
    public async Task Now_playing_leaves_out_extras()
    {
        var movie = new NowPlayingSessionDto { SessionId = Guid.NewGuid(), Title = "Arrival" };
        var trailer = new NowPlayingSessionDto { SessionId = Guid.NewGuid(), Title = "Arrival", IsExtra = true };
        _repository.GetNowPlayingSessionsAsync(Arg.Any<DateTime>()).Returns([movie, trailer]);

        var playing = await Manager().GetNowPlayingSessionsAsync();

        playing.Select(s => s.SessionId).Should().Equal(movie.SessionId);
    }

    [Fact]
    public async Task An_extra_whose_file_was_deleted_is_not_found_and_starts_nothing()
    {
        var gone = new MediaPartStreamInfoDto { Id = Guid.NewGuid(), FilePath = Path.Combine(Path.GetTempPath(), "vora-gone-" + Guid.NewGuid().ToString("N"), "trailer.mp4") };
        _repository.GetExtraStreamInfoAsync(_extraId).Returns(_ => new MediaStreamInfoDto { Id = _extraId, Parts = [gone] });

        var preview = () => Manager().StartExtraPreviewAsync(_extraId, DeviceId, Guid.NewGuid(), Guid.NewGuid());
        var opened = () => Manager().StartExtraSessionAsync(_extraId, DeviceId, Guid.NewGuid(), Guid.NewGuid(), 0);

        await preview.Should().ThrowAsync<InvalidOperationException>().WithMessage("Extra not found.");
        await opened.Should().ThrowAsync<InvalidOperationException>().WithMessage("Extra not found.");
        await _repository.DidNotReceive().CreateSessionAsync(Arg.Any<StreamSession>());
        await _repository.DidNotReceive().EndActiveSessionsForDeviceAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task An_extra_plays_the_file_it_still_has_when_another_was_deleted()
    {
        var kept = new MediaPartStreamInfoDto { Id = Guid.NewGuid(), FilePath = ExtraFiles.OnDisk };
        var gone = new MediaPartStreamInfoDto { Id = Guid.NewGuid(), FilePath = Path.Combine(Path.GetTempPath(), "vora-gone-" + Guid.NewGuid().ToString("N"), "trailer.mp4") };
        _repository.GetExtraStreamInfoAsync(_extraId).Returns(new MediaStreamInfoDto { Id = _extraId, Parts = [gone, kept] });

        var started = await Manager().StartExtraPreviewAsync(_extraId, DeviceId, Guid.NewGuid(), Guid.NewGuid());

        started.Should().NotBeNull();
        var judged = _decisions.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(IBestPathDecisionManager.DetermineBestPathAsync)).GetArguments()[1];
        judged.Should().BeOfType<MediaStreamInfoDto>().Which.Parts.Select(p => p.Id).Should().Equal(kept.Id);
    }

    [Fact]
    public async Task A_trailer_scanned_before_marks_were_stored_is_read_once_and_judged_by_its_mark()
    {
        var track = new TrackStreamInfoDto { Id = Guid.NewGuid(), StreamIndex = 0, Codec = "hevc", Width = 1920, Height = 1080 };
        var part = new MediaPartStreamInfoDto { Id = Guid.NewGuid(), FilePath = ExtraFiles.OnDisk, Container = "mp4", VideoTracks = [track] };
        _repository.GetExtraStreamInfoAsync(_extraId).Returns(new MediaStreamInfoDto { Id = _extraId, Parts = [part] });
        _analyzer.ReadVideoStreamsAsync(part.FilePath, Arg.Any<CancellationToken>()).Returns([new VideoStreamFacts(0, 1920, 1080, 23.976, null, CodecTag: "hev1")]);
        Decide(StreamStrategy.Remux);

        var started = await Manager().StartExtraPreviewAsync(_extraId, DeviceId, Guid.NewGuid(), Guid.NewGuid());

        started.Should().NotBeNull();
        await _repository.Received(1).SaveVideoTrackGeometryAsync(Arg.Is<IReadOnlyCollection<VideoTrackGeometry>>(updates => updates.Single().TrackId == track.Id && updates.Single().CodecTag == "hev1"));
        var judged = _decisions.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(IBestPathDecisionManager.DetermineBestPathAsync)).GetArguments()[1];
        judged.Should().BeOfType<MediaStreamInfoDto>().Which.Parts[0].VideoTracks[0].CodecTag.Should().Be("hev1");
    }
}
