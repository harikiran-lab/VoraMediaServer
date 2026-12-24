using Vora.Application.Media;

namespace Vora.Application.Tests.Media;

public class MusicFolderTreeTests
{
    private static MusicFolderFile File(string path) => new(Guid.NewGuid(), path);

    [Fact]
    public void A_folder_lists_its_subfolders_and_its_own_songs_in_natural_order()
    {
        var files = new[] { "/music/Rock/CD 10/1.mp3", "/music/Rock/CD 2/1.mp3", "/music/Rock/10.mp3", "/music/Rock/2.mp3", "/music/Rockabilly/1.mp3" }
            .Select(File).ToList();

        var listing = MusicFolderTree.List(["/music"], "Rock", files);

        listing.Folders.Select(f => (f.Name, f.Path)).Should().Equal(("CD 2", "Rock/CD 2"), ("CD 10", "Rock/CD 10"));
        listing.TrackIds.Should().Equal(files[3].TrackId, files[2].TrackId);
        listing.AllTrackIds.Should().Equal(files[3].TrackId, files[2].TrackId, files[1].TrackId, files[0].TrackId);
    }

    [Fact]
    public void Several_library_folders_read_as_one_tree()
    {
        var files = new[] { "/a/Rock/1.mp3", "/b/Rock/2.mp3", "/elsewhere/3.mp3" }.Select(File).ToList();

        var listing = MusicFolderTree.List(["/a/", "/b"], "", files);

        listing.Folders.Should().ContainSingle().Which.TrackIds.Should().Equal(files[0].TrackId, files[1].TrackId);
        listing.AllTrackIds.Should().HaveCount(2, "a file outside the library's folders has no place in it");
    }

    [Fact]
    public void A_file_under_a_nested_library_folder_belongs_to_the_nearest_one()
    {
        var files = new List<MusicFolderFile> { File("/music/Rock/Album/1.mp3") };

        MusicFolderTree.List(["/music", "/music/Rock"], "", files).Folders.Select(f => f.Name).Should().Equal("Album");
        MusicFolderTree.List(["/music", "/music/Rock"], "Rock", files).AllTrackIds.Should().BeEmpty();
    }

    [Theory]
    [InlineData(@"D:\Music")]
    [InlineData(@"D:\")]
    [InlineData(@"\\nas\music")]
    public void Windows_folders_are_addressed_with_forward_slashes(string root)
    {
        var files = new List<MusicFolderFile> { File(root.TrimEnd('\\') + @"\Rock\Live\1.mp3") };

        MusicFolderTree.PathPrefixes([root], "Rock/Live").Should().Equal(root.TrimEnd('\\') + @"\Rock\Live\");
        MusicFolderTree.List([root], "Rock", files).Folders.Should().ContainSingle().Which.Path.Should().Be("Rock/Live");
    }

    [Fact]
    public void A_song_with_two_files_in_a_folder_is_listed_once()
    {
        var track = Guid.NewGuid();
        var files = new List<MusicFolderFile> { new(track, "/music/1.flac"), new(track, "/music/1.mp3") };

        MusicFolderTree.List(["/music"], "", files).TrackIds.Should().Equal(track);
    }
}
