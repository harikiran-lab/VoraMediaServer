using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Search.ViewModels;

namespace Vora.Application.Search;

public interface ISearchManager
{
    Task<GlobalSearchVM> SearchAllAsync(
        string query,
        bool hasAllAccess,
        List<Guid> allowedLibs,
        List<string> allowedMovieRatings,
        List<string> allowedTvRatings,
        List<string> allowedMusicRatings,
        bool blockUnrated,
        int limitPerCategory = 10,
        LiveTvSearchViewer? liveTvViewer = null,
        CancellationToken cancellationToken = default);
}

public class SearchManager(ISearchRepository repository, IMusicManager musicManager, IServerCalendar calendar, ILiveTvSearch liveTvSearch) : ISearchManager
{
    private const int MinimumQueryLength = 3;

    public async Task<GlobalSearchVM> SearchAllAsync(
        string query,
        bool hasAllAccess,
        List<Guid> allowedLibs,
        List<string> allowedMovieRatings,
        List<string> allowedTvRatings,
        List<string> allowedMusicRatings,
        bool blockUnrated,
        int limitPerCategory = 10,
        LiveTvSearchViewer? liveTvViewer = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length < MinimumQueryLength)
        {
            return new GlobalSearchVM { Query = query };
        }

        var movies = await repository.SearchMediaAsync("Movie", query, limitPerCategory, hasAllAccess, allowedLibs, allowedMovieRatings, allowedTvRatings, blockUnrated);
        cancellationToken.ThrowIfCancellationRequested();
        var tvShows = await repository.SearchMediaAsync("TvShow", query, limitPerCategory, hasAllAccess, allowedLibs, allowedMovieRatings, allowedTvRatings, blockUnrated);
        cancellationToken.ThrowIfCancellationRequested();
        var actors = await repository.SearchActorsAsync(query, limitPerCategory);
        cancellationToken.ThrowIfCancellationRequested();
        var collections = await repository.SearchCollectionsAsync(query, limitPerCategory, new MediaAccessFilter
        {
            HasAllLibraryAccess = hasAllAccess,
            AllowedLibraryIds = allowedLibs,
            AllowedMovieRatings = allowedMovieRatings,
            AllowedTvRatings = allowedTvRatings,
            BlockUnratedContent = blockUnrated
        }, await calendar.TodayAsync());
        cancellationToken.ThrowIfCancellationRequested();

        var musicAccess = new MusicAccessFilter
        {
            HasAllLibraryAccess = hasAllAccess,
            AllowedLibraryIds = allowedLibs,
            AllowedRatings = allowedMusicRatings,
            BlockUnratedContent = blockUnrated
        };
        var music = await musicManager.SearchAsync(query, musicAccess, limitPerCategory);
        cancellationToken.ThrowIfCancellationRequested();
        var liveTv = liveTvViewer is null ? [] : await liveTvSearch.SearchAsync(query, liveTvViewer, cancellationToken: cancellationToken);

        return new GlobalSearchVM
        {
            Query = query,
            Movies = movies,
            TvShows = tvShows,
            Actors = actors,
            Collections = collections,
            Music = music,
            LiveTv = liveTv
        };
    }
}
