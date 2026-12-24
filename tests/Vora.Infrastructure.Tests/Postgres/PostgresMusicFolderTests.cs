using Vora.Application.Media;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresMusicFolderTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static MusicFolderManager Manager(VoraDbContext db) => new(new MusicFolderRepository(db), new MusicRepository(db));

    private static MusicAccessFilter Only(params Guid[] libraries) => new()
    {
        HasAllLibraryAccess = false,
        AllowedLibraryIds = libraries.ToList(),
        AllowedRatings = new List<string>()
    };

    private async Task<(Guid Open, Guid Hidden)> SeedAsync()
    {
        await using var db = database.NewContext();
        var open = new MediaLibrary { Name = "Open", Type = LibraryType.Music, FolderPaths = ["/music"] };
        var hidden = new MediaLibrary { Name = "Hidden", Type = LibraryType.Music, FolderPaths = ["/hidden"] };
        var artist = new Artist { Name = "Artist", LibraryId = open.Id };
        var album = new Album { Title = "Album", ArtistId = artist.Id, LibraryId = open.Id, ArtworkUrl = "/cover.jpg" };
        Track Song(MediaLibrary library, string path, string? rating = null) => new()
        {
            Title = path,
            LibraryId = library.Id,
            AlbumId = library == open ? album.Id : null,
            ContentRating = rating,
            MediaParts = [new MediaPart { FilePath = path }]
        };
        db.AddRange(open, hidden, artist, album);
        db.AddRange(
            Song(open, "/music/100%_Hits/2.mp3"),
            Song(open, "/music/100%_Hits/1.mp3"),
            Song(open, "/music/100 Hits/1.mp3"),
            Song(open, "/music/Loud/1.mp3", "Explicit"),
            Song(hidden, "/hidden/Secret/1.mp3"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (open.Id, hidden.Id);
    }

    [Fact]
    public async Task Folders_hold_only_what_the_profile_may_play()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (open, hidden) = await SeedAsync();
        await using var db = database.NewContext();
        var manager = Manager(db);

        var top = await manager.GetFolderAsync(null, null, null, Only(open), 0, 100);
        top!.LibraryId.Should().Be(open, "the only library a profile has opens at once");
        top.Folders.Select(f => (f.Name, f.TrackCount, f.ArtworkUrl)).Should().BeEquivalentTo(new[]
        {
            ("100 Hits", 1, "/cover.jpg"), ("100%_Hits", 2, "/cover.jpg"), ("Loud", 1, "/cover.jpg")
        });

        var literal = await manager.GetFolderAsync(open, "100%_Hits", null, Only(open), 1, 1);
        literal!.TrackCount.Should().Be(2, "a % in a folder name is not a wildcard");
        literal.Tracks.Select(t => t.Title).Should().Equal("/music/100%_Hits/2.mp3");

        var libraries = await manager.GetFolderAsync(null, null, null, Only(open, hidden), 0, 100);
        libraries!.LibraryId.Should().BeNull();
        libraries.Folders.Select(f => f.Name).Should().Equal("Hidden", "Open");

        (await manager.GetFolderAsync(hidden, "Secret", null, Only(open), 0, 100)).Should().BeNull();
        (await manager.GetPlayableTracksAsync(hidden, "Secret", false, null, Only(open), 100)).Should().BeNull();
        (await manager.GetFolderAsync(open, "../hidden", null, Only(open), 0, 100)).Should().BeNull();

        var clean = new MusicAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [open], AllowedRatings = ["Clean"] };
        (await manager.GetFolderAsync(open, "Loud", null, clean, 0, 100)).Should().BeNull();
        (await manager.GetPlayableTracksAsync(open, null, false, null, clean, 100))!.Should().HaveCount(3);
    }
}
