using System.Linq.Expressions;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Media;

public static class MediaAccessRules
{
    public static bool IsRestricted(this MediaAccessFilter access) =>
        !access.HasAllLibraryAccess
        || access.AllowedMovieRatings.Count > 0
        || access.AllowedTvRatings.Count > 0
        || access.BlockUnratedContent;

    public static bool LimitsAnyTitle(this MediaAccessFilter access) =>
        access.IsRestricted() || access.AllowedMusicRatings.Count > 0;

    public static Expression<Func<MediaItem, bool>> Visible(MediaAccessFilter access)
    {
        Expression<Func<MediaItem, bool>> visible = m => m.MissingSince == null;

        if (!access.HasAllLibraryAccess)
        {
            var allowedLibs = access.AllowedLibraryIds;
            visible = visible.And(m => allowedLibs.Contains(m.LibraryId));
        }

        var allowedMovieRatings = access.AllowedMovieRatings;
        var allowedTvRatings = access.AllowedTvRatings;
        var allowedMusicRatings = access.AllowedMusicRatings;
        var blockUnrated = access.BlockUnratedContent;
        var restrictMovies = allowedMovieRatings.Count > 0;
        var restrictTv = allowedTvRatings.Count > 0;
        var restrictMusic = allowedMusicRatings.Count > 0;
        if (!restrictMovies && !restrictTv && !restrictMusic && !blockUnrated) return visible;

        return visible.And(m =>
            (m is Movie && (m.ContentRating != null ? !restrictMovies || allowedMovieRatings.Contains(m.ContentRating ?? string.Empty) : !blockUnrated)) ||
            (m is TvShow && (m.ContentRating != null ? !restrictTv || allowedTvRatings.Contains(m.ContentRating ?? string.Empty) : !blockUnrated)) ||
            (m is Season && (((Season)m).ContentRating != null ? !restrictTv || allowedTvRatings.Contains(((Season)m).ContentRating ?? string.Empty) :
                            ((Season)m).TvShow.ContentRating != null ? !restrictTv || allowedTvRatings.Contains(((Season)m).TvShow.ContentRating ?? string.Empty) : !blockUnrated)) ||
            (m is Episode && (((Episode)m).ContentRating != null ? !restrictTv || allowedTvRatings.Contains(((Episode)m).ContentRating ?? string.Empty) :
                             ((Episode)m).Season.ContentRating != null ? !restrictTv || allowedTvRatings.Contains(((Episode)m).Season.ContentRating ?? string.Empty) :
                             ((Episode)m).Season.TvShow.ContentRating != null ? !restrictTv || allowedTvRatings.Contains(((Episode)m).Season.TvShow.ContentRating ?? string.Empty) : !blockUnrated)) ||
            (m is Track && (m.ContentRating != null ? !restrictMusic || allowedMusicRatings.Contains(m.ContentRating ?? string.Empty) : !blockUnrated)));
    }

    private static Expression<Func<MediaItem, bool>> And(this Expression<Func<MediaItem, bool>> left, Expression<Func<MediaItem, bool>> right)
    {
        var body = new ParameterRebinder(right.Parameters[0], left.Parameters[0]).Visit(right.Body);
        return Expression.Lambda<Func<MediaItem, bool>>(Expression.AndAlso(left.Body, body), left.Parameters);
    }

    private sealed class ParameterRebinder(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }
}
