using Vora.Application.Analysis;
using Vora.Application.Collections.Dtos;
using Vora.Application.Collections.Requests;
using Vora.Application.Collections.ViewModels;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;

namespace Vora.Application.Collections;

public interface ICollectionManager
{
    Task<List<CollectionScheduleDto>> GetContentSyncCollectionsAsync();
    Task<List<CollectionScheduleDto>> GetAutoSyncCollectionsAsync();
    Task<CollectionDetailsVM?> GetCollectionDetailsAsync(Guid id, Guid? profileId, MediaAccessFilter access, CollectionSortOrder? sortOverride = null);
    Task<Guid> CreateCollectionAsync(CreateCollectionRequest request);
    Task AddMediaToCollectionAsync(Guid collectionId, Guid mediaItemId);
    Task<IEnumerable<CollectionSummaryVM>> GetLibraryCollectionsAsync(Guid libraryId, MediaAccessFilter access, bool includeHidden = false);
    Task<IEnumerable<CollectionSummaryVM>> GetAllCollectionsAsync(MediaAccessFilter access);
    Task<IEnumerable<CollectionSummaryVM>> GetGlobalCollectionsAsync(MediaAccessFilter access, bool includeHidden = false);
    Task UpdateCollectionAsync(Guid id, UpdateCollectionRequest request);
    Task SetArtworkAsync(Guid id, ArtworkKind kind, string? url);
    Task<bool> SetHiddenAsync(Guid id, bool hidden);
    Task SetItemInUniverseYearAsync(Guid collectionId, Guid mediaItemId, double? year, bool locked);
    Task<string?> QueueChronologySyncAsync(Guid id);
    Task RemoveMediaFromCollectionAsync(Guid collectionId, Guid mediaItemId);
    Task ReorderCollectionItemsAsync(Guid collectionId, List<Guid> orderedMediaItemIds);
    Task DeleteCollectionAsync(Guid id);
}

public class CollectionManager : ICollectionManager
{
    private readonly ICollectionRepository _repository;
    private readonly ITaskQueueManager _taskQueueManager;
    private readonly IClientNotifier _notifier;
    private readonly IServerCalendar _calendar;

    public CollectionManager(ICollectionRepository repository, ITaskQueueManager taskQueueManager, IClientNotifier notifier, IServerCalendar calendar)
    {
        _repository = repository;
        _taskQueueManager = taskQueueManager;
        _notifier = notifier;
        _calendar = calendar;
    }

    public async Task<List<CollectionScheduleDto>> GetContentSyncCollectionsAsync()
    {
        return await _repository.GetContentSyncCollectionsAsync();
    }

    public async Task<List<CollectionScheduleDto>> GetAutoSyncCollectionsAsync()
    {
        return await _repository.GetAutoSyncCollectionsAsync();
    }

    public async Task<CollectionDetailsVM?> GetCollectionDetailsAsync(Guid id, Guid? profileId, MediaAccessFilter access, CollectionSortOrder? sortOverride = null)
    {
        var collection = await _repository.GetDetailsAsync(id, profileId, access);
        if (collection == null) return null;
        if (access.IsRestricted() && collection.Items.Count == 0) return null;

        var effectiveSort = sortOverride ?? collection.DefaultSort;

        Dictionary<Guid, decimal>? sortOrders = null;
        if (effectiveSort == CollectionSortOrder.Chronological)
        {
            sortOrders = await _repository.GetCollectionItemSortOrdersAsync(id);
        }

        collection.Items = effectiveSort switch
        {
            CollectionSortOrder.Chronological => collection.Items
                .OrderBy(i => sortOrders != null && sortOrders.TryGetValue(i.Id, out var order) && order > 0 ? order : decimal.MaxValue)
                .ThenBy(i => i.ReleaseDate)
                .ToList(),

            CollectionSortOrder.ReleaseDateDesc => collection.Items.OrderByDescending(i => i.ReleaseDate).ToList(),
            CollectionSortOrder.ReleaseDateAsc => collection.Items.OrderBy(i => i.ReleaseDate).ToList(),
            CollectionSortOrder.DateAddedDesc => collection.Items.OrderByDescending(i => i.AddedAt).ToList(),
            CollectionSortOrder.Alphabetical => collection.Items.OrderBy(i => i.SortTitle ?? i.Title).ToList(),
            _ => collection.Items
        };

        var chronology = await _repository.GetCollectionItemChronologyAsync(id);
        if (chronology != null)
        {
            foreach (var item in collection.Items)
            {
                if (chronology.TryGetValue(item.Id, out var chr))
                {
                    item.InUniverseYear = chr.Year;
                    item.InUniverseYearLocked = chr.Locked;
                }
            }
        }

        return collection;
    }

    public async Task<Guid> CreateCollectionAsync(CreateCollectionRequest request)
    {
        var collection = new Collection
        {
            Title = request.Title,
            Description = request.Description,
            PosterUrl = request.PosterUrl,
            BackdropUrl = request.BackdropUrl,
            DefaultSort = request.DefaultSort,
            SortProviderId = request.SortProviderId,
            ExternalListId = request.ExternalListId,
            AutoSyncChronology = request.AutoSyncChronology,
            SortTitle = request.SortTitle,
            VisibleStartDate = request.VisibleStartDate.HasValue ? DateTime.SpecifyKind(request.VisibleStartDate.Value, DateTimeKind.Utc) : null,
            VisibleEndDate = request.VisibleEndDate.HasValue ? DateTime.SpecifyKind(request.VisibleEndDate.Value, DateTimeKind.Utc) : null,
            VisibleEveryYear = request.VisibleEveryYear,
            SystemGenerated = request.SystemGenerated,
            LibraryId = request.LibraryId,
            ContentSyncProviderId = request.ContentSyncProviderId,
            ContentSyncExternalId = request.ContentSyncExternalId,
            SyncIntervalDays = Math.Max(1, request.SyncIntervalDays),
            MirrorList = request.MirrorList,
            RulesJson = request.RulesJson,
            SmartMediaType = request.SmartMediaType,
            LockedFields = request.LockedFields
        };

        var id = await _repository.CreateCollectionAsync(collection);

        TriggerCollectionSyncTasks(id, request.Title, request.ContentSyncProviderId, request.SortProviderId, request.RulesJson);

        if (request.LibraryId.HasValue)
        {
            await _notifier.NotifyLibraryUpdatedAsync(request.LibraryId.Value);
        }

        return id;
    }

    public async Task UpdateCollectionAsync(Guid id, UpdateCollectionRequest request)
    {
        var collection = await _repository.GetForUpdateAsync(id);
        if (collection == null) throw new InvalidOperationException("Collection not found");

        var orderingChanged = collection.SortProviderId != request.SortProviderId
            || collection.ExternalListId != request.ExternalListId;

        collection.Title = request.Title;
        collection.Description = string.IsNullOrWhiteSpace(request.Description)
            ? (collection.Description == string.Empty ? string.Empty : null)
            : request.Description;
        collection.PosterUrl = request.PosterUrl;
        collection.BackdropUrl = request.BackdropUrl;
        collection.DefaultSort = request.DefaultSort;
        collection.LockedFields = request.LockedFields;
        collection.SortProviderId = request.SortProviderId;
        collection.ExternalListId = request.ExternalListId;
        collection.AutoSyncChronology = request.AutoSyncChronology;
        collection.SortTitle = request.SortTitle;
        collection.ContentSyncExternalId = request.ContentSyncExternalId;
        collection.ContentSyncProviderId = request.ContentSyncProviderId;
        collection.SyncIntervalDays = Math.Max(1, request.SyncIntervalDays);
        collection.MirrorList = request.MirrorList;
        collection.RulesJson = request.RulesJson;
        collection.SmartMediaType = request.SmartMediaType;
        collection.VisibleStartDate = request.VisibleStartDate.HasValue ? DateTime.SpecifyKind(request.VisibleStartDate.Value, DateTimeKind.Utc) : null;
        collection.VisibleEndDate = request.VisibleEndDate.HasValue ? DateTime.SpecifyKind(request.VisibleEndDate.Value, DateTimeKind.Utc) : null;
        collection.VisibleEveryYear = request.VisibleEveryYear;
        collection.Hidden = request.Hidden ?? collection.Hidden;

        if (request.MakeGlobal)
        {
            collection.LibraryId = null;
        }

        await _repository.UpdateCollectionAsync(collection);

        if (orderingChanged)
        {
            await _repository.ResetChronologyCacheAsync(id);
        }

        TriggerCollectionSyncTasks(id, request.Title, request.ContentSyncProviderId, request.SortProviderId, request.RulesJson);

        await _notifier.NotifyCollectionUpdatedAsync(id);
    }

    public async Task SetArtworkAsync(Guid id, ArtworkKind kind, string? url)
    {
        var collection = await _repository.GetForUpdateAsync(id) ?? throw new InvalidOperationException("Collection not found");
        var address = string.IsNullOrWhiteSpace(url) ? null : url.Trim();

        switch (kind)
        {
            case ArtworkKind.Poster:
                collection.PosterUrl = address;
                break;
            case ArtworkKind.Backdrop:
                collection.BackdropUrl = address;
                break;
            default:
                throw new InvalidOperationException("A collection has a poster and a backdrop only.");
        }

        await _repository.UpdateCollectionAsync(collection);
        await _notifier.NotifyCollectionUpdatedAsync(id);
    }

    public async Task<bool> SetHiddenAsync(Guid id, bool hidden)
    {
        var collection = await _repository.GetForUpdateAsync(id);
        if (collection == null) return false;

        collection.Hidden = hidden;
        await _repository.UpdateCollectionAsync(collection);
        await _notifier.NotifyCollectionUpdatedAsync(id);
        return true;
    }

    private void TriggerCollectionSyncTasks(Guid collectionId, string title, string? contentProvider, string? sortProvider, string? rulesJson)
    {
        bool hasContentSync = !string.IsNullOrEmpty(contentProvider) || !string.IsNullOrWhiteSpace(rulesJson);
        bool hasChronologySort = !string.IsNullOrEmpty(sortProvider);

        if (hasContentSync || hasChronologySort)
        {
            _taskQueueManager.QueueFullCollectionSync(collectionId, title, hasContentSync, hasChronologySort);
        }
    }

    public async Task SetItemInUniverseYearAsync(Guid collectionId, Guid mediaItemId, double? year, bool locked)
    {
        await _repository.SetItemInUniverseYearAsync(collectionId, mediaItemId, year, locked);
        await _repository.UpdateChronologySignatureAsync(collectionId, string.Empty);
        _taskQueueManager.QueueReevaluateCollectionOrder(collectionId);
        await _notifier.NotifyCollectionUpdatedAsync(collectionId);
    }

    public async Task AddMediaToCollectionAsync(Guid collectionId, Guid mediaItemId)
    {
        await _repository.AddItemToCollectionAsync(collectionId, mediaItemId);
        await _repository.RemoveExcludedMediaIdAsync(collectionId, mediaItemId);

        await _notifier.NotifyCollectionUpdatedAsync(collectionId);

        _taskQueueManager.QueueReevaluateCollectionOrder(collectionId);
    }

    public async Task<IEnumerable<CollectionSummaryVM>> GetLibraryCollectionsAsync(Guid libraryId, MediaAccessFilter access, bool includeHidden = false)
    {
        var minimum = await _repository.GetLibraryMinimumCollectionSizeAsync(libraryId);
        var today = await _calendar.TodayAsync();

        var collections = (await _repository.GetAllProjectedAsync(CollectionSummaryVM.LibraryProjectionFor(libraryId, access), libraryId, false, access.HasAllLibraryAccess, access.AllowedLibraryIds)).ToList();
        foreach (var collection in collections)
        {
            collection.HiddenReason = CollectionVisibility.HiddenReason(collection.SystemGenerated, collection.LibraryItemCount, minimum, InSeason(collection, today), collection.Hidden);
        }

        return InListOrder(collections.Where(c => includeHidden || c.HiddenReason == null));
    }

    public async Task<IEnumerable<CollectionSummaryVM>> GetAllCollectionsAsync(MediaAccessFilter access)
    {
        var collections = await _repository.GetAllProjectedAsync(CollectionSummaryVM.StandardProjectionFor(access), null, false, access.HasAllLibraryAccess, access.AllowedLibraryIds);
        return InListOrder(collections.Where(c => !access.IsRestricted() || c.ItemCount > 0));
    }

    public async Task<IEnumerable<CollectionSummaryVM>> GetGlobalCollectionsAsync(MediaAccessFilter access, bool includeHidden = false)
    {
        var today = await _calendar.TodayAsync();
        var collections = (await _repository.GetAllProjectedAsync(CollectionSummaryVM.StandardProjectionFor(access), null, true, access.HasAllLibraryAccess, access.AllowedLibraryIds)).ToList();
        foreach (var collection in collections)
        {
            collection.HiddenReason = collection.Hidden ? CollectionHiddenReason.Hidden
                : access.IsRestricted() && collection.ItemCount == 0 ? CollectionHiddenReason.Empty
                : InSeason(collection, today) ? null
                : CollectionHiddenReason.OutOfSeason;
        }

        return InListOrder(collections.Where(c => includeHidden || c.HiddenReason == null));
    }

    private static bool InSeason(CollectionSummaryVM collection, DateOnly today) =>
        CollectionSeason.IsOpen(collection.VisibleStartDate, collection.VisibleEndDate, collection.VisibleEveryYear, today);

    private static IEnumerable<CollectionSummaryVM> InListOrder(IEnumerable<CollectionSummaryVM> collections) =>
        collections
            .OrderBy(c => string.IsNullOrWhiteSpace(c.SortTitle) ? c.Title : c.SortTitle, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Title, StringComparer.OrdinalIgnoreCase);

    public async Task<string?> QueueChronologySyncAsync(Guid id)
    {
        var config = await _repository.GetChronologyConfigAsync(id);
        if (config == null || string.IsNullOrEmpty(config.SortProviderId))
        {
            return "This collection has no story-order provider set.";
        }

        _taskQueueManager.QueueCollectionChronologySync(id, config.Title, force: true);
        return null;
    }

    public async Task RemoveMediaFromCollectionAsync(Guid collectionId, Guid mediaItemId)
    {
        await _repository.RemoveItemFromCollectionAsync(collectionId, mediaItemId);
        await _repository.AddExcludedMediaIdAsync(collectionId, mediaItemId);

        await _notifier.NotifyCollectionUpdatedAsync(collectionId);
    }

    public async Task ReorderCollectionItemsAsync(Guid collectionId, List<Guid> orderedMediaItemIds)
    {
        await _repository.UpdateCollectionItemOrdersAsync(collectionId, orderedMediaItemIds);

        await _notifier.NotifyCollectionUpdatedAsync(collectionId);
    }

    public async Task DeleteCollectionAsync(Guid id)
    {
        var collection = await _repository.GetForUpdateAsync(id);
        if (collection == null) return;

        if (collection.SystemGenerated) throw new InvalidOperationException("System-generated collections cannot be deleted.");

        var libraryId = collection.LibraryId;

        await _repository.DeleteCollectionAsync(id);

        if (libraryId.HasValue)
        {
            await _notifier.NotifyLibraryUpdatedAsync(libraryId.Value);
        }
    }
}