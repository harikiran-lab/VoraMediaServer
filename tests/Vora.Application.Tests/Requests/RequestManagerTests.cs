using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Application.Requests.Approval;
using Vora.Application.Requests.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Requests;

public class RequestManagerTests
{
    private readonly IRequestRepository _requests;
    private readonly IMediaRepository _media;
    private readonly IUserRepository _users;
    private readonly IRequestNotificationService _notifier;
    private readonly IClientNotifier _clients;
    private readonly IServiceProvider _services;
    private readonly ServerSetting _serverSettings = new();
    private readonly RequestManager _manager;

    public RequestManagerTests()
    {
        _requests = Substitute.For<IRequestRepository>();
        _media = Substitute.For<IMediaRepository>();
        _users = Substitute.For<IUserRepository>();
        _notifier = Substitute.For<IRequestNotificationService>();
        _clients = Substitute.For<IClientNotifier>();
        _services = Substitute.For<IServiceProvider>();

        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(_ => _serverSettings);
        var approval = new RequestApprovalManager(settings, _users, _requests, _services, NullLogger<RequestApprovalManager>.Instance);

        _manager = new RequestManager(_requests, _media, _users, _notifier, _clients, NullLogger<RequestManager>.Instance, _services, approval);
    }

    private static UserProfile NewProfile(Guid userId) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Tester",
        UserId = userId
    };

    private static User NewUser(bool canRequest = true, bool autoApprove = false) => new()
    {
        Email = "tester@example.com",
        DisplayName = "Tester",
        CanRequestMedia = canRequest,
        RequestApproval = autoApprove ? AccountRequestApproval.Automatic : AccountRequestApproval.ServerDefault
    };

    private static RequestServerVM NewServer(string mediaType, bool enabled = true) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Radarr",
        ProviderId = "radarr",
        MediaType = mediaType,
        Hostname = "localhost",
        Port = 7878,
        IsEnabled = enabled
    };

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_skips_if_media_already_in_library()
    {
        _media.MediaExistsByExternalIdAsync("603", "Movie").Returns(true);

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "The Matrix", "Movie", "poster.jpg", Guid.NewGuid(), null);

        await _requests.DidNotReceive().AddRequestAsync(Arg.Any<MediaRequest>());
        await _requests.DidNotReceive().UpdateRequestAsync(Arg.Any<MediaRequest>());
    }

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_skips_if_profile_missing()
    {
        var profileId = Guid.NewGuid();
        _media.MediaExistsByExternalIdAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _users.GetProfileByIdAsync(profileId).Returns((UserProfile?)null);

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "x", "Movie", "p", profileId, null);

        await _requests.DidNotReceive().AddRequestAsync(Arg.Any<MediaRequest>());
    }

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_skips_if_user_cannot_request()
    {
        var userId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var profile = NewProfile(userId); profile.Id = profileId;
        var user = NewUser(canRequest: false);

        _media.MediaExistsByExternalIdAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(user);

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "x", "Movie", "p", profileId, null);

        await _requests.DidNotReceive().AddRequestAsync(Arg.Any<MediaRequest>());
    }

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_skips_if_no_enabled_server_matches_type()
    {
        var userId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var profile = NewProfile(userId); profile.Id = profileId;
        var user = NewUser();

        _media.MediaExistsByExternalIdAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(user);
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM>
        {
            NewServer("TvShow", enabled: true),
            NewServer("Movie", enabled: false)
        });

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "Matrix", "Movie", "p", profileId, null);

        await _requests.DidNotReceive().AddRequestAsync(Arg.Any<MediaRequest>());
    }

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_adds_requester_to_existing_request()
    {
        var userId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var profile = NewProfile(userId); profile.Id = profileId;
        var user = NewUser();
        var existing = new MediaRequest { ExternalId = "603", Type = "Movie", Status = RequestStatus.Pending };

        _media.MediaExistsByExternalIdAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(user);
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { NewServer("Movie") });
        _requests.GetRequestAsync("603", "Movie").Returns(existing);

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "Matrix", "Movie", "p", profileId, null);

        existing.Requesters.Should().ContainSingle(r => r.ProfileId == profileId);
        await _requests.Received(1).UpdateRequestAsync(existing);
        await _requests.DidNotReceive().AddRequestAsync(Arg.Any<MediaRequest>());
    }

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_does_not_duplicate_requester_when_already_present()
    {
        var userId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var profile = NewProfile(userId); profile.Id = profileId;
        var user = NewUser();
        var existing = new MediaRequest
        {
            ExternalId = "603",
            Type = "Movie",
            Status = RequestStatus.Pending,
            Requesters = { new MediaRequestUser { ProfileId = profileId } }
        };

        _media.MediaExistsByExternalIdAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(user);
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { NewServer("Movie") });
        _requests.GetRequestAsync("603", "Movie").Returns(existing);

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "Matrix", "Movie", "p", profileId, null);

        existing.Requesters.Should().HaveCount(1);
        await _requests.DidNotReceive().UpdateRequestAsync(Arg.Any<MediaRequest>());
    }

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_creates_new_request_when_none_exists()
    {
        var userId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var profile = NewProfile(userId); profile.Id = profileId;
        var user = NewUser();

        _media.MediaExistsByExternalIdAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(user);
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { NewServer("Movie") });
        _requests.GetRequestAsync("603", "Movie").Returns((MediaRequest?)null);

        var expectedRelease = new DateOnly(2025, 12, 25);
        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "Matrix", "Movie", "poster.jpg", profileId, expectedRelease);

        await _requests.Received(1).AddRequestAsync(Arg.Is<MediaRequest>(r =>
            r.ExternalId == "603" &&
            r.ProviderId == "tmdb" &&
            r.Title == "Matrix" &&
            r.Type == "Movie" &&
            r.PosterUrl == "poster.jpg" &&
            r.Status == RequestStatus.Pending &&
            r.ExpectedReleaseDate == expectedRelease &&
            r.Requesters.Any(u => u.ProfileId == profileId)));
    }

    private void GivenAWatchlistedMovieNobodyHasRequested(Guid profileId)
    {
        var userId = Guid.NewGuid();
        var profile = NewProfile(userId); profile.Id = profileId;
        _media.MediaExistsByExternalIdAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(NewUser());
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { NewServer("Movie") });
        _requests.GetRequestAsync("603", "Movie").Returns((MediaRequest?)null);
    }

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_tells_the_admins_when_it_creates_a_request()
    {
        var profileId = Guid.NewGuid();
        GivenAWatchlistedMovieNobodyHasRequested(profileId);

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "Matrix", "Movie", "poster.jpg", profileId, null);

        await _clients.Received(1).NotifyRequestQueueChangedAsync();
    }

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_does_not_tell_the_admins_when_it_only_adds_a_requester()
    {
        var userId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var profile = NewProfile(userId); profile.Id = profileId;
        _media.MediaExistsByExternalIdAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _users.GetProfileByIdAsync(profileId).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(NewUser());
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { NewServer("Movie") });
        _requests.GetRequestAsync("603", "Movie").Returns(new MediaRequest { ExternalId = "603", Type = "Movie", Status = RequestStatus.Pending });

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "Matrix", "Movie", "p", profileId, null);

        await _clients.DidNotReceive().NotifyRequestQueueChangedAsync();
    }

    [Fact]
    public async Task ProcessWatchlistAdditionAsync_still_creates_the_request_when_the_admins_cannot_be_told()
    {
        var profileId = Guid.NewGuid();
        GivenAWatchlistedMovieNobodyHasRequested(profileId);
        _clients.NotifyRequestQueueChangedAsync().Returns(Task.FromException(new InvalidOperationException("hub down")));

        var act = () => _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "Matrix", "Movie", "poster.jpg", profileId, null);

        await act.Should().NotThrowAsync();
        await _requests.Received(1).AddRequestAsync(Arg.Any<MediaRequest>());
    }

    [Fact]
    public async Task DeleteRequestAsync_deletes_it_and_tells_the_admins()
    {
        var id = Guid.NewGuid();

        await _manager.DeleteRequestAsync(id);

        await _requests.Received(1).DeleteRequestAsync(id);
        await _clients.Received(1).NotifyRequestQueueChangedAsync();
    }

    [Fact]
    public async Task GetPendingCountAsync_is_what_the_repository_counts()
    {
        _requests.GetPendingCountAsync().Returns(9);

        (await _manager.GetPendingCountAsync()).Should().Be(9);
    }

    private (IRequestProvider Provider, MediaRequest Request) GivenAPendingMovieRequestAndARadarr(bool radarrAccepts)
    {
        var plugin = Substitute.For<IVoraPlugin, IRequestProvider>();
        plugin.Id.Returns("radarr");
        var provider = (IRequestProvider)plugin;
        provider.SupportedMediaTypes.Returns(new[] { "Movie" });
        provider.SubmitRequestAsync(default!, default!, default!, default, default, default!, default!, default!, default)
            .ReturnsForAnyArgs(radarrAccepts);
        _services.GetService(typeof(IEnumerable<IVoraPlugin>)).Returns((IEnumerable<IVoraPlugin>)new[] { plugin });

        var request = new MediaRequest { Id = Guid.NewGuid(), ExternalId = "603", Type = "Movie", Title = "Matrix", Status = RequestStatus.Pending };
        _requests.GetRequestByIdAsync(request.Id).Returns(request);
        _requests.GetServerAsync(Arg.Any<Guid?>(), "Movie").Returns(NewServer("Movie"));
        return (provider, request);
    }

    [Fact]
    public async Task ApproveRequestAsync_tells_the_admins_once_the_provider_has_taken_it()
    {
        var (_, request) = GivenAPendingMovieRequestAndARadarr(radarrAccepts: true);

        (await _manager.ApproveRequestAsync(request.Id, cancellationToken: TestContext.Current.CancellationToken)).Should().BeTrue();

        request.Status.Should().Be(RequestStatus.Processing);
        await _clients.Received(1).NotifyRequestQueueChangedAsync();
    }

    [Fact]
    public async Task ApproveRequestAsync_tells_nobody_when_the_provider_refuses_it()
    {
        var (_, request) = GivenAPendingMovieRequestAndARadarr(radarrAccepts: false);

        (await _manager.ApproveRequestAsync(request.Id, cancellationToken: TestContext.Current.CancellationToken)).Should().BeFalse();

        request.Status.Should().Be(RequestStatus.Pending);
        await _clients.DidNotReceive().NotifyRequestQueueChangedAsync();
    }

    [Fact]
    public async Task ResolveRequestAsync_ignores_empty_external_id()
    {
        await _manager.ResolveRequestAsync("", "Movie");
        await _manager.ResolveRequestAsync("   ", "Movie");

        await _requests.DidNotReceive().GetRequestAsync(Arg.Any<string>(), Arg.Any<string>());
        await _notifier.DidNotReceiveWithAnyArgs().NotifyRequestAvailableAsync(default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ResolveRequestAsync_does_nothing_when_request_missing()
    {
        _requests.GetRequestAsync("603", "Movie").Returns((MediaRequest?)null);

        await _manager.ResolveRequestAsync("603", "Movie");

        await _requests.DidNotReceive().UpdateRequestAsync(Arg.Any<MediaRequest>());
        await _notifier.DidNotReceiveWithAnyArgs().NotifyRequestAvailableAsync(default!, default, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(RequestStatus.Pending)]
    [InlineData(RequestStatus.Approved)]
    [InlineData(RequestStatus.Processing)]
    public async Task ResolveRequestAsync_makes_any_open_request_available_and_tells_its_requesters(RequestStatus startingStatus)
    {
        var request = new MediaRequest { ExternalId = "603", Type = "Movie", Status = startingStatus };
        _requests.GetRequestAsync("603", "Movie").Returns(request);

        await _manager.ResolveRequestAsync("603", "Movie");

        request.Status.Should().Be(RequestStatus.Available);
        await _requests.Received(1).UpdateRequestAsync(request);
        await _notifier.Received(1).NotifyRequestAvailableAsync(request, null, Arg.Any<CancellationToken>());
        await _clients.Received(1).NotifyRequestQueueChangedAsync();
    }

    [Theory]
    [InlineData(RequestStatus.Denied)]
    [InlineData(RequestStatus.Available)]
    public async Task ResolveRequestAsync_leaves_a_closed_request_alone(RequestStatus startingStatus)
    {
        var request = new MediaRequest { ExternalId = "603", Type = "Movie", Status = startingStatus };
        _requests.GetRequestAsync("603", "Movie").Returns(request);

        await _manager.ResolveRequestAsync("603", "Movie");

        request.Status.Should().Be(startingStatus);
        await _requests.DidNotReceive().UpdateRequestAsync(Arg.Any<MediaRequest>());
        await _notifier.DidNotReceiveWithAnyArgs().NotifyRequestAvailableAsync(default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ResolveRequestAsync_transitions_processing_to_available_and_notifies()
    {
        var mediaItemId = Guid.NewGuid();
        var request = new MediaRequest { ExternalId = "603", Type = "Movie", Status = RequestStatus.Processing };
        _requests.GetRequestAsync("603", "Movie").Returns(request);

        await _manager.ResolveRequestAsync("603", "Movie", mediaItemId);

        request.Status.Should().Be(RequestStatus.Available);
        request.UpdatedAt.Should().NotBeNull();
        await _requests.Received(1).UpdateRequestAsync(request);
        await _notifier.Received(1).NotifyRequestAvailableAsync(request, mediaItemId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApproveRequestAsync_marks_a_title_already_in_the_library_available_without_sending_it()
    {
        var (provider, request) = GivenAPendingMovieRequestAndARadarr(radarrAccepts: true);
        _media.MediaExistsByExternalIdAsync("603", "Movie").Returns(true);

        (await _manager.ApproveRequestAsync(request.Id, cancellationToken: TestContext.Current.CancellationToken)).Should().BeTrue();

        request.Status.Should().Be(RequestStatus.Available);
        await provider.DidNotReceiveWithAnyArgs().SubmitRequestAsync(default!, default!, default!, default, default, default!, default!, default!, TestContext.Current.CancellationToken);
        await _notifier.Received(1).NotifyRequestAvailableAsync(request, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_new_request_for_a_title_radarr_already_has_is_marked_as_sent()
    {
        var userId = Guid.NewGuid();
        var profile = NewProfile(userId);
        var server = NewServer("Movie");
        var (provider, _) = GivenAPendingMovieRequestAndARadarr(radarrAccepts: true);
        provider.HasTitleAsync("603", server.Hostname, server.Port, server.UseSsl, server.UrlBase, server.ApiKey, Arg.Any<CancellationToken>()).Returns(true);
        _users.GetProfileByIdAsync(profile.Id).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(NewUser());
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { server });
        _requests.GetRequestAsync("603", "Movie").Returns((MediaRequest?)null);
        MediaRequest? added = null;
        await _requests.AddRequestAsync(Arg.Do<MediaRequest>(r => added = r));

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "Matrix", "Movie", "p", profile.Id, null);

        added.Should().NotBeNull();
        (added?.Status).Should().Be(RequestStatus.Processing);
        (added?.AssignedServerId).Should().Be(server.Id);
        await provider.DidNotReceiveWithAnyArgs().SubmitRequestAsync(default!, default!, default!, default, default, default!, default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_new_request_radarr_does_not_have_waits_for_approval()
    {
        var userId = Guid.NewGuid();
        var profile = NewProfile(userId);
        GivenAPendingMovieRequestAndARadarr(radarrAccepts: true);
        _users.GetProfileByIdAsync(profile.Id).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(NewUser());
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { NewServer("Movie") });
        _requests.GetRequestAsync("603", "Movie").Returns((MediaRequest?)null);
        MediaRequest? added = null;
        await _requests.AddRequestAsync(Arg.Do<MediaRequest>(r => added = r));

        await _manager.ProcessWatchlistAdditionAsync("603", "tmdb", "Matrix", "Movie", "p", profile.Id, null);

        (added?.Status).Should().Be(RequestStatus.Pending);
        await _requests.DidNotReceive().UpdateRequestAsync(Arg.Any<MediaRequest>());
    }

    [Fact]
    public async Task Reconciling_marks_requests_already_in_the_library_available_and_sends_no_email()
    {
        var inLibrary = new MediaRequest { ExternalId = "238", Type = "Movie", Title = "The Godfather", Status = RequestStatus.Processing };
        var waiting = new MediaRequest { ExternalId = "999", Type = "Movie", Title = "Not here", Status = RequestStatus.Processing };
        _requests.GetOpenRequestsAsync().Returns(new List<MediaRequest> { inLibrary, waiting });
        _media.MediaExistsByExternalIdAsync("238", "Movie").Returns(true);

        (await _manager.ReconcileOpenRequestsAsync(TestContext.Current.CancellationToken)).Should().Be(1);

        inLibrary.Status.Should().Be(RequestStatus.Available);
        waiting.Status.Should().Be(RequestStatus.Processing);
        await _notifier.DidNotReceiveWithAnyArgs().NotifyRequestAvailableAsync(default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Reconciling_marks_a_pending_request_radarr_already_has_as_sent()
    {
        var server = NewServer("Movie");
        var (provider, request) = GivenAPendingMovieRequestAndARadarr(radarrAccepts: true);
        provider.HasTitleAsync("603", server.Hostname, server.Port, server.UseSsl, server.UrlBase, server.ApiKey, Arg.Any<CancellationToken>()).Returns(true);
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { server });
        _requests.GetOpenRequestsAsync().Returns(new List<MediaRequest> { request });

        (await _manager.ReconcileOpenRequestsAsync(TestContext.Current.CancellationToken)).Should().Be(1);

        request.Status.Should().Be(RequestStatus.Processing);
        request.AssignedServerId.Should().Be(server.Id);
    }

    [Fact]
    public async Task Reconciling_carries_on_when_a_request_server_cannot_be_reached()
    {
        var (provider, request) = GivenAPendingMovieRequestAndARadarr(radarrAccepts: true);
        provider.HasTitleAsync(default!, default!, default, default, default!, default!, TestContext.Current.CancellationToken).ReturnsForAnyArgs<bool>(_ => throw new HttpRequestException("down"));
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { NewServer("Movie") });
        _requests.GetOpenRequestsAsync().Returns(new List<MediaRequest> { request });

        (await _manager.ReconcileOpenRequestsAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        request.Status.Should().Be(RequestStatus.Pending);
    }

    [Fact]
    public async Task GetRequestStatusAsync_returns_the_status_when_a_request_is_found()
    {
        _requests.GetRequestAsync("603", "Movie")
            .Returns(new MediaRequest { ExternalId = "603", Type = "Movie", Status = RequestStatus.Processing });

        var result = await _manager.GetRequestStatusAsync("603", "Movie");

        result.Should().Be(RequestStatus.Processing);
    }

    [Fact]
    public async Task GetRequestStatusAsync_returns_null_when_request_missing()
    {
        _requests.GetRequestAsync(Arg.Any<string>(), Arg.Any<string>()).Returns((MediaRequest?)null);

        var result = await _manager.GetRequestStatusAsync("missing", "Movie");

        result.Should().BeNull();
    }

    private static readonly MediaAccessFilter OneLibrary = new() { HasAllLibraryAccess = false, AllowedLibraryIds = new List<Guid> { Guid.NewGuid() } };

    [Fact]
    public async Task A_viewer_who_cannot_request_is_told_of_no_request()
    {
        _requests.GetRequestAsync("603", "Movie")
            .Returns(new MediaRequest { ExternalId = "603", Type = "Movie", Status = RequestStatus.Processing });

        var result = await _manager.GetRequestStatusAsync("603", "Movie", new MediaViewer(MediaAccessFilter.Everything, CanRequest: false));

        result.Should().BeNull();
    }

    [Fact]
    public async Task An_available_title_in_a_library_the_viewer_cannot_open_is_not_available_to_them()
    {
        _requests.GetRequestAsync("603", "Movie")
            .Returns(new MediaRequest { ExternalId = "603", Type = "Movie", Status = RequestStatus.Available });
        _media.GetExistingExternalIdsAsync(Arg.Any<IEnumerable<string>>(), "Movie", OneLibrary).Returns(new HashSet<string>());

        (await _manager.GetRequestStatusAsync("603", "Movie", new MediaViewer(OneLibrary, true))).Should().BeNull();

        _media.GetExistingExternalIdsAsync(Arg.Any<IEnumerable<string>>(), "Movie", OneLibrary).Returns(new HashSet<string> { "603" });
        (await _manager.GetRequestStatusAsync("603", "Movie", new MediaViewer(OneLibrary, true))).Should().Be(RequestStatus.Available);
    }

    [Theory]
    [InlineData(true, RequestApprovalMode.Manual, true)]
    [InlineData(false, RequestApprovalMode.Manual, false)]
    [InlineData(true, RequestApprovalMode.Disabled, false)]
    public async Task An_account_can_request_when_its_switch_is_on_and_requests_are_not_turned_off(bool canRequestMedia, RequestApprovalMode mode, bool expected)
    {
        var user = NewUser(canRequestMedia);
        _users.GetUserByIdAsync(user.Id).Returns(user);
        _serverSettings.RequestApprovalMode = mode;

        (await _manager.CanRequestAsync(user.Id)).Should().Be(expected);
        (await _manager.CanRequestAsync(Guid.NewGuid())).Should().BeFalse();
    }

    private (UserProfile Profile, IDiscoveryProvider Tmdb, IRequestProvider Sonarr) GivenAWatchlistedShow(string externalId, SeriesFactsDto? facts, User? user = null)
    {
        var userId = Guid.NewGuid();
        var profile = NewProfile(userId);
        _media.MediaExistsByExternalIdAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _users.GetProfileByIdAsync(profile.Id).Returns(profile);
        _users.GetUserByIdAsync(userId).Returns(user ?? NewUser());
        var server = NewServer("TvShow");
        server.ProviderId = "sonarr";
        server.IsDefault = true;
        _requests.GetAllServersAsync().Returns(new List<RequestServerVM> { server });
        _requests.GetServerAsync(Arg.Any<Guid?>(), "TvShow").Returns(server);
        _requests.GetRequestAsync(externalId, "TvShow").Returns((MediaRequest?)null);

        var discovery = Substitute.For<IVoraPlugin, IDiscoveryProvider>();
        discovery.Id.Returns("tmdb_discovery");
        var tmdb = (IDiscoveryProvider)discovery;
        tmdb.GetSeriesFactsAsync(externalId, Arg.Any<CancellationToken>()).Returns(facts);

        var request = Substitute.For<IVoraPlugin, IRequestProvider>();
        request.Id.Returns("sonarr");
        var sonarr = (IRequestProvider)request;
        sonarr.SupportedMediaTypes.Returns(new[] { "TvShow" });
        sonarr.SubmitRequestAsync(default!, default!, default!, default, default, default!, default!, default!, default).ReturnsForAnyArgs(true);
        _services.GetService(typeof(IEnumerable<IVoraPlugin>)).Returns((IEnumerable<IVoraPlugin>)new[] { discovery, request });
        return (profile, tmdb, sonarr);
    }

    private static readonly int[] FriendsSeasons = [24, 24, 25, 23, 23, 23, 23, 23, 23, 17];

    private static SeriesFactsDto ShowOf(string type, int[] genreIds, params int[] episodesPerSeason) => new()
    {
        SeriesType = type,
        Status = "Ended",
        Genres = genreIds.Select(id => new SeriesGenreDto { Id = id, Name = id.ToString() }).ToList(),
        NumberOfSeasons = episodesPerSeason.Length,
        NumberOfEpisodes = episodesPerSeason.Sum(),
        Seasons = episodesPerSeason.Select((count, i) => new SeriesSeasonDto { SeasonNumber = i + 1, EpisodeCount = count }).ToList()
    };

    [Fact]
    public async Task A_conditional_request_within_the_rules_is_sent_at_once()
    {
        _serverSettings.RequestApprovalMode = RequestApprovalMode.Conditional;
        var (profile, _, sonarr) = GivenAWatchlistedShow("87108", ShowOf("Miniseries", [18], 5));
        MediaRequest? added = null;
        await _requests.AddRequestAsync(Arg.Do<MediaRequest>(r => added = r));
        _requests.GetRequestByIdAsync(Arg.Any<Guid>()).Returns(_ => added);

        var outcome = await _manager.ProcessWatchlistAdditionAsync("87108", "tmdb_discovery", "Chernobyl", "TvShow", "p", profile.Id, null);

        outcome.Should().BeEquivalentTo(new WatchlistRequestVM { RequestStatus = RequestStatus.Processing, AutoApproved = true });
        (added?.AutoApproved).Should().BeTrue();
        (added?.MissingEpisodes).Should().Be(5);
        await sonarr.ReceivedWithAnyArgs(1).SubmitRequestAsync(default!, default!, default!, default, default, default!, default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_conditional_request_that_breaks_a_rule_waits_with_its_reasons()
    {
        _serverSettings.RequestApprovalMode = RequestApprovalMode.Conditional;
        var (profile, _, sonarr) = GivenAWatchlistedShow("1668", ShowOf("Scripted", [35], FriendsSeasons));
        MediaRequest? added = null;
        await _requests.AddRequestAsync(Arg.Do<MediaRequest>(r => added = r));

        var outcome = await _manager.ProcessWatchlistAdditionAsync("1668", "tmdb_discovery", "Friends", "TvShow", "p", profile.Id, null);

        outcome.Should().BeEquivalentTo(new WatchlistRequestVM { RequestStatus = RequestStatus.Pending, AutoApproved = false });
        (added?.ApprovalReasons).Should().Equal(RequestApprovalReasons.EpisodeLimitExceeded);
        (added?.ApprovalNotes).Should().ContainSingle().Which.Should().Contain("228");
        (added?.MissingEpisodes).Should().Be(228);
        (added?.MissingSeasons).Should().Be(10);
        await sonarr.DidNotReceiveWithAnyArgs().SubmitRequestAsync(default!, default!, default!, default, default, default!, default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_account_on_manual_waits_even_when_the_server_is_conditional()
    {
        _serverSettings.RequestApprovalMode = RequestApprovalMode.Conditional;
        var user = NewUser();
        user.RequestApproval = AccountRequestApproval.Manual;
        var (profile, tmdb, _) = GivenAWatchlistedShow("87108", ShowOf("Miniseries", [18], 5), user);
        MediaRequest? added = null;
        await _requests.AddRequestAsync(Arg.Do<MediaRequest>(r => added = r));

        var outcome = await _manager.ProcessWatchlistAdditionAsync("87108", "tmdb_discovery", "Chernobyl", "TvShow", "p", profile.Id, null);

        (outcome?.AutoApproved).Should().BeFalse();
        (added?.ApprovalReasons).Should().Equal(RequestApprovalReasons.ManualApprovalMode);
        (added?.MissingEpisodes).Should().Be(5);
        await tmdb.Received(1).GetSeriesFactsAsync("87108", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_account_with_its_own_rules_is_judged_by_them()
    {
        _serverSettings.RequestApprovalMode = RequestApprovalMode.Conditional;
        var user = NewUser();
        user.RequestApprovalRules = new RequestApprovalRules { MaxMissingEpisodes = new ApprovalLimit(true, 3) }.ToJson();
        var (profile, _, _) = GivenAWatchlistedShow("87108", ShowOf("Miniseries", [18], 5), user);
        MediaRequest? added = null;
        await _requests.AddRequestAsync(Arg.Do<MediaRequest>(r => added = r));

        await _manager.ProcessWatchlistAdditionAsync("87108", "tmdb_discovery", "Chernobyl", "TvShow", "p", profile.Id, null);

        (added?.ApprovalReasons).Should().Equal(RequestApprovalReasons.EpisodeLimitExceeded);
    }

    [Fact]
    public async Task Episodes_sonarr_already_has_are_not_counted_as_missing()
    {
        _serverSettings.RequestApprovalMode = RequestApprovalMode.Conditional;
        var (profile, _, sonarr) = GivenAWatchlistedShow("1668", ShowOf("Scripted", [35], FriendsSeasons));
        sonarr.GetSeasonHoldingsAsync("1668", Arg.Any<string>(), Arg.Any<int>(), Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(FriendsSeasons.Take(9).Select((episodes, i) => new SeasonHoldingDto { SeasonNumber = i + 1, DownloadedEpisodes = episodes }).ToList());
        MediaRequest? added = null;
        await _requests.AddRequestAsync(Arg.Do<MediaRequest>(r => added = r));

        await _manager.ProcessWatchlistAdditionAsync("1668", "tmdb_discovery", "Friends", "TvShow", "p", profile.Id, null);

        (added?.MissingEpisodes).Should().Be(17);
        (added?.MissingSeasons).Should().Be(1);
        (added?.AutoApproved).Should().BeTrue();
    }

    [Fact]
    public async Task Requests_switched_off_on_the_server_only_add_to_the_watchlist()
    {
        _serverSettings.RequestApprovalMode = RequestApprovalMode.Disabled;
        var (profile, _, _) = GivenAWatchlistedShow("87108", ShowOf("Miniseries", [18], 5));

        var outcome = await _manager.ProcessWatchlistAdditionAsync("87108", "tmdb_discovery", "Chernobyl", "TvShow", "p", profile.Id, null);

        outcome.Should().BeNull();
        await _requests.DidNotReceive().AddRequestAsync(Arg.Any<MediaRequest>());
    }

    [Fact]
    public async Task A_held_request_is_sent_when_someone_whose_request_would_pass_asks_for_it_too()
    {
        _serverSettings.RequestApprovalMode = RequestApprovalMode.Manual;
        var user = NewUser(autoApprove: true);
        var (profile, _, sonarr) = GivenAWatchlistedShow("87108", ShowOf("Miniseries", [18], 5), user);
        var existing = new MediaRequest { Id = Guid.NewGuid(), ExternalId = "87108", Type = "TvShow", Title = "Chernobyl", ProviderId = "tmdb_discovery", ApprovalReasons = [RequestApprovalReasons.ManualApprovalMode] };
        _requests.GetRequestAsync("87108", "TvShow").Returns(existing);
        _requests.GetRequestByIdAsync(existing.Id).Returns(existing);

        var outcome = await _manager.ProcessWatchlistAdditionAsync("87108", "tmdb_discovery", "Chernobyl", "TvShow", "p", profile.Id, null);

        outcome.Should().BeEquivalentTo(new WatchlistRequestVM { RequestStatus = RequestStatus.Processing, AutoApproved = true });
        existing.AutoApproved.Should().BeTrue();
        existing.ApprovalReasons.Should().BeEmpty();
        existing.Requesters.Should().ContainSingle(r => r.ProfileId == profile.Id);
        await sonarr.ReceivedWithAnyArgs(1).SubmitRequestAsync(default!, default!, default!, default, default, default!, default!, default!, TestContext.Current.CancellationToken);
    }
}
