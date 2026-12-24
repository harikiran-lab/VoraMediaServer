using Vora.Application.Media;
using Vora.Domain.Entities.Media;

namespace Vora.Infrastructure.Persistence.Extensions;

public static class QueryableExtensions
{
    public static IQueryable<MediaItem> ApplyAccessFilters(this IQueryable<MediaItem> query, MediaAccessFilter access) =>
        query.Where(MediaAccessRules.Visible(access));

    // Films follow the film allowlist, TV follows the TV allowlist, and an empty
    // allowlist means that kind is not restricted. Nothing about music decides
    // what video a profile sees; the only setting the kinds share is blocking
    // unrated content. This used to hinge on one cross-media flag that was true
    // only when films, TV AND music were all open, so limiting a child's music
    // to Clean hid every rated film and show, and limiting films hid all of TV.
    public static IQueryable<MediaItem> ApplyAccessFilters(
        this IQueryable<MediaItem> query,
        bool hasAllLibs, List<Guid> allowedLibs,
        List<string> allowedMovieRatings, List<string> allowedTvRatings, bool blockUnrated) =>
        query.Where(MediaAccessRules.Visible(new MediaAccessFilter
        {
            HasAllLibraryAccess = hasAllLibs,
            AllowedLibraryIds = allowedLibs,
            AllowedMovieRatings = allowedMovieRatings,
            AllowedTvRatings = allowedTvRatings,
            BlockUnratedContent = blockUnrated
        }));
}
