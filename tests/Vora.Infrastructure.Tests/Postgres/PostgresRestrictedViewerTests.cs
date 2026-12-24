using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Collections.ViewModels;
using Vora.Application.Media;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresRestrictedViewerTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private sealed record Seed(
        MediaLibrary Allowed,
        MediaLibrary Forbidden,
        Movie Reachable,
        Movie OtherLibrary,
        Movie TooOld,
        Movie SharedHere,
        Movie SharedThere,
        Collection Mixed,
        Collection OutOfReach,
        string Tag)
    {
        public MediaAccessFilter Viewer => new()
        {
            HasAllLibraryAccess = false,
            AllowedLibraryIds = new List<Guid> { Allowed.Id },
            AllowedMovieRatings = new List<string> { "PG" }
        };
    }

    private async Task<Seed> SeedAsync(Persistence.VoraDbContext db)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var allowed = new MediaLibrary { Name = "Test Movies " + tag, Type = LibraryType.Movie, FolderPaths = new List<string> { "/test/" + tag } };
        var forbidden = new MediaLibrary { Name = "Movies " + tag, Type = LibraryType.Movie, FolderPaths = new List<string> { "/movies/" + tag } };
        var reachable = new Movie { Title = "Paddington " + tag, LibraryId = allowed.Id, TmdbId = "r" + tag, ContentRating = "PG" };
        var otherLibrary = new Movie { Title = "Heat " + tag, LibraryId = forbidden.Id, TmdbId = "o" + tag, ContentRating = "PG" };
        var tooOld = new Movie { Title = "Alien " + tag, LibraryId = allowed.Id, TmdbId = "a" + tag, ContentRating = "R" };
        var sharedThere = new Movie { Title = "Up " + tag, LibraryId = forbidden.Id, TmdbId = "s" + tag, ContentRating = "PG" };
        var sharedHere = new Movie { Title = "Up " + tag, LibraryId = allowed.Id, TmdbId = "s" + tag, ContentRating = "PG" };
        var mixed = new Collection { Title = $"Mixed {tag}", Items = new List<MediaItem> { reachable, otherLibrary, tooOld } };
        var outOfReach = new Collection { Title = $"Elsewhere {tag}", Items = new List<MediaItem> { otherLibrary, tooOld } };
        db.AddRange(allowed, forbidden, reachable, otherLibrary, tooOld, sharedThere, sharedHere, mixed, outOfReach);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new Seed(allowed, forbidden, reachable, otherLibrary, tooOld, sharedHere, sharedThere, mixed, outOfReach, tag);
    }

    [Fact]
    public async Task A_collection_shows_and_counts_only_what_the_viewer_can_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var seed = await SeedAsync(db);
        var repository = new CollectionRepository(db);

        var details = await repository.GetDetailsAsync(seed.Mixed.Id, null, seed.Viewer);
        details.Should().NotBeNull();
        details!.Items.Select(i => i.Id).Should().Equal(seed.Reachable.Id);
        details.ItemCount.Should().Be(1);

        var everything = await repository.GetDetailsAsync(seed.Mixed.Id, null, MediaAccessFilter.Everything);
        everything!.Items.Should().HaveCount(3);

        var summaries = (await repository.GetAllProjectedAsync(CollectionSummaryVM.StandardProjectionFor(seed.Viewer), null, true, false, seed.Viewer.AllowedLibraryIds))
            .Where(c => c.Title.EndsWith(seed.Tag))
            .ToDictionary(c => c.Title, c => c.ItemCount);
        summaries.Should().BeEquivalentTo(new Dictionary<string, int> { [$"Mixed {seed.Tag}"] = 1, [$"Elsewhere {seed.Tag}"] = 0 });
    }

    [Fact]
    public async Task Collection_search_leaves_out_a_collection_with_nothing_the_viewer_can_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var seed = await SeedAsync(db);
        var search = new SearchRepository(db);

        var found = await search.SearchCollectionsAsync(seed.Tag, 10, seed.Viewer, new DateOnly(2026, 12, 23));
        found.Select(c => c.Title).Should().Equal($"Mixed {seed.Tag}");

        var all = await search.SearchCollectionsAsync(seed.Tag, 10, MediaAccessFilter.Everything, new DateOnly(2026, 12, 23));
        all.Should().HaveCount(2);
    }

    [Fact]
    public async Task External_id_lookups_find_only_copies_the_viewer_can_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var seed = await SeedAsync(db);
        var repository = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var ids = new[] { seed.Reachable.TmdbId!, seed.OtherLibrary.TmdbId!, seed.TooOld.TmdbId!, seed.SharedHere.TmdbId! };

        var local = await repository.GetLocalIdsByExternalIdsAsync(ids, "Movie", seed.Viewer);
        local.Should().BeEquivalentTo(new Dictionary<string, Guid>
        {
            [seed.Reachable.TmdbId!] = seed.Reachable.Id,
            [seed.SharedHere.TmdbId!] = seed.SharedHere.Id
        });

        var existing = await repository.GetExistingExternalIdsAsync(ids, "Movie", seed.Viewer);
        existing.Should().BeEquivalentTo(new[] { seed.Reachable.TmdbId, seed.SharedHere.TmdbId });
        (await repository.GetExistingExternalIdsAsync(ids, "Movie")).Should().HaveCount(4);

        var matches = await repository.GetLibraryMatchesByTmdbIdsAsync(ids, seed.Viewer);
        matches[seed.SharedHere.TmdbId!].LibraryId.Should().Be(seed.Allowed.Id);
        matches.Keys.Should().BeEquivalentTo(new[] { seed.Reachable.TmdbId, seed.SharedHere.TmdbId });

        var reachable = await repository.GetAccessibleIdsAsync(
            new[] { seed.Reachable.Id, seed.OtherLibrary.Id, seed.TooOld.Id, seed.SharedThere.Id, seed.SharedHere.Id }, seed.Viewer);
        reachable.Should().BeEquivalentTo(new[] { seed.Reachable.Id, seed.SharedHere.Id });
    }
}
