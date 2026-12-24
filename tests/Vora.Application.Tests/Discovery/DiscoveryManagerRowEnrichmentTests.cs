using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Discovery;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Discovery;

public class DiscoveryManagerRowEnrichmentTests
{
    private readonly IDiscoveryRepository _discoveryRepo = Substitute.For<IDiscoveryRepository>();
    private readonly IMediaRepository _mediaRepo = Substitute.For<IMediaRepository>();
    private readonly IRequestRepository _requestRepo = Substitute.For<IRequestRepository>();
    private readonly IDiscoveryProvider _provider = Substitute.For<IDiscoveryProvider>();

    private DiscoveryManager BuildManager()
    {
        _provider.Id.Returns("tmdb");
        _discoveryRepo.GetRowConfigsAsync().Returns(new List<DiscoveryRowConfig>
        {
            new() { Id = Guid.NewGuid(), ProviderId = "tmdb", RowId = "trending", Name = "Trending", OrderIndex = 0, IsEnabled = true }
        });
        return new DiscoveryManager(
            new[] { _provider },
            Array.Empty<IDiscoveryTheaterProvider>(),
            _discoveryRepo,
            _mediaRepo,
            _requestRepo,
            NullLogger<DiscoveryManager>.Instance);
    }

    private static readonly Guid MatrixLocalId = Guid.NewGuid();

    [Fact]
    public async Task GetRowItemsAsync_flags_items_that_already_exist_in_library()
    {
        _provider.GetRowItemsAsync("trending", 1, Arg.Any<CancellationToken>()).Returns(new List<DiscoveryItemDto>
        {
            new() { ExternalId = "603", ProviderId = "tmdb", Title = "The Matrix", Type = "Movie" },
            new() { ExternalId = "604", ProviderId = "tmdb", Title = "The Matrix Reloaded", Type = "Movie" }
        });
        _mediaRepo.GetLocalIdsByExternalIdsAsync(Arg.Any<IEnumerable<string>>(), "Movie", Arg.Any<MediaAccessFilter?>())
            .Returns(new Dictionary<string, Guid> { ["603"] = MatrixLocalId });
        _requestRepo.GetRequestsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>())
            .Returns(new Dictionary<string, MediaRequest>());

        var manager = BuildManager();
        var result = (await manager.GetRowItemsAsync("tmdb", "trending", cancellationToken: TestContext.Current.CancellationToken)).ToList();

        result.Should().HaveCount(2);

        var owned = result.Single(r => r.ExternalId == "603");
        owned.InLibrary.Should().BeTrue();
        // Carried so a client can open the local copy rather than the provider page.
        owned.MediaItemId.Should().Be(MatrixLocalId);

        var unowned = result.Single(r => r.ExternalId == "604");
        unowned.InLibrary.Should().BeFalse();
        unowned.MediaItemId.Should().BeNull();
    }

    [Fact]
    public async Task GetRowItemsAsync_attaches_request_status_when_request_exists()
    {
        _provider.GetRowItemsAsync("trending", 1, Arg.Any<CancellationToken>()).Returns(new List<DiscoveryItemDto>
        {
            new() { ExternalId = "603", ProviderId = "tmdb", Title = "The Matrix", Type = "Movie" }
        });
        _mediaRepo.GetLocalIdsByExternalIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>(), Arg.Any<MediaAccessFilter?>())
            .Returns(new Dictionary<string, Guid>());
        _requestRepo.GetRequestsAsync(Arg.Any<IEnumerable<string>>(), "Movie")
            .Returns(new Dictionary<string, MediaRequest>
            {
                ["603"] = new MediaRequest
                {
                    Id = Guid.NewGuid(),
                    ExternalId = "603",
                    ProviderId = "tmdb",
                    Type = "Movie",
                    Title = "The Matrix",
                    Status = RequestStatus.Approved
                }
            });

        var manager = BuildManager();
        var result = (await manager.GetRowItemsAsync("tmdb", "trending", cancellationToken: TestContext.Current.CancellationToken)).ToList();

        result.Should().ContainSingle().Which.RequestStatus.Should().Be(RequestStatus.Approved);
    }

    [Fact]
    public async Task GetRowItemsAsync_leaves_request_status_null_when_no_request_exists()
    {
        _provider.GetRowItemsAsync("trending", 1, Arg.Any<CancellationToken>()).Returns(new List<DiscoveryItemDto>
        {
            new() { ExternalId = "999", ProviderId = "tmdb", Title = "Unrequested", Type = "Movie" }
        });
        _mediaRepo.GetLocalIdsByExternalIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>(), Arg.Any<MediaAccessFilter?>())
            .Returns(new Dictionary<string, Guid>());
        _requestRepo.GetRequestsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>())
            .Returns(new Dictionary<string, MediaRequest>());

        var manager = BuildManager();
        var result = (await manager.GetRowItemsAsync("tmdb", "trending", cancellationToken: TestContext.Current.CancellationToken)).ToList();

        result.Should().ContainSingle().Which.RequestStatus.Should().BeNull();
    }

    private static MediaRequest RequestFor(string externalId, RequestStatus status) =>
        new() { Id = Guid.NewGuid(), ExternalId = externalId, ProviderId = "tmdb", Type = "Movie", Title = externalId, Status = status };

    [Fact]
    public async Task A_viewer_who_cannot_request_sees_no_request_marks()
    {
        _provider.GetRowItemsAsync("trending", 1, Arg.Any<CancellationToken>()).Returns(new List<DiscoveryItemDto>
        {
            new() { ExternalId = "603", ProviderId = "tmdb", Title = "The Matrix", Type = "Movie" }
        });
        _mediaRepo.GetLocalIdsByExternalIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>(), Arg.Any<MediaAccessFilter?>())
            .Returns(new Dictionary<string, Guid>());
        _requestRepo.GetRequestsAsync(Arg.Any<IEnumerable<string>>(), "Movie")
            .Returns(new Dictionary<string, MediaRequest> { ["603"] = RequestFor("603", RequestStatus.Pending) });

        var result = (await BuildManager().GetRowItemsAsync("tmdb", "trending", 1, TestContext.Current.CancellationToken,
            new MediaViewer(MediaAccessFilter.Everything, CanRequest: false))).ToList();

        result.Should().ContainSingle().Which.RequestStatus.Should().BeNull();
        await _requestRepo.DidNotReceive().GetRequestsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>());
    }

    [Fact]
    public async Task A_title_only_in_a_library_the_viewer_cannot_open_shows_neither_play_nor_available()
    {
        var viewer = new MediaViewer(new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = new List<Guid> { Guid.NewGuid() } }, true);
        _provider.GetRowItemsAsync("trending", 1, Arg.Any<CancellationToken>()).Returns(new List<DiscoveryItemDto>
        {
            new() { ExternalId = "603", ProviderId = "tmdb", Title = "The Matrix", Type = "Movie" },
            new() { ExternalId = "604", ProviderId = "tmdb", Title = "The Matrix Reloaded", Type = "Movie" }
        });
        _mediaRepo.GetLocalIdsByExternalIdsAsync(Arg.Any<IEnumerable<string>>(), "Movie", viewer.Access)
            .Returns(new Dictionary<string, Guid> { ["604"] = MatrixLocalId });
        _requestRepo.GetRequestsAsync(Arg.Any<IEnumerable<string>>(), "Movie")
            .Returns(new Dictionary<string, MediaRequest>
            {
                ["603"] = RequestFor("603", RequestStatus.Available),
                ["604"] = RequestFor("604", RequestStatus.Available)
            });

        var result = (await BuildManager().GetRowItemsAsync("tmdb", "trending", 1, TestContext.Current.CancellationToken, viewer)).ToList();

        var elsewhere = result.Single(r => r.ExternalId == "603");
        elsewhere.InLibrary.Should().BeFalse();
        elsewhere.MediaItemId.Should().BeNull();
        elsewhere.RequestStatus.Should().BeNull();
        var reachable = result.Single(r => r.ExternalId == "604");
        reachable.InLibrary.Should().BeTrue();
        reachable.RequestStatus.Should().Be(RequestStatus.Available);
    }
}
