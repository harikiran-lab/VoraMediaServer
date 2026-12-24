using System.Linq.Expressions;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Domain.Entities.Library;

namespace Vora.Application.Tests.Media;

public sealed class DeletedExtrasManagerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-deleted-extras-").FullName;
    private readonly Guid _libraryId = Guid.NewGuid();
    private readonly Guid _movieId = Guid.NewGuid();
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly ILibraryRepository _libraries = Substitute.For<ILibraryRepository>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();

    public DeletedExtrasManagerTests()
    {
        _libraries.GetProjectedByIdAsync(_libraryId, Arg.Any<Expression<Func<MediaLibrary, List<string>>>>()).Returns([_root]);
        _media.RemoveExtraPartsAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns([_movieId]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string PathOf(params string[] parts) => Path.Combine([_root, .. parts]);

    private string Write(params string[] parts)
    {
        var path = PathOf(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? _root);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private LocalExtraFile Extra(string path) => new(Guid.NewGuid(), path);

    private void Holds(params LocalExtraFile[] files) =>
        _media.GetLocalExtraFilesAsync(_libraryId, Arg.Any<Guid?>()).Returns(files.ToList());

    private Task<int> RemoveAsync(Func<string, bool>? canOpen = null, Func<string, IReadOnlyCollection<string>?>? listFolder = null) =>
        new DeletedExtrasManager(_media, _libraries, _notifier, NullLogger<DeletedExtrasManager>.Instance)
            .RemoveDeletedExtrasAsync(_libraryId, null, canOpen ?? LibraryFolders.CanOpen, listFolder ?? DeletedExtraFiles.ListFolder, DeletedExtraFiles.PathComparer, TestContext.Current.CancellationToken);

    private Task RemovedAsync(params LocalExtraFile[] files) =>
        _media.Received(1).RemoveExtraPartsAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.OrderBy(id => id).SequenceEqual(files.Select(f => f.PartId).OrderBy(id => id))));

    [Fact]
    public async Task A_trailer_deleted_from_its_movie_folder_is_removed_and_its_movie_told()
    {
        Write("Heat (1995)", "Heat (1995).mkv");
        var trailer = Extra(PathOf("Heat (1995)", "Heat (1995)-trailer.mp4"));
        var kept = Extra(Write("Heat (1995)", "Heat (1995)-featurette.mp4"));
        Holds(trailer, kept);

        var removed = await RemoveAsync();

        removed.Should().Be(1);
        await RemovedAsync(trailer);
        await _notifier.Received(1).NotifyMediaItemUpdatedAsync(_movieId);
    }

    [Fact]
    public async Task An_extra_whose_file_is_still_there_stays()
    {
        Holds(Extra(Write("Heat (1995)", "Heat (1995)-trailer.mp4")));

        var removed = await RemoveAsync();

        removed.Should().Be(0);
        await _media.DidNotReceive().RemoveExtraPartsAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _notifier.DidNotReceiveWithAnyArgs().NotifyMediaItemUpdatedAsync(default);
    }

    [Fact]
    public async Task Nothing_is_removed_from_a_library_folder_that_cannot_be_opened()
    {
        Holds(Extra(PathOf("Heat (1995)", "Heat (1995)-trailer.mp4")), Extra(PathOf("Gone (2020)", "Trailers", "Teaser.mp4")));

        var removed = await RemoveAsync(canOpen: _ => false);

        removed.Should().Be(0);
        await _media.DidNotReceive().RemoveExtraPartsAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task The_extras_of_a_deleted_trailers_folder_are_removed()
    {
        Write("Heat (1995)", "Heat (1995).mkv");
        var teaser = Extra(PathOf("Heat (1995)", "Trailers", "Teaser.mp4"));
        var trailer = Extra(PathOf("Heat (1995)", "Trailers", "Trailer.mp4"));
        Holds(teaser, trailer);

        var removed = await RemoveAsync();

        removed.Should().Be(2);
        await RemovedAsync(teaser, trailer);
    }

    [Fact]
    public async Task The_extras_of_a_deleted_movie_folder_are_removed()
    {
        var trailer = Extra(PathOf("Gone (2020)", "Trailers", "Trailer.mp4"));
        Holds(trailer);

        var removed = await RemoveAsync();

        removed.Should().Be(1);
        await RemovedAsync(trailer);
    }

    [Fact]
    public async Task A_folder_that_is_there_but_cannot_be_listed_keeps_its_extras()
    {
        Write("Heat (1995)", "Trailers", "Teaser.mp4");
        var trailersFolder = PathOf("Heat (1995)", "Trailers");
        Holds(Extra(PathOf("Heat (1995)", "Trailers", "Trailer.mp4")));

        var removed = await RemoveAsync(listFolder: folder =>
            DeletedExtraFiles.PathComparer.Equals(folder, trailersFolder) ? null : DeletedExtraFiles.ListFolder(folder));

        removed.Should().Be(0);
        await _media.DidNotReceive().RemoveExtraPartsAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task An_extra_outside_the_librarys_folders_is_left_to_the_folder_cleanup()
    {
        Holds(Extra(Path.Combine(Path.GetTempPath(), "vora-elsewhere-" + Guid.NewGuid().ToString("N"), "Trailer.mp4")));

        var removed = await RemoveAsync();

        removed.Should().Be(0);
        await _media.DidNotReceive().RemoveExtraPartsAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public void A_folder_given_with_forward_slashes_matches_the_library_folder()
    {
        var root = _root.Replace('\\', '/');
        var gone = new LocalExtraFile(Guid.NewGuid(), root + "/Heat (1995)/Heat (1995)-trailer.mp4");
        Write("Heat (1995)", "Heat (1995).mkv");

        var found = DeletedExtraFiles.Find([gone], [root], LibraryFolders.CanOpen, DeletedExtraFiles.ListFolder, DeletedExtraFiles.PathComparer);

        found.Should().Equal(gone.PartId);
    }
}
