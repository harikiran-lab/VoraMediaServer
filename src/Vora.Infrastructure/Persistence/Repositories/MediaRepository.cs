using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Linq.Expressions;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Media.ViewModels;
using Vora.Application.Metadata;
using Vora.Application.Subtitles;
using Vora.Application.Subtitles.ViewModels;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Infrastructure.Persistence.Extensions;

namespace Vora.Infrastructure.Persistence.Repositories;

public partial class MediaRepository : IMediaRepository
{
    // How long a "no score available" ratings result is trusted before the sweep
    // will re-ask the provider (in case a score gets added upstream later).
    private const int RatingsRecheckDays = 30;

    private readonly ILogger<MediaRepository> _logger;
    private readonly VoraDbContext _context;

    public MediaRepository(ILogger<MediaRepository> logger, VoraDbContext context)
    {
        _logger = logger;
        _context = context;
    }

    public async Task<List<Guid>> GetEpisodeIdsForSeasonAsync(Guid seasonId) =>
        await _context.Set<Episode>().AsNoTracking().Where(e => e.SeasonId == seasonId).Select(e => e.Id).ToListAsync();

    public Task<List<HeldEpisode>> GetHeldEpisodesForShowAsync(Guid tvShowId) =>
        _context.Set<Episode>()
            .AsNoTracking()
            .Where(e => e.Season.TvShowId == tvShowId && e.MissingSince == null)
            .Select(e => new HeldEpisode(e.Season.SeasonNumber, e.EpisodeNumber, e.EndEpisodeNumber))
            .ToListAsync();

    public async Task<List<Guid>> GetEpisodeIdsForShowAsync(Guid tvShowId) =>
        await _context.Set<Episode>().AsNoTracking().Where(e => e.Season != null && e.Season.TvShowId == tvShowId).Select(e => e.Id).ToListAsync();

    public Task<List<string>> GetEpisodeFilePathsForShowAsync(Guid tvShowId) =>
        _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItem is Episode && ((Episode)p.MediaItem).Season.TvShowId == tvShowId)
            .Select(p => p.FilePath)
            .ToListAsync();

    public Task<List<Guid>> GetMediaIdsMissingTvdbIdAsync() =>
        _context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.HasProviderIdentity)
            .Where(m => m.TvdbId == null)
            .Select(m => m.Id)
            .ToListAsync();

    private static string JoinNonEmpty(params string?[] parts) =>
        string.Join(" — ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    public async Task<Dictionary<Guid, string>> GetDisplayTitlesByIdsAsync(IReadOnlyCollection<Guid> ids)
    {
        if (ids.Count == 0) return new Dictionary<Guid, string>();

        var rows = await _context.MediaItems
            .AsNoTracking()
            .Where(m => ids.Contains(m.Id))
            .Select(m => new
            {
                m.Id,
                m.Title,
                Kind = m is Episode ? "episode" : m is Season ? "season" : m is Track ? "track" : "other",
                SeasonNumber = m is Episode ? ((Episode)m).Season.SeasonNumber
                    : m is Season ? ((Season)m).SeasonNumber
                    : (int?)null,
                EpisodeNumber = m is Episode ? ((Episode)m).EpisodeNumber : (int?)null,
                ShowTitle = m is Episode ? ((Episode)m).Season.TvShow.Title
                    : m is Season ? ((Season)m).TvShow.Title
                    : null,
                // A track title on its own says nothing useful in a progress line
                // — half a library shares titles like "Intro" — so it is qualified
                // by its artist and album the way an episode is by its show.
                AlbumTitle = m is Track ? ((Track)m).Album!.Title : null,
                ArtistName = m is Track ? ((Track)m).Album!.Artist.Name : null
            })
            .ToListAsync();

        return rows.ToDictionary(r => r.Id, r => r.Kind switch
        {
            "episode" => $"{r.ShowTitle} — S{r.SeasonNumber:D2}E{r.EpisodeNumber:D2} — {r.Title}",
            "season" => $"{r.ShowTitle} — {r.Title}",
            "track" => JoinNonEmpty(r.ArtistName, r.AlbumTitle, r.Title),
            _ => r.Title
        });
    }

    public async Task<Dictionary<Guid, string>> GetPosterUrlsByIdsAsync(IReadOnlyCollection<Guid> ids)
    {
        if (ids.Count == 0) return new Dictionary<Guid, string>();

        var rows = await _context.MediaItems
            .AsNoTracking()
            .Where(m => ids.Contains(m.Id) && m.PosterUrl != null && m.PosterUrl != string.Empty)
            .Select(m => new { m.Id, m.PosterUrl })
            .ToListAsync();

        return rows.ToDictionary(r => r.Id, r => r.PosterUrl ?? string.Empty);
    }

    public async Task<Dictionary<Guid, DateOnly>> GetReleaseDatesByIdsAsync(IReadOnlyCollection<Guid> ids)
    {
        if (ids.Count == 0) return new Dictionary<Guid, DateOnly>();

        var rows = await _context.MediaItems
            .AsNoTracking()
            .Where(m => ids.Contains(m.Id) && m.ReleaseDate != null)
            .Select(m => new { m.Id, m.ReleaseDate })
            .ToListAsync();

        return rows.ToDictionary(r => r.Id, r => r.ReleaseDate!.Value);
    }

    public async Task<Guid?> GetMovieIdByTitleAndYearAsync(string title, int? year, Guid libraryId, string? tmdbId = null, string? imdbId = null)
    {
        // Match on a normalized title (lowercased, punctuation stripped) so a
        // freshly-parsed filename title still matches an existing item whose
        // Title was rewritten by metadata — e.g. "Avatar The Way of Water" vs
        // "Avatar: The Way of Water". Exact/case-sensitive matching here would
        // create a duplicate item instead of merging the new file as a part.
        var normalized = NormalizeTitle(title);
        var candidates = await _context.Set<Movie>()
            .AsNoTracking()
            .Where(m => m.LibraryId == libraryId && (year == null || (m.ReleaseDate != null && m.ReleaseDate.Value.Year == year)))
            .Select(m => new { m.Id, m.Title, m.TmdbId, m.ImdbId, Files = m.MediaParts.Select(p => p.FilePath).ToList() })
            .ToListAsync();

        var fileIds = ExternalIdSet.From(tmdbId, imdbId);
        var matches = candidates
            .Where(c => NormalizeTitle(c.Title) == normalized
                && !NamedForAnotherYear(c.Files, year)
                && !Vora.Plugins.Providers.Local.LocalIdentity.Contradicts(fileIds, ExternalIdSet.From(c.TmdbId, c.ImdbId)))
            .ToList();

        return year != null || matches.Count == 1 ? matches.FirstOrDefault()?.Id : null;
    }

    /// <summary>
    /// True when every file the film already holds is named for a year other than the new file's.
    /// The stored release year can drift (a metadata match, a hand edit), so a film whose own files
    /// say 2010 must not take a file that says 1984 just because its release date now reads 1984.
    /// </summary>
    private static bool NamedForAnotherYear(IEnumerable<string> existingFiles, int? year)
    {
        if (year is not int wanted) return false;
        var named = existingFiles.Select(Vora.Plugins.Providers.Local.MovieYears.In).OfType<int>().ToList();
        return named.Count > 0 && named.All(n => Math.Abs(n - wanted) > Vora.Plugins.Providers.Local.LocalIdentity.YearTolerance);
    }

    public async Task<List<MovieFilePlacement>> GetFilesOfMoviesWithSeveralFilesAsync(Guid libraryId)
    {
        var movies = await _context.Set<Movie>()
            .AsNoTracking()
            .Where(m => m.LibraryId == libraryId && m.MediaParts.Count > 1)
            .Select(m => new { m.Id, m.TmdbId, m.ImdbId, m.LockedFields, m.ReleaseDate, Files = m.MediaParts.Select(p => p.FilePath).ToList() })
            .ToListAsync();

        return movies
            .SelectMany(m => m.Files.Select(file => new MovieFilePlacement(file, m.Id, m.TmdbId, m.ImdbId,
                Vora.Application.Metadata.MediaMatchManager.IdentityChosenByHand(m.LockedFields), m.ReleaseDate?.Year)))
            .ToList();
    }

    public Task<Guid?> GetMovieIdByExternalIdAsync(string? tmdbId, string? imdbId, Guid libraryId)
    {
        if (string.IsNullOrWhiteSpace(tmdbId) && string.IsNullOrWhiteSpace(imdbId))
        {
            return Task.FromResult<Guid?>(null);
        }

        return _context.Set<Movie>()
            .AsNoTracking()
            .Where(m => m.LibraryId == libraryId
                && ((tmdbId != null && m.TmdbId == tmdbId) || (imdbId != null && m.ImdbId == imdbId)))
            .Select(m => (Guid?)m.Id)
            .FirstOrDefaultAsync();
    }

    private static string NormalizeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;
        var sb = new System.Text.StringBuilder(title.Length);
        foreach (var ch in title)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public async Task<Guid?> GetTvShowIdByTitleAndYearAsync(string title, int? year, Guid libraryId)
    {
        var normalized = NormalizeTitle(StripTrailingYear(title));
        var candidates = await _context.Set<TvShow>()
            .AsNoTracking()
            .Where(t => t.LibraryId == libraryId)
            .Select(t => new { t.Id, t.Title, Year = t.ReleaseDate != null ? (int?)t.ReleaseDate.Value.Year : null })
            .ToListAsync();

        var titleMatches = candidates
            .Where(c => NormalizeTitle(StripTrailingYear(c.Title)) == normalized)
            .ToList();
        if (titleMatches.Count == 0) return null;

        if (year != null)
        {
            return titleMatches.FirstOrDefault(c => c.Year == year)?.Id;
        }

        return titleMatches.Count == 1 ? titleMatches[0].Id : (Guid?)null;
    }

    public async Task<Guid?> GetTvShowIdByFolderAsync(Guid libraryId, string showFolder)
    {
        var trimmed = showFolder.TrimEnd('/', '\\');
        if (trimmed.Length == 0) return null;
        var slashed = trimmed + "/";
        var backslashed = trimmed + "\\";

        var shows = await _context.Set<Episode>()
            .AsNoTracking()
            .Where(e => e.LibraryId == libraryId && e.MediaParts.Any(p => p.FilePath.StartsWith(slashed) || p.FilePath.StartsWith(backslashed)))
            .Select(e => e.Season.TvShowId)
            .Distinct()
            .OrderBy(id => id)
            .Take(2)
            .ToListAsync();

        return shows.Count == 1 ? shows[0] : null;
    }

    private static string StripTrailingYear(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;

        var trimmed = title.TrimEnd();
        if (trimmed.Length >= 6 && trimmed[^1] == ')' && trimmed[^6] == '(' &&
            trimmed[^5..^1].All(char.IsDigit))
        {
            return trimmed[..^6].TrimEnd();
        }

        return trimmed;
    }

    public Task<MatchedItemIds?> FindOtherItemByExternalIdAsync(Guid libraryId, Guid excludeId, bool tvShow, string source, string externalId)
    {
        IQueryable<MediaItem> items = tvShow ? _context.Set<TvShow>() : _context.Set<Movie>();
        items = items.AsNoTracking().Where(m => m.LibraryId == libraryId && m.Id != excludeId && m.MissingSince == null);

        items = source switch
        {
            MediaMatchIds.Tmdb => items.Where(m => m.TmdbId == externalId),
            MediaMatchIds.Imdb => items.Where(m => m.ImdbId == externalId),
            MediaMatchIds.Tvdb => items.Where(m => m.TvdbId == externalId),
            _ => items.Where(m => false)
        };

        return items
            .OrderBy(m => m.AddedAt)
            .Select(m => new MatchedItemIds(m.Id, m.TmdbId, m.ImdbId, m.TvdbId))
            .FirstOrDefaultAsync();
    }

    public Task<bool> MediaItemExistsAsync(Guid id) =>
        _context.Set<MediaItem>().AsNoTracking().AnyAsync(m => m.Id == id);

    public Task<Guid?> GetTvShowIdByExternalIdAsync(string? tmdbId, string? imdbId, Guid libraryId)
    {
        if (string.IsNullOrWhiteSpace(tmdbId) && string.IsNullOrWhiteSpace(imdbId))
        {
            return Task.FromResult<Guid?>(null);
        }

        return _context.Set<TvShow>()
            .AsNoTracking()
            .Where(t => t.LibraryId == libraryId
                && ((tmdbId != null && t.TmdbId == tmdbId) || (imdbId != null && t.ImdbId == imdbId)))
            .Select(t => (Guid?)t.Id)
            .FirstOrDefaultAsync();
    }

    public async Task<Guid?> GetSeasonIdByNumberAsync(Guid tvShowId, int seasonNumber)
    {
        return await _context.Set<Season>()
            .Where(s => s.TvShowId == tvShowId && s.SeasonNumber == seasonNumber)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync();
    }

    public async Task<Guid?> GetEpisodeIdByNumberAsync(Guid seasonId, int episodeNumber)
    {
        return await _context.Set<Episode>()
            .Where(e => e.SeasonId == seasonId && e.EpisodeNumber == episodeNumber)
            .Select(e => (Guid?)e.Id)
            .FirstOrDefaultAsync();
    }

    public async Task<int> SetEpisodeEndNumbersAsync(Guid libraryId, IReadOnlyDictionary<string, EpisodeRange> rangeByFile)
    {
        if (rangeByFile.Count == 0) return 0;

        var paths = rangeByFile.Keys.ToList();
        var parts = await _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItemId != null && paths.Contains(p.FilePath) && p.MediaItem != null && p.MediaItem.LibraryId == libraryId)
            .Select(p => new { p.FilePath, p.MediaItemId })
            .ToListAsync();

        var rangesByEpisode = parts
            .GroupBy(p => p.MediaItemId.GetValueOrDefault())
            .ToDictionary(g => g.Key, g => g.Select(p => rangeByFile[p.FilePath]).ToList());
        var episodeIds = rangesByEpisode.Keys.ToList();

        var episodes = await _context.Set<Episode>()
            .Where(e => episodeIds.Contains(e.Id))
            .ToListAsync();

        var updated = 0;
        foreach (var episode in episodes)
        {
            var startingHere = rangesByEpisode[episode.Id].Where(range => range.FirstEpisode == episode.EpisodeNumber).ToList();
            if (startingHere.Count == 0) continue;
            var last = startingHere.Max(range => range.LastEpisode);
            if (last <= episode.EpisodeNumber || episode.EndEpisodeNumber == last) continue;
            episode.EndEpisodeNumber = last;
            episode.LastMetadataRefresh = null;
            updated++;
        }

        if (updated > 0) await _context.SaveChangesAsync();
        return updated;
    }

    public async Task WidenEpisodeRangeAsync(Guid episodeId, int endEpisodeNumber)
    {
        var episode = await _context.Set<Episode>().FirstOrDefaultAsync(e => e.Id == episodeId);
        if (episode == null || endEpisodeNumber <= episode.EpisodeNumber || episode.EndEpisodeNumber >= endEpisodeNumber) return;

        episode.EndEpisodeNumber = endEpisodeNumber;
        episode.LastMetadataRefresh = null;
        await _context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<Guid>> ForgetMetadataOfEpisodeRangesRefreshedBeforeAsync(DateTime cutoff)
    {
        var episodes = await _context.Set<Episode>()
            .AsNoTracking()
            .Where(e => e.EndEpisodeNumber != null && e.EndEpisodeNumber > e.EpisodeNumber && e.MissingSince == null
                && e.LastMetadataRefresh != null && e.LastMetadataRefresh < cutoff)
            .Select(e => new { e.Id, e.LibraryId, e.LockedFields })
            .ToListAsync();

        var wanted = episodes.Where(e => !e.LockedFields.Contains(nameof(MediaItem.Title), StringComparer.OrdinalIgnoreCase)).ToList();
        foreach (var chunk in wanted.Select(e => e.Id).Chunk(500))
        {
            await _context.MediaItems
                .Where(m => chunk.Contains(m.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastMetadataRefresh, (DateTime?)null));
        }

        return wanted.Select(e => e.LibraryId).Distinct().ToList();
    }

    public async Task<int> RestoreMeasuredLengthsAsync()
    {
        var replaced = await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Analysis != null && m.Analysis.Duration != null
                && m.MediaParts.Any(p => p.Duration != null && p.Duration > TimeSpan.Zero)
                && !m.MediaParts.Any(p => p.Duration == m.Analysis.Duration))
            .Select(m => new { m.Id, m.LockedFields, Measured = m.MediaParts.Where(p => p.Duration != null).Max(p => p.Duration) })
            .ToListAsync();

        var lengths = replaced
            .Where(m => m.Measured is { } measured && measured > TimeSpan.Zero && !m.LockedFields.Contains("Duration", StringComparer.OrdinalIgnoreCase))
            .ToDictionary(m => m.Id, m => m.Measured);

        foreach (var chunk in lengths.Keys.Chunk(500))
        {
            var rows = await _context.MediaItemAnalysis.Where(a => chunk.Contains(a.MediaItemId)).ToListAsync();
            foreach (var row in rows) row.Duration = lengths[row.MediaItemId];
            await _context.SaveChangesAsync();
        }

        return lengths.Count;
    }

    public async Task<HashSet<string>> GetExistingLibraryPathsAsync(Guid libraryId)
    {
        var existingPaths = await _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItem != null && p.MediaItem.LibraryId == libraryId)
            .Select(p => p.FilePath)
            .ToListAsync();

        var extraPaths = await _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaExtraId != null && p.MediaExtra!.MediaItem.LibraryId == libraryId)
            .Select(p => p.FilePath)
            .ToListAsync();

        var set = new HashSet<string>(existingPaths, StringComparer.OrdinalIgnoreCase);
        set.UnionWith(extraPaths);
        return set;
    }

    public async Task<List<string>> GetLibraryItemFilePathsAsync(Guid libraryId)
    {
        return await _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItem != null && p.MediaItem.LibraryId == libraryId)
            .Select(p => p.FilePath)
            .ToListAsync();
    }

    public async Task<Vora.Application.Media.Dtos.TitleOwnerDto?> GetTitleOwningFileAsync(Guid libraryId, string filePath)
    {
        var part = await _context.MediaParts
            .AsNoTracking()
            .Where(p => p.FilePath == filePath && p.MediaItem != null && p.MediaItem.LibraryId == libraryId)
            .Select(p => new
            {
                ItemId = p.MediaItemId,
                ShowId = p.MediaItem is Episode ? (Guid?)((Episode)p.MediaItem).Season.TvShowId : null
            })
            .FirstOrDefaultAsync();
        if ((part?.ShowId ?? part?.ItemId) is not Guid titleId) return null;

        var locks = await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == titleId)
            .Select(m => m.LockedFields)
            .FirstOrDefaultAsync();

        var matchedByHand = locks != null && Vora.Application.Metadata.MediaMatchManager.IdentityChosenByHand(locks);
        return new Vora.Application.Media.Dtos.TitleOwnerDto(titleId, matchedByHand);
    }

    public Task<Guid?> GetItemOwningFileAsync(Guid libraryId, string filePath) =>
        _context.MediaParts
            .AsNoTracking()
            .Where(p => p.FilePath == filePath && p.MediaItem != null && p.MediaItem.LibraryId == libraryId && p.MediaItem.MissingSince == null)
            .Select(p => (Guid?)p.MediaItemId)
            .FirstOrDefaultAsync();

    public Task<Guid?> GetMovieOwningFileAsync(Guid libraryId, string filePath) =>
        _context.MediaParts
            .AsNoTracking()
            .Where(p => p.FilePath == filePath && p.MediaItem is Movie && p.MediaItem.LibraryId == libraryId)
            .Select(p => p.MediaItemId)
            .FirstOrDefaultAsync();

    public async Task<LocalMediaSourceDto?> GetLocalMediaSourceAsync(Guid mediaItemId)
    {
        var item = await _context.MediaItems.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mediaItemId);
        var parts = _context.MediaParts.AsNoTracking();

        switch (item)
        {
            case Movie:
                return LocalSource(item, LocalMediaSourceDto.Movie, null, null, null,
                    await parts.Where(p => p.MediaItemId == mediaItemId).Select(p => p.FilePath).ToListAsync());

            case Episode episode:
                var parent = await _context.Set<Season>()
                    .AsNoTracking()
                    .Where(s => s.Id == episode.SeasonId)
                    .Select(s => new { s.SeasonNumber, s.TvShowId })
                    .FirstOrDefaultAsync();
                return LocalSource(item, LocalMediaSourceDto.Episode, parent?.SeasonNumber, episode.EpisodeNumber, parent?.TvShowId,
                    await parts.Where(p => p.MediaItemId == mediaItemId).Select(p => p.FilePath).ToListAsync()) with { EndEpisodeNumber = episode.EndEpisodeNumber };

            case Season season:
                return LocalSource(item, LocalMediaSourceDto.Season, season.SeasonNumber, null, season.TvShowId,
                    await parts.Where(p => p.MediaItem is Episode && ((Episode)p.MediaItem).SeasonId == mediaItemId).Select(p => p.FilePath).ToListAsync());

            case TvShow:
                return LocalSource(item, LocalMediaSourceDto.TvShow, null, null, mediaItemId, await GetEpisodeFilePathsForShowAsync(mediaItemId));

            default:
                return null;
        }
    }

    private static LocalMediaSourceDto LocalSource(MediaItem item, string kind, int? seasonNumber, int? episodeNumber, Guid? tvShowId, List<string> filePaths) =>
        new(item.Id, kind, seasonNumber, episodeNumber, filePaths)
        {
            TvShowId = tvShowId,
            LastMetadataRefresh = item.LastMetadataRefresh,
            PosterUrl = item.OriginalPosterUrl,
            BackgroundUrl = item.BackgroundUrl,
            LogoUrl = item.LogoUrl,
            LockedFields = item.LockedFields.ToList()
        };

    public async Task<List<LocalMediaSourceDto>> GetLibraryLocalMediaSourcesAsync(Guid libraryId)
    {
        var items = await _context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.SupportsMetadataEnrichment)
            .Where(m => m.LibraryId == libraryId && m.MissingSince == null)
            .Select(m => new
            {
                m.Id,
                m.LastMetadataRefresh,
                m.OriginalPosterUrl,
                m.BackgroundUrl,
                m.LogoUrl,
                m.LockedFields,
                Kind = m is Movie ? LocalMediaSourceDto.Movie
                    : m is TvShow ? LocalMediaSourceDto.TvShow
                    : m is Season ? LocalMediaSourceDto.Season
                    : m is Episode ? LocalMediaSourceDto.Episode
                    : null,
                SeasonNumber = m is Season ? (int?)((Season)m).SeasonNumber
                    : m is Episode ? (int?)((Episode)m).Season.SeasonNumber
                    : null,
                EpisodeNumber = m is Episode ? (int?)((Episode)m).EpisodeNumber : null,
                EndEpisodeNumber = m is Episode ? ((Episode)m).EndEpisodeNumber : null,
                SeasonId = m is Episode ? (Guid?)((Episode)m).SeasonId : null,
                TvShowId = m is Season ? (Guid?)((Season)m).TvShowId
                    : m is Episode ? (Guid?)((Episode)m).Season.TvShowId
                    : null
            })
            .ToListAsync();

        var parts = await _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItem != null && p.MediaItem.LibraryId == libraryId && p.MediaItem.MissingSince == null)
            .Select(p => new { p.MediaItemId, p.FilePath })
            .ToListAsync();

        var pathsByItem = parts
            .Where(p => p.MediaItemId.HasValue)
            .GroupBy(p => p.MediaItemId.GetValueOrDefault())
            .ToDictionary(g => g.Key, g => g.Select(p => p.FilePath).ToList());
        var episodesBySeason = items
            .Where(i => i.SeasonId.HasValue)
            .ToLookup(i => i.SeasonId.GetValueOrDefault(), i => i.Id);
        var episodesByShow = items
            .Where(i => i.Kind == LocalMediaSourceDto.Episode && i.TvShowId.HasValue)
            .ToLookup(i => i.TvShowId.GetValueOrDefault(), i => i.Id);

        List<string> PathsOf(Guid id) => pathsByItem.TryGetValue(id, out var own) ? own : [];

        var sources = new List<LocalMediaSourceDto>(items.Count);
        foreach (var item in items)
        {
            if (item.Kind == null) continue;

            var filePaths = item.Kind switch
            {
                LocalMediaSourceDto.Season => episodesBySeason[item.Id].SelectMany(PathsOf).ToList(),
                LocalMediaSourceDto.TvShow => episodesByShow[item.Id].SelectMany(PathsOf).ToList(),
                _ => PathsOf(item.Id)
            };

            sources.Add(new LocalMediaSourceDto(item.Id, item.Kind, item.SeasonNumber, item.EpisodeNumber, filePaths)
            {
                EndEpisodeNumber = item.EndEpisodeNumber,
                TvShowId = item.Kind == LocalMediaSourceDto.TvShow ? item.Id : item.TvShowId,
                LastMetadataRefresh = item.LastMetadataRefresh,
                PosterUrl = item.OriginalPosterUrl,
                BackgroundUrl = item.BackgroundUrl,
                LogoUrl = item.LogoUrl,
                LockedFields = item.LockedFields
            });
        }

        return sources;
    }

    public async Task ClearMetadataRefreshAsync(IReadOnlyCollection<Guid> mediaItemIds)
    {
        foreach (var chunk in mediaItemIds.Chunk(500))
        {
            await _context.MediaItems
                .Where(m => chunk.Contains(m.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastMetadataRefresh, (DateTime?)null));
        }
    }

    public Task<Vora.Application.Media.Dtos.MediaMatchInfoDto?> GetMediaMatchInfoAsync(Guid mediaItemId) =>
        _context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.HasProviderIdentity)
            .Where(m => m.Id == mediaItemId)
            .Select(m => new Vora.Application.Media.Dtos.MediaMatchInfoDto
            {
                TmdbId = m.TmdbId,
                ImdbId = m.ImdbId,
                Title = m.Title,
                Year = m.ReleaseDate != null ? m.ReleaseDate.Value.Year : (int?)null,
                MediaType = m is Movie ? "Movie" : "TvShow"
            })
            .FirstOrDefaultAsync();

    public async Task<List<Guid>> GetMediaIdsByExternalIdsAsync(List<string> tmdbIds, List<string> imdbIds)
    {
        return await _context.MediaItems
            .AsNoTracking()
            .Where(m =>
                (m.TmdbId != null && tmdbIds.Contains(m.TmdbId)) ||
                (m.ImdbId != null && imdbIds.Contains(m.ImdbId)))
            .Select(m => m.Id)
            .ToListAsync();
    }

    public async Task<Vora.Application.Media.Dtos.CollectionMatchCandidatesDto> GetCollectionMatchCandidatesAsync(Guid? libraryId)
    {
        var movies = await _context.Set<Movie>()
            .AsNoTracking()
            .Where(m => libraryId == null || m.LibraryId == libraryId)
            .Select(m => new Vora.Application.Media.Dtos.MediaTitleCandidateDto
            {
                Id = m.Id,
                Title = m.Title,
                Year = m.ReleaseDate != null ? m.ReleaseDate.Value.Year : (int?)null
            })
            .ToListAsync();

        var shows = await _context.Set<TvShow>()
            .AsNoTracking()
            .Where(t => libraryId == null || t.LibraryId == libraryId)
            .Select(t => new Vora.Application.Media.Dtos.MediaTitleCandidateDto
            {
                Id = t.Id,
                Title = t.Title,
                Year = t.ReleaseDate != null ? t.ReleaseDate.Value.Year : (int?)null
            })
            .ToListAsync();

        var seasons = await _context.Set<Season>()
            .AsNoTracking()
            .Where(s => libraryId == null || s.LibraryId == libraryId)
            .Select(s => new Vora.Application.Media.Dtos.SeasonMatchCandidateDto
            {
                Id = s.Id,
                TvShowId = s.TvShowId,
                SeasonNumber = s.SeasonNumber
            })
            .ToListAsync();

        return new Vora.Application.Media.Dtos.CollectionMatchCandidatesDto
        {
            Movies = movies,
            Shows = shows,
            Seasons = seasons
        };
    }

    public async Task<Dictionary<Guid, Vora.Application.Media.Dtos.SeasonShowInfoDto>> GetSeasonShowInfoAsync(IReadOnlyCollection<Guid> seasonIds)
    {
        if (seasonIds.Count == 0) return new Dictionary<Guid, Vora.Application.Media.Dtos.SeasonShowInfoDto>();

        var rows = await _context.Set<Season>()
            .AsNoTracking()
            .Where(s => seasonIds.Contains(s.Id))
            .Select(s => new Vora.Application.Media.Dtos.SeasonShowInfoDto
            {
                SeasonId = s.Id,
                ShowTitle = s.TvShow.Title,
                SeasonNumber = s.SeasonNumber,
                ShowOverview = s.TvShow.Overview
            })
            .ToListAsync();

        return rows.ToDictionary(r => r.SeasonId);
    }

    public async Task<IEnumerable<Guid>> GetAllMediaItemIdsByLibraryAsync(Guid libraryId)
    {
        return await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.LibraryId == libraryId)
            .Select(m => m.Id)
            .ToListAsync();
    }

    public async Task<List<Guid>> GetVideoThumbnailTargetIdsAsync(Guid libraryId, string currentSpriteVersion, bool includeCompleted, DateTime? generatedBefore = null)
    {
        var query = _context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.IsPlayableVideo)
            .Where(m => m.MissingSince == null)
            .Where(m =>
                (m is Movie && m.LibraryId == libraryId) ||
                (m is Episode && ((Episode)m).Season.TvShow.LibraryId == libraryId));

        if (!includeCompleted)
        {
            query = query.Where(m => m.VideoThumbnailSpriteVersion != currentSpriteVersion);
        }
        else if (generatedBefore != null)
        {
            query = query.Where(m => m.VideoThumbnailSpriteVersion != currentSpriteVersion
                || m.LastVideoThumbnailGenerationAt == null
                || m.LastVideoThumbnailGenerationAt < generatedBefore);
        }

        return await query.Select(m => m.Id).ToListAsync();
    }

    public Task<List<SubtitleExtractionTargetDto>> GetSubtitleExtractionTargetsForItemAsync(Guid mediaItemId) =>
        SubtitleTargetQuery(_context.MediaParts.Where(p => p.MediaItemId == mediaItemId)).ToListAsync();

    public Task<List<SubtitleExtractionTargetDto>> GetSubtitleExtractionTargetsForLibraryAsync(Guid libraryId) =>
        SubtitleTargetQuery(_context.MediaParts.Where(p =>
            p.MediaItem != null &&
            p.MediaItem.MissingSince == null &&
            ((p.MediaItem is Movie && p.MediaItem.LibraryId == libraryId) ||
             (p.MediaItem is Episode && ((Episode)p.MediaItem).Season.TvShow.LibraryId == libraryId))))
            .ToListAsync();

    public Task<Guid?> GetPrimaryMediaPartIdAsync(Guid mediaItemId) =>
        _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItemId == mediaItemId)
            .OrderBy(p => p.PartNumber)
            .Select(p => (Guid?)p.Id)
            .FirstOrDefaultAsync();

    // A subtitle provider matches on the SERIES for an episode, plus the season
    // and episode numbers — searching an episode's own title finds nothing.
    public Task<SubtitleSearchFactsDto?> GetSubtitleSearchFactsAsync(Guid mediaItemId) =>
        _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Select(m => new SubtitleSearchFactsDto
            {
                Title = m.Title,
                SeriesTitle = m is Episode ? ((Episode)m).Season.TvShow.Title : null,
                Year = m is Episode
                    ? (((Episode)m).Season.TvShow.ReleaseDate != null ? ((Episode)m).Season.TvShow.ReleaseDate!.Value.Year : (int?)null)
                    : (m.ReleaseDate != null ? m.ReleaseDate.Value.Year : (int?)null),
                ImdbId = m is Episode ? ((Episode)m).Season.TvShow.ImdbId : m.ImdbId,
                TmdbId = m is Episode ? ((Episode)m).Season.TvShow.TmdbId : m.TmdbId,
                SeasonNumber = m is Episode ? ((Episode)m).Season.SeasonNumber : (int?)null,
                EpisodeNumber = m is Episode ? ((Episode)m).EpisodeNumber : (int?)null,
            })
            .FirstOrDefaultAsync();

    public async Task AddSubtitleTrackAsync(MediaSubtitleTrack track)
    {
        await _context.MediaSubtitleTracks.AddAsync(track);
        await _context.SaveChangesAsync();
    }

    public async Task<HashSet<Guid>> GetAllMediaPartIdsAsync() =>
        (await _context.MediaParts.AsNoTracking().Select(p => p.Id).ToListAsync()).ToHashSet();

    private static IQueryable<SubtitleExtractionTargetDto> SubtitleTargetQuery(IQueryable<MediaPart> parts) =>
        parts
            .AsNoTracking()
            .Where(p => p.MediaItemId != null && p.SubtitleTracks.Any())
            .Select(p => new SubtitleExtractionTargetDto
            {
                MediaItemId = p.MediaItemId!.Value,
                MediaPartId = p.Id,
                FilePath = p.FilePath,
                Tracks = p.SubtitleTracks
                    .OrderBy(t => t.StreamIndex)
                    .Select(t => new SubtitleTrackTargetDto { Id = t.Id, StreamIndex = t.StreamIndex, Codec = t.Codec, ExternalFilePath = t.ExternalFilePath, Language = t.Language, IsForced = t.IsForced })
                    .ToList()
            });

    public Task<MediaItem?> GetItemWithPartsForThumbnailsAsync(Guid mediaItemId) =>
        _context.MediaItems
            .Include(m => m.MediaParts)
            .FirstOrDefaultAsync(m => m.Id == mediaItemId);

    public async Task<Vora.Application.Thumbnails.ThumbnailSource?> GetThumbnailSourceAsync(Guid mediaItemId, Guid? partId)
    {
        var parts = await _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItemId == mediaItemId && p.ThumbnailSourcePartId != null)
            .OrderBy(p => p.Id)
            .Select(p => new
            {
                p.Id,
                Source = new Vora.Application.Thumbnails.ThumbnailSource(
                    p.ThumbnailSourcePartId ?? Guid.Empty, p.VideoThumbnailSpriteCount, p.VideoThumbnailSpriteColumns, p.VideoThumbnailWidth, p.VideoThumbnailHeight, p.VideoThumbnailIntervalSeconds)
            })
            .ToListAsync();

        if (parts.Count == 0) return null;
        return (partId is { } wanted ? parts.FirstOrDefault(p => p.Id == wanted) : null)?.Source ?? parts[0].Source;
    }

    public Task<bool> AnyWithSpritesToSplitAsync(string legacyVersion) =>
        SpritesToSplitQuery(legacyVersion).AnyAsync();

    public Task<List<Guid>> GetIdsWithSpritesToSplitAsync(string legacyVersion) =>
        SpritesToSplitQuery(legacyVersion).OrderBy(m => m.Id).Select(m => m.Id).ToListAsync();

    private IQueryable<MediaItem> SpritesToSplitQuery(string legacyVersion) =>
        _context.MediaItems
            .AsNoTracking()
            .Where(m => m.MediaParts.Any(p => p.ThumbnailSourcePartId != null)
                && (m.VideoThumbnailSpriteVersion == legacyVersion
                    || (m.VideoThumbnailSpriteVersion == null && m.MediaParts.All(p => p.ThumbnailSourcePartId != null))));

    public async Task<List<Guid>> GetTopLevelMediaItemIdsByLibraryAsync(Guid libraryId)
    {
        return await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.LibraryId == libraryId && !(m is Episode) && !(m is Season))
            .Select(m => m.Id)
            .ToListAsync();
    }

    public async Task<Vora.Application.Media.Dtos.MarkerDetectionGateDto?> GetMarkerDetectionGateAsync(Guid mediaItemId)
    {
        return await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Select(m => new Vora.Application.Media.Dtos.MarkerDetectionGateDto
            {
                LockedFields = m.LockedFields,
                MarkersAnalyzedAt = m.MarkersAnalyzedAt,
                EnableIntroDetection = m.Library.EnableIntroDetection,
                EnableCreditsDetection = m.Library.EnableCreditsDetection,
                LibraryType = m.Library.Type,
                MarkerSource = m.Library.MarkerSource
            })
            .FirstOrDefaultAsync();
    }

    public async Task<bool> SeasonHasPendingMarkerWorkAsync(Guid seasonId, DateTime? analyzedBefore = null)
    {
        var rows = await _context.Set<Episode>()
            .AsNoTracking()
            .Where(e => e.SeasonId == seasonId && e.MissingSince == null)
            .Select(e => new { e.LockedFields, e.MarkersAnalyzedAt })
            .ToListAsync();

        return rows.Any(r => (r.MarkersAnalyzedAt == null || r.MarkersAnalyzedAt < analyzedBefore) && !AreMarkersLocked(r.LockedFields));
    }

    private static bool AreMarkersLocked(List<string>? lockedFields) =>
        lockedFields != null && lockedFields.Contains("Markers", StringComparer.OrdinalIgnoreCase);

    public async Task<List<Guid>> GetMarkerDetectionTargetIdsAsync(Guid libraryId, DateTime? analyzedBefore = null)
    {
        var movies = await _context.Set<Movie>()
            .AsNoTracking()
            .Where(m => m.LibraryId == libraryId && m.MissingSince == null && (m.MarkersAnalyzedAt == null || m.MarkersAnalyzedAt < analyzedBefore))
            .Select(m => new { m.Id, m.LockedFields })
            .ToListAsync();

        var episodes = await _context.Set<Episode>()
            .AsNoTracking()
            .Where(e => e.Season.TvShow.LibraryId == libraryId && e.MissingSince == null && (e.MarkersAnalyzedAt == null || e.MarkersAnalyzedAt < analyzedBefore))
            .Select(e => new { ShowId = e.Season.TvShowId, e.LockedFields })
            .ToListAsync();

        return movies.Where(m => !AreMarkersLocked(m.LockedFields)).Select(m => m.Id)
            .Concat(episodes.Where(e => !AreMarkersLocked(e.LockedFields)).Select(e => e.ShowId).Distinct())
            .ToList();
    }

    public Task<List<Guid>> GetFileAnalysisTargetIdsAsync(Guid libraryId) =>
        _context.MediaItems
            .AsNoTracking()
            .Where(m => m.LibraryId == libraryId && m.MissingSince == null && m.MediaParts.Any(p => p.LastAnalyzedAt == null))
            .Select(m => m.Id)
            .ToListAsync();

    public Task<List<Vora.Application.Media.Dtos.PartFileStateDto>> GetLibraryPartFileStatesAsync(Guid libraryId) =>
        _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItem != null && p.MediaItem.LibraryId == libraryId && p.MediaItem.MissingSince == null)
            .Select(p => new Vora.Application.Media.Dtos.PartFileStateDto
            {
                PartId = p.Id,
                FilePath = p.FilePath,
                FileSizeBytes = p.FileSizeBytes,
                LastAnalyzedAt = p.LastAnalyzedAt,
                ExternalSubtitlePaths = p.SubtitleTracks
                    .Where(t => t.ExternalFilePath != null && !t.IsDownloaded)
                    .Select(t => t.ExternalFilePath ?? string.Empty)
                    .ToList()
            })
            .ToListAsync();

    public async Task MarkPartsChangedOnDiskAsync(IReadOnlyCollection<Guid> partIds)
    {
        if (partIds.Count == 0) return;

        var parts = await _context.MediaParts.Where(p => partIds.Contains(p.Id)).ToListAsync();
        foreach (var part in parts) part.LastAnalyzedAt = null;
        await _context.SaveChangesAsync();
    }

    public async Task SetPartFileSizesAsync(IReadOnlyDictionary<Guid, long> sizes)
    {
        if (sizes.Count == 0) return;

        var ids = sizes.Keys.ToList();
        var parts = await _context.MediaParts.Where(p => ids.Contains(p.Id)).ToListAsync();
        foreach (var part in parts) part.FileSizeBytes = sizes[part.Id];
        await _context.SaveChangesAsync();
    }

    public async Task<Vora.Application.Media.Dtos.SilenceDetectionInputsDto?> GetSilenceDetectionInputsAsync(Guid mediaItemId)
    {
        return await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Select(m => new Vora.Application.Media.Dtos.SilenceDetectionInputsDto
            {
                FilePaths = m.MediaParts.Select(p => p.FilePath).ToList(),
                Duration = m.Analysis.Duration,
                HasMidCreditsStinger = m.HasMidCreditsStinger,
                HasPostCreditsStinger = m.HasPostCreditsStinger
            })
            .FirstOrDefaultAsync();
    }

    public async Task<List<Vora.Application.Media.Dtos.FingerprintInputDto>> GetSeasonFingerprintInputsAsync(Guid seasonId)
    {
        return await _context.Set<Episode>()
            .AsNoTracking()
            .Where(e => e.SeasonId == seasonId)
            .Select(e => new Vora.Application.Media.Dtos.FingerprintInputDto
            {
                MediaItemId = e.Id,
                FilePath = e.MediaParts.Select(p => p.FilePath).FirstOrDefault(),
                Duration = e.Analysis.Duration
            })
            .ToListAsync();
    }

    public async Task<Dictionary<Guid, Vora.Application.Media.Dtos.StoredAudioFingerprintDto>> GetAudioFingerprintsForEpisodesAsync(IReadOnlyCollection<Guid> mediaItemIds)
    {
        return await _context.Set<MediaItemAudioFingerprint>()
            .AsNoTracking()
            .Where(f => mediaItemIds.Contains(f.MediaItemId))
            .ToDictionaryAsync(
                f => f.MediaItemId,
                f => new Vora.Application.Media.Dtos.StoredAudioFingerprintDto
                {
                    HeadFingerprint = f.HeadFingerprint,
                    HeadPointDurationSeconds = f.HeadPointDurationSeconds,
                    FileIdentity = f.FileIdentity
                });
    }

    public async Task SaveAudioFingerprintAsync(Guid mediaItemId, byte[] headFingerprint, double headPointDurationSeconds, string fileIdentity)
    {
        var existing = await _context.Set<MediaItemAudioFingerprint>()
            .FirstOrDefaultAsync(f => f.MediaItemId == mediaItemId);

        if (existing == null)
        {
            _context.Set<MediaItemAudioFingerprint>().Add(new MediaItemAudioFingerprint
            {
                Id = Guid.NewGuid(),
                MediaItemId = mediaItemId,
                HeadFingerprint = headFingerprint,
                HeadPointDurationSeconds = headPointDurationSeconds,
                FileIdentity = fileIdentity,
                AnalyzedAt = DateTime.UtcNow
            });
        }
        else
        {
            existing.HeadFingerprint = headFingerprint;
            existing.HeadPointDurationSeconds = headPointDurationSeconds;
            existing.FileIdentity = fileIdentity;
            existing.AnalyzedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();
    }

    public async Task<List<string>> GetMediaFilePathsAsync(Guid mediaItemId)
    {
        return await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .SelectMany(m => m.MediaParts.Select(p => p.FilePath))
            .ToListAsync();
    }

    public async Task<T?> GetProjectedAsync<T>(Guid id, Expression<Func<MediaItem, T>> projection, bool hasAllAccess = true, List<Guid>? allowedLibs = null, List<string>? allowedMovieRatings = null, List<string>? allowedTvRatings = null, bool blockUnrated = false)
    {
        var query = _context.MediaItems.AsNoTracking().AsSplitQuery().Where(m => m.Id == id);
        query = query.ApplyAccessFilters(hasAllAccess, allowedLibs ?? new List<Guid>(), allowedMovieRatings ?? new List<string>(), allowedTvRatings ?? new List<string>(), blockUnrated);

        if (!hasAllAccess && allowedLibs != null) query = query.Where(m => allowedLibs.Contains(m.LibraryId));

        return await query.Select(projection).FirstOrDefaultAsync();
    }

    public async Task<MediaDetailsLoad?> GetMediaDetailsAsync(Guid id, Guid? profileId, bool hasAllAccess = true, List<Guid>? allowedLibs = null, List<string>? allowedMovieRatings = null, List<string>? allowedTvRatings = null, bool blockUnrated = false)
    {
        var details = await GetProjectedAsync(id, MediaDetailsVM.Fields, hasAllAccess, allowedLibs, allowedMovieRatings, allowedTvRatings, blockUnrated);
        if (details == null) return null;

        var json = await _context.Database
            .SqlQueryRaw<string>(MediaDetailsQuery.Sql, MediaDetailsQuery.Parameters(details, profileId))
            .ToListAsync();
        var held = MediaDetailsQuery.Fill(details, json.Single(), profileId.HasValue);
        return new MediaDetailsLoad(details, held);
    }

    internal static IQueryable<MediaItem> TitlesInLibrary(IQueryable<MediaItem> items, Guid libraryId) =>
        items.Where(m => m.LibraryId == libraryId).Where(MediaCapabilities.IsListedInItsLibrary);

    public async Task<List<LibraryItemVM>> GetLibraryItemsAsync(Guid libraryId, Guid? profileId, bool hasAllAccess, List<Guid> allowedLibs, List<string> allowedMovieRatings, List<string> allowedTvRatings, bool blockUnrated)
    {
        var query = _context.MediaItems.AsNoTracking().AsSplitQuery()
            .ApplyAccessFilters(hasAllAccess, allowedLibs, allowedMovieRatings, allowedTvRatings, blockUnrated);

        if (!hasAllAccess) query = query.Where(m => allowedLibs.Contains(m.LibraryId));

        return await TitlesInLibrary(query, libraryId)
            .Select(LibraryItemVM.ProjectionFor(profileId, _context.UserMediaStates, _context.UserMediaRatings)
                .Assign(vm => vm.Networks, LibraryItemVM.NetworkNames(_context.Set<TvShow>())))
            .ToListAsync();
    }

    public async Task<IEnumerable<T>> GetAllProjectedAsync<T>(Expression<Func<MediaItem, T>> projection, Guid? libraryId = null, string? libraryType = null, bool hasAllAccess = true, List<Guid>? allowedLibs = null, List<string>? allowedMovieRatings = null, List<string>? allowedTvRatings = null, bool blockUnrated = false)
    {
        var query = _context.MediaItems.AsNoTracking().AsSplitQuery();
        query = query.ApplyAccessFilters(hasAllAccess, allowedLibs ?? new List<Guid>(), allowedMovieRatings ?? new List<string>(), allowedTvRatings ?? new List<string>(), blockUnrated);

        if (!hasAllAccess && allowedLibs != null) query = query.Where(m => allowedLibs.Contains(m.LibraryId));

        if (libraryId.HasValue) query = TitlesInLibrary(query, libraryId.Value);

        if (!string.IsNullOrEmpty(libraryType))
        {
            if (libraryType == "Movie") query = query.OfType<Movie>();
            else if (libraryType == "TvShow") query = query.OfType<TvShow>();
            else if (libraryType == "Season") query = query.OfType<Season>();
            else if (libraryType == "Episode") query = query.OfType<Episode>();
        }

        return await query.OrderBy(m => m is TvShow ? 0 : m is Movie ? 0 : m is Season ? 1 : 2).Select(projection).ToListAsync();
    }

    public async Task<MediaItem?> GetForAnalysisAsync(Guid id)
    {
        return await _context.MediaItems
            .Include(m => m.Analysis)
            .Include(m => m.MediaParts)
                .ThenInclude(p => p.AudioTracks)
            .Include(m => m.MediaParts)
                .ThenInclude(p => p.VideoTracks)
            .Include(m => m.MediaParts)
                .ThenInclude(p => p.SubtitleTracks)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.Id == id);
    }

    public async Task<MediaItem?> GetForPosterOverlayAsync(Guid id)
    {
        return await _context.MediaItems
            .AsNoTracking()
            .Include(m => m.Analysis)
            .Include(m => m.MediaParts)
                .ThenInclude(p => p.AudioTracks)
            .Include(m => m.MediaParts)
                .ThenInclude(p => p.VideoTracks)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.Id == id);
    }

    public async Task<MediaItem?> GetForMetadataSyncAsync(Guid id)
    {
        return await _context.MediaItems
            .Include(m => m.Analysis)
            .Include(m => m.MediaParts)
            .Include(m => m.Library)
            .Include(m => m.Genres)
            .Include(m => m.Cast).ThenInclude(c => c.Actor)
            .Include(m => m.Collections)
            .Include(m => m.ProductionCompanies)
            .Include(m => m.OriginCountries)
            .Include(m => m.Videos)
            .Include(m => ((TvShow)m).Networks)
            .Include(m => ((TvShow)m).Seasons)
            .Include(m => ((Season)m).TvShow)
            .Include(m => ((Episode)m).Season).ThenInclude(s => s.TvShow).ThenInclude(t => t.Cast).ThenInclude(c => c.Actor)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.Id == id);
    }

    public async Task<MediaItem?> GetForVideosSyncAsync(Guid id)
    {
        return await _context.MediaItems
            .Include(m => m.Library)
            .Include(m => m.Videos)
            .Include(m => ((Season)m).TvShow)
            .FirstOrDefaultAsync(m => m.Id == id);
    }

    public async Task<IReadOnlyList<Guid>> GetLinkedVideoOwnerIdsAsync(Guid libraryId)
    {
        return await _context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.HasLinkedVideos)
            .Where(m => m.LibraryId == libraryId && m.MissingSince == null)
            .OrderBy(m => m.SortTitle ?? m.Title)
            .ThenBy(m => m.Id)
            .Select(m => m.Id)
            .ToListAsync();
    }

    public async Task<List<MediaItem>> GetShowChildrenForMetadataResetAsync(Guid tvShowId)
    {
        var seasons = await _context.Set<Season>()
            .Include(s => s.Genres)
            .Include(s => s.Cast)
            .Include(s => s.ProductionCompanies)
            .Include(s => s.OriginCountries)
            .Include(s => s.Videos)
            .Where(s => s.TvShowId == tvShowId)
            .AsSplitQuery()
            .ToListAsync();

        var episodes = await _context.Set<Episode>()
            .Include(e => e.Season)
            .Include(e => e.MediaParts)
            .Include(e => e.Genres)
            .Include(e => e.Cast)
            .Include(e => e.ProductionCompanies)
            .Include(e => e.OriginCountries)
            .Include(e => e.Videos)
            .Where(e => e.Season.TvShowId == tvShowId)
            .AsSplitQuery()
            .ToListAsync();

        return [.. seasons, .. episodes];
    }

    // Tracks are deliberately out of scope here, as they already are for ratings.
    // Nothing in the generic metadata pipeline can enrich one: the providers
    // answer for movies, shows and seasons, so a track's LastMetadataRefresh is
    // never stamped and it matches "missing" forever. A music library therefore
    // re-walked every track on every scan, asking providers that had nothing to
    // say about them. Music metadata and artwork come from MusicManager instead.
    public async Task<IEnumerable<Guid>> GetMediaIdsMissingMetadataAsync(Guid libraryId)
    {
        return await _context.MediaItems
            .Where(MediaCapabilities.SupportsMetadataEnrichment)
            .Where(m => m.LibraryId == libraryId &&
                (
                    m.LastMetadataRefresh == null
                    ||
                    (m is Season && (m.PosterUrl == null || m.PosterUrl == ""))
                    ||
                    (m is TvShow && ((TvShow)m).Seasons.Any(s => s.MissingSince == null && (s.PosterUrl == null || s.PosterUrl == "")))
                ))
            .OrderBy(m => m is TvShow ? 0 : m is Movie ? 0 : m is Season ? 1 : 2)
            .Select(m => m.Id)
            .ToListAsync();
    }

    // Same exclusion: a track's cover art lives on its Album, so PosterUrl on the
    // track itself is always null and every track looked permanently un-arted.
    public async Task<IEnumerable<Guid>> GetEnrichableMediaIdsAsync(Guid libraryId, DateTime? fullyRefreshedBefore = null, DateTime? ratingsCheckedBefore = null)
    {
        var query = _context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.SupportsMetadataEnrichment)
            .Where(m => m.LibraryId == libraryId && m.MissingSince == null && !(m is Episode) && !(m is Season));

        if (fullyRefreshedBefore != null)
        {
            query = query.Where(m => m.FullyRefreshedAt == null || m.FullyRefreshedAt < fullyRefreshedBefore);
        }

        if (ratingsCheckedBefore != null)
        {
            query = query.Where(m => m.RatingsCheckedAt == null || m.RatingsCheckedAt < ratingsCheckedBefore);
        }

        return await query.Select(m => m.Id).ToListAsync();
    }

    public Task MarkFullyRefreshedAsync(Guid mediaItemId) =>
        _context.MediaItems
            .Where(m => m.Id == mediaItemId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.FullyRefreshedAt, DateTime.UtcNow));

    public async Task<IEnumerable<Guid>> GetMediaIdsMissingArtworkAsync(Guid libraryId)
    {
        return await _context.MediaItems
            .Where(MediaCapabilities.SupportsMetadataEnrichment)
            .Where(m => m.LibraryId == libraryId && m.PosterUrl == null)
            .Select(m => m.Id)
            .ToListAsync();
    }

    public async Task<IEnumerable<Guid>> GetMediaIdsMissingRatingsAsync(Guid libraryId, IReadOnlyDictionary<string, string>? ratingSourceNames = null, IReadOnlySet<string>? switchedOffProviderIds = null)
    {
        var providers = await _context.MediaLibraries
            .AsNoTracking()
            .Where(l => l.Id == libraryId)
            .Select(l => new { l.ThirdPartyRating1ProviderId, l.ThirdPartyRating2ProviderId })
            .FirstOrDefaultAsync();
        if (providers == null) return Array.Empty<Guid>();

        var wantsRating1 = IsWanted(providers.ThirdPartyRating1ProviderId, switchedOffProviderIds);
        var wantsRating2 = IsWanted(providers.ThirdPartyRating2ProviderId, switchedOffProviderIds);
        if (!wantsRating1 && !wantsRating2) return Array.Empty<Guid>();

        // Skip items we already consulted the provider for recently and that still
        // came back empty — the provider simply has no score for them, so re-asking
        // every night just burns the (small) daily quota. They become eligible again
        // after the recheck window in case a score appears later.
        var recheckCutoff = DateTime.UtcNow.AddDays(-RatingsRecheckDays);
        var source1 = SourceNameOf(providers.ThirdPartyRating1ProviderId, ratingSourceNames);
        var source2 = SourceNameOf(providers.ThirdPartyRating2ProviderId, ratingSourceNames);

        return await _context.MediaItems
            .Where(MediaCapabilities.HasProviderIdentity)
            .Where(m => m.LibraryId == libraryId
                && ((wantsRating1 && (m.ThirdPartyRating1 == null || (source1 != null && m.ThirdPartyRating1Name != source1)))
                    || (wantsRating2 && (m.ThirdPartyRating2 == null || (source2 != null && m.ThirdPartyRating2Name != source2))))
                && (m.RatingsCheckedAt == null || m.RatingsCheckedAt < recheckCutoff))
            .Select(m => m.Id)
            .ToListAsync();
    }

    private static bool IsWanted(string? providerId, IReadOnlySet<string>? switchedOffProviderIds) =>
        !string.IsNullOrWhiteSpace(providerId) && switchedOffProviderIds?.Contains(providerId) != true;

    private static string? SourceNameOf(string? providerId, IReadOnlyDictionary<string, string>? ratingSourceNames) =>
        providerId != null && ratingSourceNames != null && ratingSourceNames.TryGetValue(providerId, out var name) ? name : null;

    private static readonly Expression<Func<Episode, bool>> FoundByAnIdOfItsOwn =
        e => (e.ImdbId != null && e.ImdbId != "") || (e.TvdbId != null && e.TvdbId != "");

    public async Task<IReadOnlyList<(Guid ShowId, Guid EpisodeId)>> GetEpisodeIdsToRateAsync(Guid libraryId, bool missingOnly, DateTime? checkedBefore = null, IReadOnlySet<string>? switchedOffProviderIds = null)
    {
        var providers = await _context.MediaLibraries
            .AsNoTracking()
            .Where(l => l.Id == libraryId)
            .Select(l => new { l.ThirdPartyRating1ProviderId, l.ThirdPartyRating2ProviderId })
            .FirstOrDefaultAsync();
        if (providers == null) return [];

        var wantsRating1 = IsWanted(providers.ThirdPartyRating1ProviderId, switchedOffProviderIds);
        var wantsRating2 = IsWanted(providers.ThirdPartyRating2ProviderId, switchedOffProviderIds);
        if (!wantsRating1 && !wantsRating2) return [];

        var episodes = _context.Set<Episode>()
            .AsNoTracking()
            .Where(e => e.LibraryId == libraryId && e.MissingSince == null)
            .Where(FoundByAnIdOfItsOwn);

        if (missingOnly)
        {
            var recheckCutoff = DateTime.UtcNow.AddDays(-RatingsRecheckDays);
            episodes = episodes.Where(e => ((wantsRating1 && e.ThirdPartyRating1 == null) || (wantsRating2 && e.ThirdPartyRating2 == null))
                && (e.RatingsCheckedAt == null || e.RatingsCheckedAt < recheckCutoff));
        }

        if (checkedBefore != null)
        {
            episodes = episodes.Where(e => e.RatingsCheckedAt == null || e.RatingsCheckedAt < checkedBefore);
        }

        var rows = await episodes
            .OrderBy(e => e.Season.TvShow.SortTitle ?? e.Season.TvShow.Title)
            .ThenBy(e => e.Season.TvShowId)
            .ThenBy(e => e.Season.SeasonNumber)
            .ThenBy(e => e.EpisodeNumber)
            .Select(e => new { e.Season.TvShowId, e.Id })
            .ToListAsync();

        return rows.Select(row => (row.TvShowId, row.Id)).ToList();
    }

    public Task<MediaItem?> GetForRatingsRefreshAsync(Guid id) =>
        _context.MediaItems
            .Include(m => m.Library)
            .Include(m => ((Episode)m).Season).ThenInclude(s => s.TvShow)
            .Include(m => ((Season)m).TvShow)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.Id == id);

    public async Task<MediaItem?> GetForBasicUpdateAsync(Guid id)
    {
        return await _context.MediaItems.FirstOrDefaultAsync(m => m.Id == id);
    }

    public async Task ReplaceMarkersAsync(Guid mediaItemId, IEnumerable<MediaItemMarker> markers, bool markAnalyzed = true)
    {
        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            await _context.Set<MediaItemMarker>()
                .Where(m => m.MediaItemId == mediaItemId)
                .ExecuteDeleteAsync();

            var fresh = markers
                .Select(m => new MediaItemMarker
                {
                    MediaItemId = mediaItemId,
                    Type = m.Type,
                    Start = m.Start,
                    End = m.End,
                    Order = m.Order,
                    Origin = m.Origin,
                    SharedAt = m.SharedAt
                })
                .ToList();

            if (fresh.Count > 0)
            {
                await _context.Set<MediaItemMarker>().AddRangeAsync(fresh);
                await _context.SaveChangesAsync();
            }

            if (markAnalyzed)
            {
                await _context.Set<MediaItem>()
                    .Where(m => m.Id == mediaItemId)
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.MarkersAnalyzedAt, DateTime.UtcNow));
            }

            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<int> RemoveLibraryMarkersAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var items = await _context.MediaItems
            .AsNoTracking()
            .Where(m =>
                (m is Movie && m.LibraryId == libraryId) ||
                (m is Episode && ((Episode)m).Season.TvShow.LibraryId == libraryId))
            .Select(m => new { m.Id, m.LockedFields })
            .ToListAsync(cancellationToken);

        var unlocked = items
            .Where(i => !i.LockedFields.Contains("Markers", StringComparer.OrdinalIgnoreCase))
            .Select(i => i.Id)
            .ToList();

        var removed = 0;
        foreach (var chunk in unlocked.Chunk(1000))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var tx = await _context.Database.BeginTransactionAsync(cancellationToken);
            removed += await _context.Set<MediaItemMarker>()
                .Where(m => chunk.Contains(m.MediaItemId))
                .ExecuteDeleteAsync(cancellationToken);
            await _context.MediaItems
                .Where(m => chunk.Contains(m.Id))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.MarkersAnalyzedAt, (DateTime?)null)
                    .SetProperty(m => m.OnlineMarkersCheckedAt, (DateTime?)null), cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        return removed;
    }

    public Task<OnlineMarkerTargetDto?> GetOnlineMarkerTargetAsync(Guid mediaItemId) =>
        _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Select(m => new OnlineMarkerTargetDto
            {
                MediaItemId = m.Id,
                IsEpisode = m is Episode,
                IsMovie = m is Movie,
                ExternalIds = new RemoteExternalIdsDto
                {
                    TmdbId = m is Episode ? ((Episode)m).Season.TvShow.TmdbId : m.TmdbId,
                    TvdbId = m is Episode ? ((Episode)m).Season.TvShow.TvdbId : m.TvdbId,
                    ImdbId = m is Episode ? ((Episode)m).Season.TvShow.ImdbId : m.ImdbId,
                },
                EpisodeIds = m is Episode ? new RemoteExternalIdsDto { TmdbId = m.TmdbId, TvdbId = m.TvdbId, ImdbId = m.ImdbId } : null,
                SeasonNumber = m is Episode ? ((Episode)m).Season.SeasonNumber : (int?)null,
                EpisodeNumber = m is Episode ? ((Episode)m).EpisodeNumber : (int?)null,
                EndEpisodeNumber = m is Episode ? ((Episode)m).EndEpisodeNumber : null,
                Duration = m.Analysis.Duration,
                FilePath = m.MediaParts.OrderBy(p => p.PartNumber).ThenBy(p => p.FilePath).Select(p => p.FilePath).FirstOrDefault(),
                EpisodeOrder = m.Library.EpisodeOrder,
                MarkerSource = m.Library.MarkerSource,
                FindMarkersOnPlayback = m.Library.FindMarkersOnPlayback,
                EnableIntroDetection = m.Library.EnableIntroDetection,
                EnableCreditsDetection = m.Library.EnableCreditsDetection,
                LibraryType = m.Library.Type,
                LockedFields = m.LockedFields,
                OnlineMarkersCheckedAt = m.OnlineMarkersCheckedAt
            })
            .FirstOrDefaultAsync();

    public async Task<List<Guid>> GetOnlineMarkerSyncTargetIdsAsync(Guid? libraryId, DateTime? checkedBefore)
    {
        var rows = await _context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.IsPlayableVideo)
            .Where(m => m.MissingSince == null)
            .Where(m => m.Analysis != null && m.Analysis.Duration != null)
            .Where(m => m.Library.MarkerSource == MarkerSource.OnlinePreferred || m.Library.MarkerSource == MarkerSource.OnlineOnly)
            .Where(m => m.Library.EnableIntroDetection || m.Library.EnableCreditsDetection)
            .Where(m => libraryId == null || m.LibraryId == libraryId)
            .Where(m => m.OnlineMarkersCheckedAt == null || (checkedBefore != null && m.OnlineMarkersCheckedAt < checkedBefore))
            .OrderBy(m => m.OnlineMarkersCheckedAt != null)
            .ThenBy(m => m.OnlineMarkersCheckedAt)
            .ThenByDescending(m => m.AddedAt)
            .Select(m => new { m.Id, m.LockedFields, m.Library.Type })
            .ToListAsync();

        return rows
            .Where(r => r.Type.DetectsMarkers() && !AreMarkersLocked(r.LockedFields))
            .Select(r => r.Id)
            .ToList();
    }

    public async Task<List<Guid>> GetSeasonEpisodesToLookUpOnlineAsync(Guid seasonId, DateTime? askedBefore)
    {
        var rows = await _context.Set<Episode>()
            .AsNoTracking()
            .Where(e => e.SeasonId == seasonId && e.MissingSince == null)
            .Where(e => e.OnlineMarkersCheckedAt == null || (askedBefore != null && e.OnlineMarkersCheckedAt < askedBefore))
            .Select(e => new { e.Id, e.LockedFields })
            .ToListAsync();

        return rows.Where(r => !AreMarkersLocked(r.LockedFields)).Select(r => r.Id).ToList();
    }

    public Task SetOnlineMarkersCheckedAtAsync(Guid mediaItemId, DateTime checkedAt) =>
        _context.MediaItems
            .Where(m => m.Id == mediaItemId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.OnlineMarkersCheckedAt, checkedAt));

    public Task SetMarkersAnalyzedAtAsync(Guid mediaItemId, DateTime analyzedAt) =>
        _context.MediaItems
            .Where(m => m.Id == mediaItemId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.MarkersAnalyzedAt, analyzedAt));

    public Task SetSeasonMarkersAnalyzedAtAsync(Guid seasonId, DateTime analyzedAt) =>
        _context.Set<Episode>()
            .Where(e => e.SeasonId == seasonId && e.MarkersAnalyzedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.MarkersAnalyzedAt, analyzedAt));

    public async Task<int> RemoveOnlineEndMarkersFromEpisodeRangesAsync()
    {
        var found = await _context.Set<MediaItemMarker>()
            .Where(k => k.Origin == MarkerOrigin.Online && k.Type != MarkerType.Intro && k.Type != MarkerType.Recap)
            .Where(k => k.MediaItem is Episode && ((Episode)k.MediaItem).EndEpisodeNumber > ((Episode)k.MediaItem).EpisodeNumber)
            .OrderBy(k => k.MediaItemId)
            .ThenBy(k => k.Id)
            .Select(k => new { k.Id, k.MediaItemId, k.MediaItem.LockedFields })
            .ToListAsync();
        var misplaced = found.Where(k => !AreMarkersLocked(k.LockedFields)).ToList();
        if (misplaced.Count == 0) return 0;

        foreach (var chunk in misplaced.Chunk(500))
        {
            var markerIds = chunk.Select(k => k.Id).ToList();
            await _context.Set<MediaItemMarker>().Where(k => markerIds.Contains(k.Id)).ExecuteDeleteAsync();
        }

        var itemIds = misplaced.Select(k => k.MediaItemId).Distinct().ToList();
        foreach (var chunk in itemIds.Chunk(500))
        {
            var ids = chunk.ToList();
            await _context.MediaItems.Where(m => ids.Contains(m.Id)).ExecuteUpdateAsync(s => s.SetProperty(m => m.MarkersAnalyzedAt, (DateTime?)null));
        }
        return itemIds.Count;
    }

    public Task<List<MarkerShareCandidateDto>> GetMarkersToShareAsync(int take) =>
        _context.Set<MediaItemMarker>()
            .AsNoTracking()
            .Where(k => k.SharedAt == null && k.Origin == MarkerOrigin.Manual && k.Type != MarkerType.CreditsScene)
            .Where(MediaCapabilities.IsPlayableVideo.On((MediaItemMarker k) => k.MediaItem))
            .Where(k => k.MediaItem.MissingSince == null)
            .Where(k => !(k.MediaItem is Episode) || ((Episode)k.MediaItem).EndEpisodeNumber == null || ((Episode)k.MediaItem).EndEpisodeNumber <= ((Episode)k.MediaItem).EpisodeNumber)
            .Where(k => k.MediaItem.Library.MarkerSource == MarkerSource.OnlinePreferred || k.MediaItem.Library.MarkerSource == MarkerSource.OnlineOnly)
            .OrderBy(k => k.MediaItemId)
            .ThenBy(k => k.Id)
            .Take(take)
            .Select(k => new MarkerShareCandidateDto
            {
                MarkerId = k.Id,
                MediaItemId = k.MediaItemId,
                Type = k.Type,
                Start = k.Start,
                End = k.End,
                Title = new MarkerTitleDto
                {
                    IsEpisode = k.MediaItem is Episode,
                    ExternalIds = new RemoteExternalIdsDto
                    {
                        TmdbId = k.MediaItem is Episode ? ((Episode)k.MediaItem).Season.TvShow.TmdbId : k.MediaItem.TmdbId,
                        TvdbId = k.MediaItem is Episode ? ((Episode)k.MediaItem).Season.TvShow.TvdbId : k.MediaItem.TvdbId,
                        ImdbId = k.MediaItem is Episode ? ((Episode)k.MediaItem).Season.TvShow.ImdbId : k.MediaItem.ImdbId,
                    },
                    EpisodeIds = k.MediaItem is Episode ? new RemoteExternalIdsDto { TmdbId = k.MediaItem.TmdbId, TvdbId = k.MediaItem.TvdbId, ImdbId = k.MediaItem.ImdbId } : null,
                    SeasonNumber = k.MediaItem is Episode ? ((Episode)k.MediaItem).Season.SeasonNumber : (int?)null,
                    EpisodeNumber = k.MediaItem is Episode ? ((Episode)k.MediaItem).EpisodeNumber : (int?)null,
                    Duration = k.MediaItem.Analysis.Duration,
                    EpisodeOrder = k.MediaItem.Library.EpisodeOrder
                }
            })
            .ToListAsync();

    public async Task MarkMarkersSharedAsync(IReadOnlyCollection<MarkerShareCandidateDto> markers, DateTime sharedAt)
    {
        foreach (var marker in markers)
        {
            await _context.Set<MediaItemMarker>()
                .Where(k => k.MediaItemId == marker.MediaItemId && k.Type == marker.Type && k.Start == marker.Start && k.End == marker.End)
                .Where(k => k.Origin == MarkerOrigin.Manual && k.SharedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(k => k.SharedAt, sharedAt));
        }
    }

    public Task TreatMarkersAsDetectedAsync(Guid mediaItemId) =>
        _context.Set<MediaItemMarker>()
            .Where(k => k.MediaItemId == mediaItemId && k.Origin != MarkerOrigin.Detected)
            .ExecuteUpdateAsync(s => s.SetProperty(k => k.Origin, MarkerOrigin.Detected));

    public async Task<List<MediaItemMarker>> GetMarkersForSeasonAsync(Guid seasonId)
    {
        return await _context.Set<MediaItemMarker>()
            .AsNoTracking()
            .Where(m => _context.Set<Episode>().Any(e => e.SeasonId == seasonId && e.Id == m.MediaItemId))
            .ToListAsync();
    }

    public async Task<List<MediaItemMarker>> GetMarkersAsync(Guid mediaItemId)
    {
        return await _context.Set<MediaItemMarker>()
            .AsNoTracking()
            .Where(m => m.MediaItemId == mediaItemId)
            .OrderBy(m => m.Type)
            .ThenBy(m => m.Order)
            .ThenBy(m => m.Start)
            .ToListAsync();
    }

    public async Task<(bool MidStinger, bool PostStinger)> GetStingerFlagsAsync(Guid mediaItemId)
    {
        var flags = await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Select(m => new { m.HasMidCreditsStinger, m.HasPostCreditsStinger })
            .FirstOrDefaultAsync();
        return flags == null ? (false, false) : (flags.HasMidCreditsStinger, flags.HasPostCreditsStinger);
    }

    public async Task<(int Total, int WithThumbnails)> GetVideoThumbnailCoverageAsync(Guid libraryId)
    {
        var playable = _context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.IsPlayableVideo)
            .Where(m => m.MissingSince == null)
            .Where(m =>
                (m is Movie && m.LibraryId == libraryId) ||
                (m is Episode && ((Episode)m).Season.TvShow.LibraryId == libraryId));

        var counts = (await playable
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                WithThumbnails = g.Sum(m => m.LastVideoThumbnailGenerationAt != null ? 1 : 0)
            })
            .ToListAsync())
            .FirstOrDefault();

        return (counts?.Total ?? 0, counts?.WithThumbnails ?? 0);
    }

    public async Task<MarkerCoverageVM> GetMarkerCoverageAsync(Guid libraryId)
    {
        var libraryName = await _context.MediaLibraries
            .AsNoTracking()
            .Where(l => l.Id == libraryId)
            .Select(l => l.Name)
            .FirstOrDefaultAsync() ?? string.Empty;

        var playable = _context.MediaItems
            .AsNoTracking()
            .Where(MediaCapabilities.IsPlayableVideo)
            .Where(m => m.MissingSince == null)
            .Where(m =>
                (m is Movie && m.LibraryId == libraryId) ||
                (m is Episode && ((Episode)m).Season.TvShow.LibraryId == libraryId));

        var counts = (await playable
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                WithAny = g.Sum(m => m.Markers.Any() ? 1 : 0),
                WithIntro = g.Sum(m => m.Markers.Any(k => k.Type == MarkerType.Intro) ? 1 : 0),
                WithCredits = g.Sum(m => m.Markers.Any(k => k.Type == MarkerType.Credits) ? 1 : 0),
                WithCreditsScene = g.Sum(m => m.Markers.Any(k => k.Type == MarkerType.CreditsScene) ? 1 : 0),
                WithRecap = g.Sum(m => m.Markers.Any(k => k.Type == MarkerType.Recap) ? 1 : 0),
                WithPreview = g.Sum(m => m.Markers.Any(k => k.Type == MarkerType.Preview) ? 1 : 0),
                MissingDuration = g.Sum(m => (m.Analysis == null || m.Analysis.Duration == null) ? 1 : 0)
            })
            .ToListAsync())
            .FirstOrDefault();

        return new MarkerCoverageVM
        {
            LibraryId = libraryId,
            LibraryName = libraryName,
            TotalItems = counts?.Total ?? 0,
            ItemsWithAnyMarker = counts?.WithAny ?? 0,
            ItemsWithIntro = counts?.WithIntro ?? 0,
            ItemsWithCredits = counts?.WithCredits ?? 0,
            ItemsWithCreditsScene = counts?.WithCreditsScene ?? 0,
            ItemsWithRecap = counts?.WithRecap ?? 0,
            ItemsWithPreview = counts?.WithPreview ?? 0,
            ItemsMissingDuration = counts?.MissingDuration ?? 0
        };
    }

    public async Task<bool> AreMarkersLockedAsync(Guid mediaItemId)
    {
        var locked = await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Select(m => m.LockedFields)
            .FirstOrDefaultAsync();
        if (locked == null) return false;
        return locked.Contains("Markers", StringComparer.OrdinalIgnoreCase);
    }

    public async Task SetMarkersLockedAsync(Guid mediaItemId, bool locked)
    {
        var item = await _context.MediaItems.FirstOrDefaultAsync(m => m.Id == mediaItemId);
        if (item == null) return;
        if (locked) item.LockField("Markers");
        else item.UnlockField("Markers");
        await _context.SaveChangesAsync();
    }

    public async Task<bool> AreThumbnailsLockedAsync(Guid mediaItemId)
    {
        var locked = await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Select(m => m.LockedFields)
            .FirstOrDefaultAsync();
        if (locked == null) return false;
        return locked.Contains("Thumbnails", StringComparer.OrdinalIgnoreCase);
    }

    public async Task SetThumbnailsLockedAsync(Guid mediaItemId, bool locked)
    {
        var item = await _context.MediaItems.FirstOrDefaultAsync(m => m.Id == mediaItemId);
        if (item == null) return;
        if (locked) item.LockField("Thumbnails");
        else item.UnlockField("Thumbnails");
        await _context.SaveChangesAsync();
    }

    public async Task UpdateMediaItemAsync(MediaItem item)
    {
        var tracked = _context.MediaItems.Local.FirstOrDefault(m => m.Id == item.Id);
        if (tracked != null)
        {
            _context.Entry(tracked).CurrentValues.SetValues(item);
        }
        else
        {
            _context.MediaItems.Update(item);
        }

        await _context.SaveChangesAsync();
    }

    public Task SaveChangesAsync() => _context.SaveChangesAsync();

    public Task ReleaseTrackedEntitiesAsync()
    {
        _context.ChangeTracker.Clear();
        return Task.CompletedTask;
    }

    public async Task AddMediaItemAsync(MediaItem item)
    {
        try
        {
            await _context.MediaItems.AddAsync(item);
            await _context.SaveChangesAsync();
            await RestoreUserDataForItemAsync(item.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add MediaItem {Title}.", item.Title);
            throw;
        }
    }

    public async Task AddMediaVideosAsync(IEnumerable<MediaVideo> videos)
    {
        await _context.MediaVideos.AddRangeAsync(videos);
    }

    public Task RemoveMediaVideosAsync(IEnumerable<MediaVideo> videos)
    {
        _context.MediaVideos.RemoveRange(videos);
        return Task.CompletedTask;
    }

    public async Task AddMediaExtraAsync(MediaExtra extra)
    {
        await _context.MediaExtras.AddAsync(extra);
        await _context.SaveChangesAsync();
    }

    public Task<List<string>> GetTvShowExtraFilePathsAsync(Guid libraryId) =>
        _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaExtra != null && p.MediaExtra.MediaItem is TvShow && p.MediaExtra.MediaItem.LibraryId == libraryId)
            .Select(p => p.FilePath)
            .ToListAsync();

    public async Task<int> MoveTvShowExtrasToSeasonsAsync(Guid libraryId, IReadOnlyDictionary<string, int> seasonByFile)
    {
        var files = seasonByFile.Keys.ToList();
        var parts = await _context.MediaParts
            .Include(p => p.MediaExtra)
            .Where(p => files.Contains(p.FilePath) && p.MediaExtra != null && p.MediaExtra.MediaItem is TvShow && p.MediaExtra.MediaItem.LibraryId == libraryId)
            .ToListAsync();
        if (parts.Count == 0) return 0;

        var showIds = parts.Select(p => p.MediaExtra?.MediaItemId).OfType<Guid>().Distinct().ToList();
        var seasons = await _context.Set<Season>()
            .AsNoTracking()
            .Where(s => showIds.Contains(s.TvShowId))
            .OrderBy(s => s.MissingSince != null)
            .Select(s => new { s.Id, s.TvShowId, s.SeasonNumber })
            .ToListAsync();

        var moved = 0;
        foreach (var part in parts)
        {
            if (part.MediaExtra is not { } extra || !seasonByFile.TryGetValue(part.FilePath, out var seasonNumber)) continue;

            var season = seasons.FirstOrDefault(s => s.TvShowId == extra.MediaItemId && s.SeasonNumber == seasonNumber);
            if (season == null) continue;

            extra.MediaItemId = season.Id;
            moved++;
        }

        if (moved > 0) await _context.SaveChangesAsync();
        return moved;
    }

    public Task<List<string>> GetFirstEpisodeFilePathsAsync(Guid libraryId) =>
        _context.Set<Episode>()
            .AsNoTracking()
            .Where(e => e.LibraryId == libraryId && e.EpisodeNumber == 1 && e.Season.SeasonNumber == 1)
            .SelectMany(e => e.MediaParts.Select(p => p.FilePath))
            .ToListAsync();

    public async Task DeleteMediaByFilePathAsync(string filePath)
    {
        var item = await _context.MediaItems
            .Include(m => m.MediaParts)
            .FirstOrDefaultAsync(m => m.MediaParts.Any(p => p.FilePath == filePath));

        if (item != null)
        {
            var partToRemove = item.MediaParts.FirstOrDefault(p => p.FilePath == filePath);

            if (partToRemove != null)
            {
                if (item.MediaParts.Count <= 1)
                {
                    _context.MediaItems.Remove(item);
                }
                else
                {
                    item.MediaParts.Remove(partToRemove);
                    _context.Entry(partToRemove).State = EntityState.Deleted;
                }

                await _context.SaveChangesAsync();
            }
        }
    }

    public async Task<bool> AnyMediaUnderPathAsync(string folderPath)
    {
        var prefix = FolderPrefix(folderPath);
        return await _context.MediaParts.AsNoTracking().AnyAsync(p => p.FilePath.StartsWith(prefix));
    }

    public async Task<MissingUnderPath> MarkMediaMissingUnderPathAsync(string folderPath)
    {
        var prefix = FolderPrefix(folderPath);
        var paths = await _context.MediaParts
            .AsNoTracking()
            .Where(p => p.FilePath.StartsWith(prefix))
            .Select(p => p.FilePath)
            .ToListAsync();

        var missing = 0;
        var titlesWithRemovedExtras = new List<Guid>();
        foreach (var path in paths)
        {
            if (System.IO.File.Exists(path)) continue;

            if (await MarkMediaMissingByFilePathAsync(path) is Guid title && !titlesWithRemovedExtras.Contains(title))
            {
                titlesWithRemovedExtras.Add(title);
            }
            _context.ChangeTracker.Clear();
            missing++;
        }

        return new MissingUnderPath(missing, titlesWithRemovedExtras);
    }

    public Task<List<LocalExtraFile>> GetLocalExtraFilesAsync(Guid libraryId, Guid? titleId = null)
    {
        var parts = _context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaExtra != null && p.MediaExtra.MediaItem.LibraryId == libraryId);

        if (titleId is Guid title)
        {
            var owners = _context.MediaItems
                .Where(m => m.Id == title
                    || (m is Season && ((Season)m).TvShowId == title)
                    || (m is Episode && _context.Set<Season>().Any(s => s.Id == ((Episode)m).SeasonId && s.TvShowId == title)))
                .Select(m => m.Id);
            parts = parts.Where(p => p.MediaExtra != null && owners.Contains(p.MediaExtra.MediaItemId));
        }

        return parts
            .OrderBy(p => p.Id)
            .Select(p => new LocalExtraFile(p.Id, p.FilePath))
            .ToListAsync();
    }

    public async Task<List<Guid>> RemoveExtraPartsAsync(IReadOnlyCollection<Guid> partIds)
    {
        if (partIds.Count == 0) return [];

        var parts = await _context.MediaParts
            .Where(p => partIds.Contains(p.Id) && p.MediaExtraId != null)
            .ToListAsync();
        if (parts.Count == 0) return [];

        var extraIds = parts.Select(p => p.MediaExtraId).OfType<Guid>().Distinct().ToList();
        var titles = await _context.MediaExtras
            .Where(e => extraIds.Contains(e.Id))
            .Select(e => e.MediaItemId)
            .Distinct()
            .OrderBy(id => id)
            .ToListAsync();

        _context.MediaParts.RemoveRange(parts);
        await _context.SaveChangesAsync();

        var emptied = await _context.MediaExtras
            .Where(e => extraIds.Contains(e.Id) && !_context.MediaParts.Any(p => p.MediaExtraId == e.Id))
            .ToListAsync();
        if (emptied.Count > 0)
        {
            _context.MediaExtras.RemoveRange(emptied);
            await _context.SaveChangesAsync();
        }

        return titles;
    }

    private static string FolderPrefix(string folderPath) =>
        folderPath.TrimEnd('/', '\\') + System.IO.Path.DirectorySeparatorChar;

    public async Task<Guid?> MarkMediaMissingByFilePathAsync(string filePath)
    {
        // The folder watcher fires this from a "file deleted" event, but on a
        // network share a transient enumeration blip (or an atomic move/rename
        // during an import) can report a deletion for a file that is still there.
        // Re-verify the file is actually gone before dropping the part and
        // trashing the item, so a present file is never soft-deleted.
        if (System.IO.File.Exists(filePath)) return null;

        var item = await _context.MediaItems
            .Include(m => m.MediaParts)
            .FirstOrDefaultAsync(m => m.MediaParts.Any(p => p.FilePath == filePath));

        if (item == null) return await RemoveExtraFileAsync(filePath);

        var partToRemove = item.MediaParts.FirstOrDefault(p => p.FilePath == filePath);
        if (partToRemove == null) return null;

        item.MediaParts.Remove(partToRemove);
        _context.Entry(partToRemove).State = EntityState.Deleted;

        if (item.MediaParts.Count == 0 && !item.CanBeSoftDeleted())
        {
            _context.MediaItems.Remove(item);
        }

        await _context.SaveChangesAsync();

        if (item.MediaParts.Count == 0 && item.CanBeSoftDeleted() && item.MissingSince == null
            && !await _context.MediaParts.AnyAsync(p => p.MediaItemId == item.Id))
        {
            item.MissingSince = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        if (item is Episode episode)
        {
            await RefreshSeriesStateAsync(episode.SeasonId, contentAddedAt: null);
        }

        return null;
    }

    private async Task<Guid?> RemoveExtraFileAsync(string filePath)
    {
        var partIds = await _context.MediaParts
            .Where(p => p.FilePath == filePath && p.MediaExtraId != null)
            .OrderBy(p => p.Id)
            .Select(p => p.Id)
            .ToListAsync();
        if (partIds.Count == 0) return null;

        var titles = await RemoveExtraPartsAsync(partIds);
        return titles.Count > 0 ? titles[0] : null;
    }

    public Task<List<TrashMediaItemVM>> GetMissingMediaAsync() =>
        _context.MediaItems
            .AsNoTracking()
            .Where(m => m.MissingSince != null && !(m is TvShow) && !(m is Season))
            .OrderByDescending(m => m.MissingSince)
            .Select(TrashMediaItemVM.Projection)
            .ToListAsync();

    public Task<List<Guid>> GetExpiredMissingMediaIdsAsync(DateTime cutoffUtc) =>
        _context.MediaItems
            .AsNoTracking()
            .Where(m => m.MissingSince != null && m.MissingSince < cutoffUtc && !(m is TvShow) && !(m is Season))
            .Select(m => m.Id)
            .ToListAsync();

    public Task<List<Guid>> GetEmptyTrashedSeasonIdsAsync() =>
        _context.Set<Season>()
            .AsNoTracking()
            .Where(s => s.MissingSince != null && !_context.Set<Episode>().Any(e => e.SeasonId == s.Id))
            .Select(s => s.Id)
            .ToListAsync();

    public Task<List<Guid>> GetEmptyTrashedShowIdsAsync() =>
        _context.Set<TvShow>()
            .AsNoTracking()
            .Where(t => t.MissingSince != null && !_context.Set<Season>().Any(s => s.TvShowId == t.Id))
            .Select(t => t.Id)
            .ToListAsync();

    public async Task RestoreMissingMediaAsync(Guid id)
    {
        var item = await _context.MediaItems
            .FirstOrDefaultAsync(m => m.Id == id && m.MissingSince != null && !(m is TvShow) && !(m is Season));
        if (item == null) return;

        item.MissingSince = null;
        await _context.SaveChangesAsync();

        if (item is Episode episode)
        {
            await RefreshSeriesStateAsync(episode.SeasonId, contentAddedAt: null);
        }
    }

    public async Task<int> RestoreTrashedTitlesWithFilesAsync(Guid libraryId)
    {
        var restored = await _context.MediaItems
            .Where(m => m.LibraryId == libraryId && m.MissingSince != null && !(m is TvShow) && !(m is Season) && m.MediaParts.Any())
            .ToListAsync();
        if (restored.Count == 0) return 0;

        foreach (var item in restored) item.MissingSince = null;
        await _context.SaveChangesAsync();

        foreach (var seasonId in restored.OfType<Episode>().Select(e => e.SeasonId).Distinct())
        {
            await RefreshSeriesStateAsync(seasonId, contentAddedAt: null);
        }

        _logger.LogInformation(
            "Took {Count} titles out of Media Trash that still hold a file in the library: {Titles}.",
            restored.Count, string.Join(", ", restored.Take(10).Select(m => m.Title)));
        return restored.Count;
    }

    public async Task RefreshSeriesStateAsync(Guid seasonId, DateTime? contentAddedAt)
    {
        var season = await _context.Set<Season>().FirstOrDefaultAsync(s => s.Id == seasonId);
        if (season == null) return;

        var now = DateTime.UtcNow;
        var seasonIsLive = await _context.Set<Episode>().AnyAsync(e => e.SeasonId == seasonId && e.MissingSince == null);
        season.MissingSince = seasonIsLive ? null : season.MissingSince ?? now;
        if (seasonIsLive && contentAddedAt.HasValue) season.LastContentAddedAt = Latest(season.LastContentAddedAt, contentAddedAt.Value);

        var show = await _context.Set<TvShow>().FirstOrDefaultAsync(t => t.Id == season.TvShowId);
        if (show != null)
        {
            var showIsLive = await _context.Set<Episode>().AnyAsync(e => e.Season.TvShowId == show.Id && e.MissingSince == null);
            show.MissingSince = showIsLive ? null : show.MissingSince ?? now;
            if (showIsLive && contentAddedAt.HasValue) show.LastContentAddedAt = Latest(show.LastContentAddedAt, contentAddedAt.Value);
        }

        await _context.SaveChangesAsync();
    }

    public async Task RefreshShowStateAsync(Guid showId)
    {
        var revived = await _context.Set<Episode>()
            .Where(e => e.Season.TvShowId == showId && e.MissingSince != null && e.MediaParts.Any())
            .ToListAsync();
        foreach (var episode in revived) episode.MissingSince = null;
        if (revived.Count > 0) await _context.SaveChangesAsync();

        var seasons = await _context.Set<Season>()
            .AsNoTracking()
            .Where(s => s.TvShowId == showId)
            .Select(s => new
            {
                s.Id,
                Latest = _context.Set<Episode>()
                    .Where(e => e.SeasonId == s.Id && e.MissingSince == null)
                    .Max(e => (DateTime?)e.AddedAt)
            })
            .ToListAsync();

        foreach (var season in seasons)
        {
            await RefreshSeriesStateAsync(season.Id, season.Latest);
        }
    }

    private static DateTime Latest(DateTime? current, DateTime candidate) =>
        current.HasValue && current.Value > candidate ? current.Value : candidate;

    public async Task DeleteMediaItemAsync(Guid id)
    {
        var item = await _context.MediaItems.FindAsync(id);
        if (item != null)
        {
            var seasonId = item is Episode episode ? episode.SeasonId : (Guid?)null;

            await ArchiveUserDataForItemAsync(id);
            _context.MediaItems.Remove(item);
            await _context.SaveChangesAsync();

            if (seasonId.HasValue)
            {
                await RefreshSeriesStateAsync(seasonId.Value, contentAddedAt: null);
            }
        }
    }

    private async Task<string?> GetContentKeyAsync(Guid id)
    {
        var source = await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == id)
            .SelectContentIdentitySource()
            .FirstOrDefaultAsync();

        return source == null ? null : ContentIdentity.Compute(source);
    }

    private async Task ArchiveUserDataForItemAsync(Guid id)
    {
        var contentKey = await GetContentKeyAsync(id);
        if (contentKey == null) return;

        var ratings = await _context.UserMediaRatings.AsNoTracking().Where(r => r.MediaItemId == id).ToListAsync();
        var states = await _context.UserMediaStates.AsNoTracking().Where(s => s.MediaItemId == id).ToListAsync();
        if (ratings.Count == 0 && states.Count == 0) return;

        var profileIds = ratings.Select(r => r.ProfileId).Concat(states.Select(s => s.ProfileId)).Distinct().ToList();

        var existing = await _context.PreservedUserMediaData
            .Where(p => p.ContentKey == contentKey && profileIds.Contains(p.ProfileId))
            .ToListAsync();
        var byProfile = existing.ToDictionary(p => p.ProfileId);

        foreach (var profileId in profileIds)
        {
            if (!byProfile.TryGetValue(profileId, out var archive))
            {
                archive = new PreservedUserMediaData { ProfileId = profileId, ContentKey = contentKey };
                _context.PreservedUserMediaData.Add(archive);
                byProfile[profileId] = archive;
            }
            archive.ArchivedAt = DateTime.UtcNow;

            var rating = ratings.FirstOrDefault(r => r.ProfileId == profileId);
            if (rating != null && (archive.RatedAt == null || rating.RatedAt >= archive.RatedAt))
            {
                archive.Rating = rating.Rating;
                archive.RatedAt = rating.RatedAt;
            }

            var state = states.FirstOrDefault(s => s.ProfileId == profileId);
            if (state != null && (!archive.HasState || archive.LastPlayedAt == null || state.LastPlayedAt >= archive.LastPlayedAt))
            {
                archive.HasState = true;
                archive.ResumePositionSeconds = state.ResumePositionSeconds;
                archive.IsPlayed = state.IsPlayed;
                archive.IsHiddenFromContinueWatching = state.IsHiddenFromContinueWatching;
                archive.LastPlayedAt = state.LastPlayedAt;
            }
        }

        await _context.SaveChangesAsync();
    }

    private async Task RestoreUserDataForItemAsync(Guid id)
    {
        // Deliberately NOT memoized. Caching "the table is empty" for the life of
        // the scope is wrong: a trash purge can write preserved data while a scan
        // is running, and a stale false silently drops the restore —
        // MediaRepositoryPreservationTests catches exactly that.
        if (!await _context.PreservedUserMediaData.AnyAsync()) return;

        var contentKey = await GetContentKeyAsync(id);
        if (contentKey == null) return;

        var archives = await _context.PreservedUserMediaData.Where(p => p.ContentKey == contentKey).ToListAsync();
        if (archives.Count == 0) return;

        var profileIds = archives.Select(p => p.ProfileId).ToList();
        var existingRatings = await _context.UserMediaRatings
            .Where(r => r.MediaItemId == id && profileIds.Contains(r.ProfileId)).ToListAsync();
        var existingStates = await _context.UserMediaStates
            .Where(s => s.MediaItemId == id && profileIds.Contains(s.ProfileId)).ToListAsync();

        foreach (var archive in archives)
        {
            if (archive.Rating.HasValue)
            {
                var rating = existingRatings.FirstOrDefault(r => r.ProfileId == archive.ProfileId);
                if (rating == null)
                {
                    _context.UserMediaRatings.Add(new UserMediaRating
                    {
                        ProfileId = archive.ProfileId,
                        MediaItemId = id,
                        Rating = archive.Rating.Value,
                        RatedAt = archive.RatedAt ?? DateTime.UtcNow
                    });
                }
                else if (archive.RatedAt.HasValue && archive.RatedAt > rating.RatedAt)
                {
                    rating.Rating = archive.Rating.Value;
                    rating.RatedAt = archive.RatedAt.Value;
                }
            }

            if (archive.HasState)
            {
                var state = existingStates.FirstOrDefault(s => s.ProfileId == archive.ProfileId);
                if (state == null)
                {
                    _context.UserMediaStates.Add(new UserMediaState
                    {
                        ProfileId = archive.ProfileId,
                        MediaItemId = id,
                        ResumePositionSeconds = archive.ResumePositionSeconds,
                        IsPlayed = archive.IsPlayed,
                        IsHiddenFromContinueWatching = archive.IsHiddenFromContinueWatching,
                        LastPlayedAt = archive.LastPlayedAt ?? DateTime.UtcNow
                    });
                }
                else if (archive.LastPlayedAt.HasValue && archive.LastPlayedAt > state.LastPlayedAt)
                {
                    state.ResumePositionSeconds = archive.ResumePositionSeconds;
                    state.IsPlayed = archive.IsPlayed;
                    state.IsHiddenFromContinueWatching = archive.IsHiddenFromContinueWatching;
                    state.LastPlayedAt = archive.LastPlayedAt.Value;
                }
            }

            _context.PreservedUserMediaData.Remove(archive);
        }

        await _context.SaveChangesAsync();
    }

    public async Task AddMediaPartAsync(MediaPart part)
    {
        await _context.MediaParts.AddAsync(part);
        await _context.SaveChangesAsync();

        // Adding a part can change the item's best resolution/audio/HDR, so clear
        // LastOverlayGeneratedAt to flag it for overlay regeneration on the next
        // sync (the gate otherwise only re-runs on metadata/template changes).
        // Clearing the thumbnail version likewise re-runs the per-part sprite pass
        // so the new part gets its own cut (or shares a same-runtime sibling's).
        // Also clear the missing flag if the file returned.
        var addedAt = DateTime.UtcNow;
        await _context.MediaItems
            .Where(m => m.Id == part.MediaItemId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.LastOverlayGeneratedAt, (DateTime?)null)
                .SetProperty(m => m.VideoThumbnailSpriteVersion, (string?)null)
                .SetProperty(m => m.MissingSince, (DateTime?)null)
                .SetProperty(m => m.LastContentAddedAt, addedAt));

        if (part.MediaItemId.HasValue)
        {
            var seasonId = await _context.Set<Episode>()
                .AsNoTracking()
                .Where(e => e.Id == part.MediaItemId.Value)
                .Select(e => (Guid?)e.SeasonId)
                .FirstOrDefaultAsync();

            if (seasonId.HasValue)
            {
                await RefreshSeriesStateAsync(seasonId.Value, addedAt);
            }
        }
    }

    public async Task SyncItemEditionFromPartsAsync(Guid mediaItemId)
    {
        var item = await _context.MediaItems
            .Include(m => m.MediaParts)
            .FirstOrDefaultAsync(m => m.Id == mediaItemId);
        if (item == null) return;

        var bestEdition = item.MediaParts
            .OrderByDescending(p => ResolutionRank(p.Resolution))
            .ThenBy(p => p.Id)
            .Select(p => p.Edition)
            .FirstOrDefault();

        if (item.Edition != bestEdition)
        {
            item.Edition = bestEdition;
            await _context.SaveChangesAsync();
        }
    }

    private static int ResolutionRank(string? resolution)
    {
        if (string.IsNullOrWhiteSpace(resolution)) return 0;
        var digits = new string(resolution.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : 0;
    }

    public async Task AddMediaCastMembersAsync(IEnumerable<MediaCastMember> castMembers)
    {
        if (castMembers.Any())
        {
            await _context.MediaCastMembers.AddRangeAsync(castMembers);
            await _context.SaveChangesAsync();
        }
    }

    public async Task RemoveMediaCastMembersAsync(IEnumerable<MediaCastMember> castMembers)
    {
        if (castMembers.Any())
        {
            _context.MediaCastMembers.RemoveRange(castMembers);
            await _context.SaveChangesAsync();
        }
    }

    public async Task<bool> MediaExistsByExternalIdAsync(string externalId, string type)
    {
        if (string.IsNullOrWhiteSpace(externalId)) return false;

        if (type == "Movie")
        {
            return await _context.MediaItems.OfType<Movie>()
                .AnyAsync(m => m.TmdbId == externalId && m.MissingSince == null);
        }
        else if (type == "TvShow")
        {
            return await _context.MediaItems.OfType<TvShow>()
                .AnyAsync(m => m.TmdbId == externalId && m.MissingSince == null);
        }

        return await _context.MediaItems.AnyAsync(m => m.TmdbId == externalId && m.MissingSince == null);
    }

    // Same match as GetExistingExternalIdsAsync, but returns which local item
    // each external id belongs to so the watchlist can link to it.
    public async Task<Dictionary<string, Guid>> GetLocalIdsByExternalIdsAsync(IEnumerable<string> externalIds, string type, MediaAccessFilter? access = null)
    {
        var ids = externalIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<string, Guid>();

        var found = await ReachableOfType(type, access)
            .AsNoTracking()
            .Where(m => m.TmdbId != null && ids.Contains(m.TmdbId))
            .OrderBy(m => m.Id)
            .Select(m => new { m.TmdbId, m.Id })
            .ToListAsync();

        return found
            .GroupBy(x => x.TmdbId!)
            .ToDictionary(g => g.Key, g => g.First().Id);
    }

    private IQueryable<MediaItem> ReachableOfType(string type, MediaAccessFilter? access)
    {
        var reachable = _context.MediaItems.ApplyAccessFilters(access ?? MediaAccessFilter.Everything);
        return type switch
        {
            "Movie" => reachable.Where(m => m is Movie),
            "TvShow" => reachable.Where(m => m is TvShow),
            _ => reachable
        };
    }

    public Task<string?> GetTmdbIdAsync(Guid mediaItemId) =>
        _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Select(m => m.TmdbId)
            .FirstOrDefaultAsync();

    public Task<Guid?> GetExtraOwnerIdAsync(Guid extraId) =>
        _context.MediaExtras.AsNoTracking().Where(x => x.Id == extraId).Select(x => (Guid?)x.MediaItemId).FirstOrDefaultAsync();

    public async Task<HashSet<Guid>> GetAccessibleIdsAsync(IEnumerable<Guid> mediaItemIds, MediaAccessFilter access)
    {
        var ids = mediaItemIds.Distinct().ToList();
        if (ids.Count == 0) return new HashSet<Guid>();

        var found = await _context.MediaItems
            .AsNoTracking()
            .ApplyAccessFilters(access)
            .Where(m => ids.Contains(m.Id))
            .Select(m => m.Id)
            .ToListAsync();

        return found.ToHashSet();
    }

    public async Task<HashSet<string>> GetExistingExternalIdsAsync(IEnumerable<string> externalIds, string type, MediaAccessFilter? access = null)
    {
        var ids = externalIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (ids.Count == 0) return new HashSet<string>();

        var found = await ReachableOfType(type, access)
            .Where(m => m.TmdbId != null && ids.Contains(m.TmdbId))
            .Select(m => m.TmdbId ?? string.Empty)
            .ToListAsync();

        return found.ToHashSet();
    }

    public async Task<Dictionary<string, Vora.Application.Calendar.LibraryMatch>> GetLibraryMatchesByTmdbIdsAsync(IEnumerable<string> tmdbIds, MediaAccessFilter? access = null)
    {
        var ids = tmdbIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<string, Vora.Application.Calendar.LibraryMatch>();

        var items = await _context.MediaItems
            .AsNoTracking()
            .ApplyAccessFilters(access ?? MediaAccessFilter.Everything)
            .Where(m => m.TmdbId != null && ids.Contains(m.TmdbId))
            .OrderBy(m => m.Id)
            .Select(m => new { m.TmdbId, m.Id, m.LibraryId })
            .ToListAsync();

        var matches = new Dictionary<string, Vora.Application.Calendar.LibraryMatch>();
        foreach (var item in items)
        {
            if (string.IsNullOrEmpty(item.TmdbId)) continue;
            matches.TryAdd(item.TmdbId, new Vora.Application.Calendar.LibraryMatch(item.Id, item.LibraryId));
        }

        return matches;
    }

    public async Task<Dictionary<string, Guid>> GetLibraryIdsByTmdbIdsAsync(IEnumerable<string> tmdbIds)
    {
        var items = await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.TmdbId != null && tmdbIds.Contains(m.TmdbId))
            .Select(m => new { m.TmdbId, m.LibraryId })
            .ToListAsync();

        var dict = new Dictionary<string, Guid>();
        foreach (var item in items)
        {
            if (!string.IsNullOrEmpty(item.TmdbId))
            {
                dict.TryAdd(item.TmdbId, item.LibraryId);
            }
        }
        return dict;
    }

    public async Task<List<MediaItem>> GetItemsPendingOverlayGenerationAsync(Guid libraryId, DateTime maxTemplateUpdatedDate, int currentLayoutVersion)
    {
        var query = _context.MediaItems
            .AsNoTracking()
            .Include(m => m.MediaParts)
                .ThenInclude(p => p.AudioTracks)
            .Include(m => m.MediaParts)
                .ThenInclude(p => p.VideoTracks)
            .AsSplitQuery()
            .AsQueryable();

        if (libraryId != Guid.Empty)
        {
            query = query.Where(m => m.LibraryId == libraryId);
        }

        var validMediaTypes = await _context.OverlayTemplates
            .Where(t => t.TargetLibraryId == null || t.TargetLibraryId == Guid.Empty || t.TargetLibraryId == libraryId)
            .Select(t => t.TargetMediaType)
            .ToListAsync();

        var hasMovieTemplate = validMediaTypes.Contains("Movie");
        var hasTvShowTemplate = validMediaTypes.Contains("TvShow");
        var hasSeasonTemplate = validMediaTypes.Contains("Season");
        var hasEpisodeTemplate = validMediaTypes.Contains("Episode");

        return await query
            .Where(m =>
                // Revert: previously overlaid, but its type no longer has a template.
                (m.LastOverlayGeneratedAt != null && (
                    (m is Movie && !hasMovieTemplate) ||
                    (m is TvShow && !hasTvShowTemplate) ||
                    (m is Season && !hasSeasonTemplate) ||
                    (m is Episode && !hasEpisodeTemplate)
                )) ||
                // Generate: only for types that HAVE a template, when never
                // overlaid / metadata is newer / the template changed. Without
                // the type gate every never-overlaid item on the server is
                // returned (then no-ops), so a movie-only template would walk
                // the entire Shows library.
                (
                    (
                        (m is Movie && hasMovieTemplate) ||
                        (m is TvShow && hasTvShowTemplate) ||
                        (m is Season && hasSeasonTemplate) ||
                        (m is Episode && hasEpisodeTemplate)
                    ) &&
                    (
                        m.LastOverlayGeneratedAt == null ||
                        m.LastMetadataRefresh > m.LastOverlayGeneratedAt ||
                        m.LastOverlayGeneratedAt < maxTemplateUpdatedDate ||
                        m.OverlayLayoutVersion == null ||
                        m.OverlayLayoutVersion != currentLayoutVersion
                    )
                )
            )
            .ToListAsync();
    }

    public Task<bool> AnyOverlayFromAnotherLayoutAsync(int currentLayoutVersion) =>
        _context.MediaItems
            .AsNoTracking()
            .AnyAsync(m => m.LastOverlayGeneratedAt != null && (m.OverlayLayoutVersion == null || m.OverlayLayoutVersion != currentLayoutVersion));

    public async Task<bool> AnyItemHasOverlayAppliedAsync(Guid libraryId)
    {
        var query = _context.MediaItems
            .AsNoTracking()
            .Where(m => m.LastOverlayGeneratedAt != null);

        if (libraryId != Guid.Empty)
        {
            query = query.Where(m => m.LibraryId == libraryId);
        }

        return await query.AnyAsync();
    }

    public async Task<HashSet<string>> GetReferencedOverlayFileNamesAsync()
    {
        const string overlayMarker = "_overlay_";

        var urls = await _context.MediaItems
            .AsNoTracking()
            .Where(m =>
                (m.PosterUrl != null && m.PosterUrl.Contains(overlayMarker)) ||
                (m.BackgroundUrl != null && m.BackgroundUrl.Contains(overlayMarker)))
            .Select(m => new { m.PosterUrl, m.BackgroundUrl })
            .ToListAsync();

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in urls)
        {
            AddOverlayFileName(names, pair.PosterUrl);
            AddOverlayFileName(names, pair.BackgroundUrl);
        }
        return names;
    }

    private static void AddOverlayFileName(HashSet<string> names, string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.Contains("_overlay_", StringComparison.Ordinal)) return;
        names.Add(url.Split('/').Last());
    }

    public async Task<string?> GetParentContentRatingAsync(Guid mediaItemId)
    {
        var item = await _context.MediaItems.FindAsync(mediaItemId);

        if (item is Episode ep)
        {
            var season = await _context.Set<Season>()
                .Include(s => s.TvShow)
                .FirstOrDefaultAsync(s => s.Id == ep.SeasonId);
            return season?.TvShow?.ContentRating;
        }

        if (item is Season s)
        {
            var show = await _context.Set<TvShow>()
                .FirstOrDefaultAsync(t => t.Id == s.TvShowId);
            return show?.ContentRating;
        }

        return null;
    }

    public async Task<Vora.Application.Posters.OverlayRatings?> GetOverlayRatingsAsync(Guid mediaItemId)
    {
        return await _context.MediaItems
            .AsNoTracking()
            .Where(m => m.Id == mediaItemId)
            .Select(m => new Vora.Application.Posters.OverlayRatings(
                m.ServerAdminRating,
                m.ThirdPartyRating1Name,
                m.ThirdPartyRating1,
                m.ThirdPartyRating2Name,
                m.ThirdPartyRating2))
            .FirstOrDefaultAsync();
    }

    public async Task<List<Guid>> GetSeasonIdsOfShowAsync(Guid showId)
    {
        return await _context.Set<Season>()
            .AsNoTracking()
            .Where(s => s.TvShowId == showId)
            .OrderBy(s => s.SeasonNumber)
            .Select(s => s.Id)
            .ToListAsync();
    }

    public async Task MarkSeasonOverlaysStaleAsync(Guid showId)
    {
        await _context.Set<Season>()
            .Where(s => s.TvShowId == showId && s.LastOverlayGeneratedAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastOverlayGeneratedAt, (DateTime?)null));
    }

    public async Task<List<StoredSeasonRatings>> GetStoredSeasonRatingsAsync(Guid libraryId)
    {
        var seasons = await _context.Set<Season>()
            .AsNoTracking()
            .Where(s => s.LibraryId == libraryId)
            .Select(s => new
            {
                s.Id,
                s.VoteAverage,
                HasTmdbId = s.TmdbId != null && s.TmdbId != "",
                s.LockedFields,
                ShowLockedFields = s.TvShow.LockedFields,
                s.ThirdPartyRating1,
                s.ThirdPartyRating1Name,
                s.ThirdPartyRating2,
                s.ThirdPartyRating2Name
            })
            .ToListAsync();

        return seasons
            .Select(s => new StoredSeasonRatings(
                s.Id,
                s.VoteAverage,
                s.ShowLockedFields.Contains(MediaMatchManager.UnmatchedLock, StringComparer.OrdinalIgnoreCase),
                s.HasTmdbId,
                s.LockedFields.Contains(nameof(MediaItem.ThirdPartyRating1), StringComparer.OrdinalIgnoreCase),
                s.LockedFields.Contains(nameof(MediaItem.ThirdPartyRating2), StringComparer.OrdinalIgnoreCase),
                s.ThirdPartyRating1,
                s.ThirdPartyRating1Name,
                s.ThirdPartyRating2,
                s.ThirdPartyRating2Name))
            .ToList();
    }

    public async Task SetSeasonRatingsAsync(IReadOnlyCollection<StoredSeasonRatings> ratings)
    {
        foreach (var rating in ratings)
        {
            await _context.Set<Season>()
                .Where(s => s.Id == rating.SeasonId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(s => s.ThirdPartyRating1, rating.Rating1)
                    .SetProperty(s => s.ThirdPartyRating1Name, rating.Name1)
                    .SetProperty(s => s.ThirdPartyRating2, rating.Rating2)
                    .SetProperty(s => s.ThirdPartyRating2Name, rating.Name2)
                    .SetProperty(s => s.LastOverlayGeneratedAt, (DateTime?)null));
        }
    }
}