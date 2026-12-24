using System.Linq.Expressions;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Collections.ViewModels;

public class CollectionDetailsVM
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? PosterUrl { get; set; }
    public string? BackdropUrl { get; set; }
    public string DefaultSortName { get; set; } = string.Empty;
    public CollectionSortOrder DefaultSort { get; set; }
    public bool IsMixedCollection { get; set; }
    public int ItemCount { get; set; }
    public Guid? LibraryId { get; set; }
    public string? SortProviderId { get; set; }
    public string? ExternalListId { get; set; }
    public bool AutoSyncChronology { get; set; }
    public string? SortTitle { get; set; }
    public DateTime? VisibleStartDate { get; set; }
    public DateTime? VisibleEndDate { get; set; }
    public bool VisibleEveryYear { get; set; }
    public bool SystemGenerated { get; set; }
    public bool Hidden { get; set; }
    public int? TmdbId { get; set; }
    public string? ContentSyncProviderId { get; set; }
    public string? ContentSyncExternalId { get; set; }
    public int SyncIntervalDays { get; set; }
    public bool MirrorList { get; set; }
    public string? RulesJson { get; set; }
    public PlaylistMediaType? SmartMediaType { get; set; }
    public bool IsPlayed { get; set; }
    public int? UnplayedItemCount { get; set; }
    public List<string> LockedFields { get; set; } = new();
    public List<CollectionDetailsLibraryItemVM> Items { get; set; } = new();

    public static Expression<Func<Collection, CollectionDetailsVM>> Projection => ProjectionWith(ItemProjection);

    public static Expression<Func<Collection, CollectionDetailsVM>> ProjectionFor(Guid? profileId, IQueryable<UserMediaState> states) =>
        ProjectionWith(WatchedItemProjection(profileId, states));

    public static Expression<Func<Collection, CollectionDetailsVM>> ProjectionFor(Guid? profileId, IQueryable<UserMediaState> states, MediaAccessFilter access)
    {
        if (!access.IsRestricted()) return ProjectionFor(profileId, states);

        var visible = MediaAccessRules.Visible(access);
        var items = WatchedItemProjection(profileId, states);
        return ProjectionWith(items)
            .Assign(vm => vm.ItemCount, c => c.Items.AsQueryable().Count(visible))
            .Assign(vm => vm.Items, c => c.Items.AsQueryable().Where(visible).Select(items).ToList());
    }

    private static Expression<Func<MediaItem, CollectionDetailsLibraryItemVM>> WatchedItemProjection(Guid? profileId, IQueryable<UserMediaState> states) =>
        ItemProjection
            .Assign(vm => vm.IsPlayed, TitleWatchState.IsPlayed(profileId, states))
            .Assign(vm => vm.UnplayedItemCount, TitleWatchState.EpisodesLeft(profileId, states));

    private static Expression<Func<Collection, CollectionDetailsVM>> ProjectionWith(Expression<Func<MediaItem, CollectionDetailsLibraryItemVM>> items) =>
        c => new CollectionDetailsVM
        {
            Id = c.Id,
            Title = c.Title,
            Description = c.Description,
            PosterUrl = c.PosterUrl,
            BackdropUrl = c.BackdropUrl,
            DefaultSortName = c.DefaultSort.ToString(),
            DefaultSort = c.DefaultSort,
            IsMixedCollection = c.LibraryId == null,
            ItemCount = c.Items.Count,
            LibraryId = c.LibraryId,
            SortProviderId = c.SortProviderId,
            ExternalListId = c.ExternalListId,
            AutoSyncChronology = c.AutoSyncChronology,
            SortTitle = c.SortTitle,
            VisibleStartDate = c.VisibleStartDate,
            VisibleEndDate = c.VisibleEndDate,
            VisibleEveryYear = c.VisibleEveryYear,
            SystemGenerated = c.SystemGenerated,
            Hidden = c.Hidden,
            TmdbId = c.TmdbId,
            LockedFields = c.LockedFields,
            ContentSyncProviderId = c.ContentSyncProviderId,
            ContentSyncExternalId = c.ContentSyncExternalId,
            SyncIntervalDays = c.SyncIntervalDays,
            MirrorList = c.MirrorList,
            RulesJson = c.RulesJson,
            SmartMediaType = c.SmartMediaType,
            IsPlayed = false,
            UnplayedItemCount = null,
            Items = c.Items.AsQueryable().Select(items).ToList()
        };

    private static Expression<Func<MediaItem, CollectionDetailsLibraryItemVM>> ItemProjection =>
        item => new CollectionDetailsLibraryItemVM
        {
            Id = item.Id,
            Title = item.Title,
            SortTitle = item.SortTitle,
            Type = item is Movie ? "Movie"
                : item is TvShow ? "TvShow"
                : item is Season ? "Season"
                : item is Episode ? "Episode"
                : "Unknown",
            NumberOfSeasons = item is TvShow ? ((TvShow)item).Seasons.Count(s => s.MissingSince == null) : (int?)null,
            TvShowTitle = item is Season ? ((Season)item).TvShow.Title
                : item is Episode ? ((Episode)item).Season.TvShow.Title
                : null,
            SeasonNumber = item is Season ? ((Season)item).SeasonNumber
                : item is Episode ? ((Episode)item).Season.SeasonNumber
                : (int?)null,
            SeasonName = item is Season ? item.Title
                : item is Episode ? ((Episode)item).Season.Title
                : null,
            EpisodeNumber = item is Episode ? ((Episode)item).EpisodeNumber : (int?)null,
            EndEpisodeNumber = item is Episode ? ((Episode)item).EndEpisodeNumber : null,
            Edition = item is Movie ? item.Edition : null,
            PosterUrl = item is Episode
                ? (((Episode)item).Season.PosterUrl ?? ((Episode)item).Season.TvShow.PosterUrl)
                : (item.PosterUrl ?? (item is Season ? ((Season)item).TvShow.PosterUrl : null)),
            ReleaseDate = item.ReleaseDate,
            AddedAt = item.AddedAt,
            IsPlayed = false,
            UnplayedItemCount = null
        };
}
