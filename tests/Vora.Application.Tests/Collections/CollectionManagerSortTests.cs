using Vora.Application.Media;
using System.Linq.Expressions;
using Vora.Application.Analysis;
using Vora.Application.Collections;
using Vora.Application.Collections.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Collections;

public class CollectionManagerSortTests
{
    [Fact]
    public async Task Chronological_sort_puts_unordered_items_last_by_release_date()
    {
        var repo = Substitute.For<ICollectionRepository>();
        var manager = new CollectionManager(repo, Substitute.For<ITaskQueueManager>(), Substitute.For<IClientNotifier>(), Substitute.For<IServerCalendar>());

        var collectionId = Guid.NewGuid();
        var ordered1 = new CollectionDetailsLibraryItemVM { Id = Guid.NewGuid(), Title = "First", ReleaseDate = new DateOnly(2011, 1, 1) };
        var ordered2 = new CollectionDetailsLibraryItemVM { Id = Guid.NewGuid(), Title = "Second", ReleaseDate = new DateOnly(2008, 1, 1) };
        var freshOld = new CollectionDetailsLibraryItemVM { Id = Guid.NewGuid(), Title = "FreshOld", ReleaseDate = new DateOnly(2021, 1, 1) };
        var freshNew = new CollectionDetailsLibraryItemVM { Id = Guid.NewGuid(), Title = "FreshNew", ReleaseDate = new DateOnly(2023, 1, 1) };

        var vm = new CollectionDetailsVM
        {
            Id = collectionId,
            DefaultSort = CollectionSortOrder.Chronological,
            Items = new List<CollectionDetailsLibraryItemVM> { freshNew, ordered2, freshOld, ordered1 }
        };

        repo.GetDetailsAsync(collectionId, Arg.Any<Guid?>(), Arg.Any<MediaAccessFilter>())
            .Returns(vm);

        // ordered1 -> 1, ordered2 -> 2; freshOld stored as 0 (just added, not yet ordered); freshNew absent entirely
        repo.GetCollectionItemSortOrdersAsync(collectionId).Returns(new Dictionary<Guid, decimal>
        {
            [ordered1.Id] = 1m,
            [ordered2.Id] = 2m,
            [freshOld.Id] = 0m
        });

        var result = await manager.GetCollectionDetailsAsync(collectionId, null, MediaAccessFilter.Everything);

        Assert.NotNull(result);
        var titles = result!.Items.Select(i => i.Title).ToList();
        Assert.Equal(new[] { "First", "Second", "FreshOld", "FreshNew" }, titles);
    }

    [Fact]
    public async Task Collection_lists_follow_the_sort_title_and_fall_back_to_the_title()
    {
        var repo = Substitute.For<ICollectionRepository>();
        var manager = new CollectionManager(repo, Substitute.For<ITaskQueueManager>(), Substitute.For<IClientNotifier>(), Substitute.For<IServerCalendar>());
        var libraryId = Guid.NewGuid();

        repo.GetAllProjectedAsync(
            Arg.Any<Expression<Func<Collection, CollectionSummaryVM>>>(),
            Arg.Any<Guid?>(),
            Arg.Any<bool>(),
            Arg.Any<bool>(),
            Arg.Any<List<Guid>?>())
            .Returns(_ => new List<CollectionSummaryVM>
            {
                new() { Id = Guid.NewGuid(), Title = "Aladdin Collection", ItemCount = 3, LibraryItemCount = 3 },
                new() { Id = Guid.NewGuid(), Title = "The Matrix Collection", SortTitle = "Matrix Collection", ItemCount = 4, LibraryItemCount = 4 },
                new() { Id = Guid.NewGuid(), Title = "Halloween Season", SortTitle = "1_Halloween", ItemCount = 9, LibraryItemCount = 9 },
                new() { Id = Guid.NewGuid(), Title = "Die Hard Collection", SortTitle = " ", ItemCount = 5, LibraryItemCount = 5 },
            });

        var expected = new[] { "Halloween Season", "Aladdin Collection", "Die Hard Collection", "The Matrix Collection" };

        Assert.Equal(expected, (await manager.GetGlobalCollectionsAsync(MediaAccessFilter.Everything)).Select(c => c.Title));
        Assert.Equal(expected, (await manager.GetAllCollectionsAsync(MediaAccessFilter.Everything)).Select(c => c.Title));
        Assert.Equal(expected, (await manager.GetLibraryCollectionsAsync(libraryId, MediaAccessFilter.Everything)).Select(c => c.Title));
    }
}
