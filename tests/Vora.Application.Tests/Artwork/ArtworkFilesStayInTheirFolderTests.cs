using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Actors;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Collections;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Net;
using Vora.Application.Settings;
using Vora.Application.Subtitles;
using Vora.Application.Tasks;
using Vora.Application.Thumbnails;
using Vora.Domain.Entities.Collections;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Artwork;

public sealed class ArtworkFilesStayInTheirFolderTests : IDisposable
{
    private const string Prefix = "/api/artwork/custom/";
    private const string OutsideName = "outside_overlay_1.jpg";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-artwork-folder-" + Guid.NewGuid().ToString("N"));
    private readonly IMediaArtworkRepository _mediaArtwork = Substitute.For<IMediaArtworkRepository>();
    private readonly ICollectionRepository _collections = Substitute.For<ICollectionRepository>();
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();

    public ArtworkFilesStayInTheirFolderTests()
    {
        Directory.CreateDirectory(Folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Folder => Path.Combine(_root, "custom_artwork");

    private IOptions<StoragePathsOptions> Paths => Options.Create(new StoragePathsOptions { CustomArtwork = Folder });

    private static string Write(string path)
    {
        File.WriteAllBytes(path, [1]);
        return path;
    }

    private string Outside() => Write(Path.Combine(_root, OutsideName));

    public static TheoryData<string> NamesThatClimbOut => new()
    {
        @"..\" + OutsideName,
        @"..\..\" + OutsideName,
        "..",
        @"C:\" + OutsideName
    };

    private ArtworkService MediaArtworkService() => new(
        _mediaArtwork,
        _media,
        Array.Empty<IArtworkProvider>(),
        Paths,
        Substitute.For<ISafeImageDownloader>(),
        Substitute.For<ILocalMediaReader>(),
        NullLogger<ArtworkService>.Instance);

    private CollectionArtworkService CollectionArtworkService() => new(
        _collections,
        Paths,
        Array.Empty<IArtworkProvider>(),
        Array.Empty<IMetadataProvider>(),
        Substitute.For<ISafeImageDownloader>(),
        NullLogger<CollectionArtworkService>.Instance);

    private MediaManager MediaManager() => new(
        _media,
        Substitute.For<IClientNotifier>(),
        Substitute.For<ITaskQueueManager>(),
        Substitute.For<ISystemSettingsRepository>(),
        Array.Empty<ILocalMediaScannerProvider>(),
        Paths,
        Substitute.For<IVideoThumbnailStorageService>(),
        Substitute.For<IArtworkThumbnailService>(),
        Substitute.For<ISubtitlePreExtractionManager>(),
        NullLogger<MediaManager>.Instance);

    private MetadataMappingService Mapper()
    {
        var pluginSettings = Substitute.For<IPluginSettingsProvider>();
        pluginSettings.GetMetadataLanguageAsync().Returns("eng");
        return new MetadataMappingService(_media, _mediaArtwork, Substitute.For<IActorRepository>(), _collections,
            Substitute.For<IReferenceRepository>(), new ReferenceWriteGate(), Paths, pluginSettings, []);
    }

    private MediaArtwork UploadedMediaArtwork(string name)
    {
        var artwork = new MediaArtwork { IsUserUploaded = true, Url = Prefix + name, Kind = ArtworkKind.Poster };
        _mediaArtwork.GetArtworkByIdAsync(artwork.Id).Returns(artwork);
        return artwork;
    }

    private CollectionArtwork UploadedCollectionArtwork(string name)
    {
        var artwork = new CollectionArtwork { IsUserUploaded = true, Url = Prefix + name, Kind = ArtworkKind.Poster };
        _collections.GetCollectionArtworkByIdAsync(artwork.Id).Returns(artwork);
        return artwork;
    }

    [Theory]
    [MemberData(nameof(NamesThatClimbOut))]
    public async Task Deleting_media_artwork_whose_address_climbs_out_deletes_nothing_outside_the_folder(string name)
    {
        var outside = Outside();
        var artwork = UploadedMediaArtwork(name);

        await MediaArtworkService().DeleteAsync(artwork.Id);

        File.Exists(outside).Should().BeTrue();
        await _mediaArtwork.Received(1).DeleteMediaArtworkAsync(artwork.Id);
    }

    [Fact]
    public async Task Deleting_media_artwork_still_deletes_its_file()
    {
        var file = Write(Path.Combine(Folder, "media_1_poster_a.jpg"));
        var artwork = UploadedMediaArtwork("media_1_poster_a.jpg");

        await MediaArtworkService().DeleteAsync(artwork.Id);

        File.Exists(file).Should().BeFalse();
        await _mediaArtwork.Received(1).DeleteMediaArtworkAsync(artwork.Id);
    }

    [Theory]
    [MemberData(nameof(NamesThatClimbOut))]
    public async Task Deleting_collection_artwork_whose_address_climbs_out_deletes_nothing_outside_the_folder(string name)
    {
        var outside = Outside();
        var artwork = UploadedCollectionArtwork(name);

        await CollectionArtworkService().DeleteAsync(artwork.Id);

        File.Exists(outside).Should().BeTrue();
        await _collections.Received(1).DeleteCollectionArtworkAsync(artwork.Id);
    }

    [Fact]
    public async Task Deleting_collection_artwork_still_deletes_its_file()
    {
        var file = Write(Path.Combine(Folder, "coll_1_poster_a.png"));
        var artwork = UploadedCollectionArtwork("coll_1_poster_a.png");

        await CollectionArtworkService().DeleteAsync(artwork.Id);

        File.Exists(file).Should().BeFalse();
        await _collections.Received(1).DeleteCollectionArtworkAsync(artwork.Id);
    }

    [Theory]
    [MemberData(nameof(NamesThatClimbOut))]
    public async Task Deleting_a_title_removes_its_own_overlay_and_nothing_outside_the_folder(string name)
    {
        var outside = Outside();
        var ownOverlay = Write(Path.Combine(Folder, "own_overlay_2.jpg"));
        var episode = new Episode { Id = Guid.NewGuid(), Title = "Pilot", PosterUrl = Prefix + "x_overlay_/" + name, BackgroundUrl = Prefix + "own_overlay_2.jpg" };
        _media.GetForBasicUpdateAsync(episode.Id).Returns(episode);

        await MediaManager().DeleteMediaAsync(episode.Id);

        File.Exists(outside).Should().BeTrue();
        File.Exists(ownOverlay).Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(NamesThatClimbOut))]
    public async Task New_provider_artwork_removes_the_old_overlay_and_nothing_outside_the_folder(string name)
    {
        var outside = Outside();
        var ownOverlay = Write(Path.Combine(Folder, "own_overlay_3.jpg"));
        var climbing = new Movie { Title = "Alien", PosterUrl = Prefix + "x_overlay_/" + name, OriginalPosterUrl = "https://image.tmdb.org/t/p/original/old.jpg" };
        var own = new Movie { Title = "Aliens", PosterUrl = Prefix + "own_overlay_3.jpg", OriginalPosterUrl = "https://image.tmdb.org/t/p/original/old.jpg" };
        List<MediaArtwork> NewPoster() => [new() { Kind = ArtworkKind.Poster, Url = "https://image.tmdb.org/t/p/original/new.jpg", VoteAverage = 5 }];

        await Mapper().ApplyArtworkAsync(climbing, NewPoster(), forceOverride: false);
        await Mapper().ApplyArtworkAsync(own, NewPoster(), forceOverride: false);

        File.Exists(outside).Should().BeTrue();
        File.Exists(ownOverlay).Should().BeFalse();
        climbing.PosterUrl.Should().Be("https://image.tmdb.org/t/p/original/new.jpg");
    }
}
