using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Media.Ai;
using Vora.Application.Media.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Media;

public interface IMusicRecommendationManager
{
    Task<List<GeneratedMixSummaryVM>> GetMixesForProfileAsync(Guid profileId, MusicAccessFilter access);
    Task<GeneratedMixDetailVM?> GetMixDetailAsync(Guid mixId, Guid profileId, MusicAccessFilter access);
    Task<List<BecauseYouPlayedRowVM>> GetBecauseYouPlayedRowsAsync(Guid profileId, MusicAccessFilter access);

    Task RefreshMixesForProfileAsync(Guid profileId);
    Task RefreshAllActiveProfilesAsync(CancellationToken cancellationToken);

    Task<RadioQueueVM> StartRadioAsync(Guid profileId, MusicAccessFilter access, RadioSeed seed, int size);
    Task<RadioQueueVM> ExtendRadioAsync(Guid profileId, MusicAccessFilter access, RadioSeed seed, IEnumerable<Guid> excludeTrackIds, int size);

    Task<List<StationVM>> GetStationsForProfileAsync(Guid profileId, MusicAccessFilter access);
    Task<StationVM?> SaveStationAsync(Guid profileId, MusicAccessFilter access, string name, RadioSeed seed);
    Task DeleteStationAsync(Guid profileId, Guid stationId);
    Task TouchStationLastPlayedAsync(Guid profileId, Guid stationId);

    Task<YearRecapVM> GetYearRecapAsync(Guid profileId, MusicAccessFilter access, int year);
    Task<List<int>> GetYearsWithHistoryAsync(Guid profileId);

    Task<List<ArtistVM>> GetSimilarArtistsAsync(Guid artistId, MusicAccessFilter access, CancellationToken cancellationToken);
    Task<List<ArtistVM>> GetCoPlayedArtistsAsync(Guid artistId, MusicAccessFilter access);

    Task RefreshWeeklyMixesForAllAsync(CancellationToken cancellationToken);
}

public class YearRecapVM
{
    public int Year { get; set; }
    public int TotalPlays { get; set; }
    public long TotalListeningSeconds { get; set; }
    public int DistinctTrackCount { get; set; }
    public int DistinctArtistCount { get; set; }
    public int DistinctAlbumCount { get; set; }
    public List<YearRecapTrackVM> TopTracks { get; set; } = new();
    public List<YearRecapArtistVM> TopArtists { get; set; } = new();
    public List<YearRecapGenreVM> TopGenres { get; set; } = new();
    public List<int> PlaysByDayOfWeek { get; set; } = new();
    public List<int> PlaysByHour { get; set; } = new();
    public string? PeakDayOfWeekLabel { get; set; }
    public string? PeakHourLabel { get; set; }
    public List<YearRecapArtistVM> NewDiscoveries { get; set; } = new();
}

public class YearRecapTrackVM
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Artist { get; set; }
    public string? AlbumTitle { get; set; }
    public string? AlbumArtworkUrl { get; set; }
    public int PlayCount { get; set; }
}

public class YearRecapArtistVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ArtworkUrl { get; set; }
    public int PlayCount { get; set; }
}

public class YearRecapGenreVM
{
    public string Name { get; set; } = string.Empty;
    public int PlayCount { get; set; }
    public int Percent { get; set; }
}

public sealed class RadioSeed
{
    public required StationSeedKind Kind { get; init; }
    public Guid? ArtistId { get; init; }
    public Guid? TrackId { get; init; }
    public string? Genre { get; init; }
}

public class RadioQueueVM
{
    public required string SeedKind { get; init; }
    public Guid? SeedArtistId { get; init; }
    public Guid? SeedTrackId { get; init; }
    public string? SeedGenre { get; init; }
    public required string SeedLabel { get; init; }
    public List<TrackVM> Tracks { get; set; } = new();
}

public class StationVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string SeedKind { get; set; } = string.Empty;
    public Guid? SeedArtistId { get; set; }
    public Guid? SeedTrackId { get; set; }
    public string? SeedGenre { get; set; }
    public string? ArtworkUrl { get; set; }
    public string? SubtitleHint { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastPlayedAt { get; set; }
}

public class MusicRecommendationManager : IMusicRecommendationManager
{
    private const int TopArtistsWindowDays = 90;
    private const int TopArtistsLimit = 50;
    private const int BecauseYouPlayedWindowDays = 7;

    // The row scrolls horizontally, so its length is not bounded by what fits on
    // screen. It was 6 with at most 2 per album, which on a three-album artist is
    // three pairs of identical-looking covers and nothing else.
    private const int BecauseYouPlayedRowSize = 24;
    private const int BecauseYouPlayedMaxPerAlbum = 3;
    private const int RecentDriftWindowDays = 7;

    private readonly IMusicRecommendationRepository _repo;
    private readonly IMusicRepository _musicRepo;
    private readonly IUserRepository _userRepo;
    private readonly ISystemSettingsRepository _settingsRepo;
    private readonly IClientNotifier _notifier;
    private readonly IMusicDataSources _sources;
    private readonly IArtistMusicBrainzIds _musicBrainzIds;
    private readonly IMusicBrainzIdCache _musicBrainzIdCache;
    private readonly ILogger<MusicRecommendationManager> _logger;

    public MusicRecommendationManager(
        IMusicRecommendationRepository repo,
        IMusicRepository musicRepo,
        IUserRepository userRepo,
        ISystemSettingsRepository settingsRepo,
        IClientNotifier notifier,
        IMusicDataSources sources,
        IArtistMusicBrainzIds musicBrainzIds,
        IMusicBrainzIdCache musicBrainzIdCache,
        ILogger<MusicRecommendationManager> logger)
    {
        _repo = repo;
        _musicRepo = musicRepo;
        _userRepo = userRepo;
        _settingsRepo = settingsRepo;
        _notifier = notifier;
        _sources = sources;
        _musicBrainzIds = musicBrainzIds;
        _musicBrainzIdCache = musicBrainzIdCache;
        _logger = logger;
    }

    public async Task<List<GeneratedMixSummaryVM>> GetMixesForProfileAsync(Guid profileId, MusicAccessFilter access)
    {
        var daily = await _repo.GetMixesForProfileAsync(profileId, GeneratedMixKind.DailyMix);
        var discover = await _repo.GetMixesForProfileAsync(profileId, GeneratedMixKind.DiscoverMix);
        var mood = await _repo.GetMixesForProfileAsync(profileId, GeneratedMixKind.MoodMix);
        var mixes = daily.Concat(discover).Concat(mood).ToList();
        var art = access.IsRestricted
            ? MixReach.ArtOf(await _repo.GetTracksByIdsAsync(MixReach.TracksToLookUp(mixes, access), access))
            : new Dictionary<Guid, AiTrackCandidate>();
        return mixes
            .Select(m => MixReach.For(m, art, access) is { } reach ? MapSummary(m, reach) : null)
            .OfType<GeneratedMixSummaryVM>()
            .ToList();
    }

    public async Task<GeneratedMixDetailVM?> GetMixDetailAsync(Guid mixId, Guid profileId, MusicAccessFilter access)
    {
        var mix = await _repo.GetMixByIdAsync(mixId, profileId);
        if (mix == null) return null;

        var tracks = await _repo.GetTracksByIdsAsync(mix.TrackOrder, access);
        if (access.IsRestricted && tracks.Count == 0) return null;
        var likedIds = await GetLikedIdsAsync(profileId, tracks);

        var trackVms = tracks.Select(t => new TrackVM
        {
            Id = t.Id,
            Title = t.Title,
            SortTitle = t.SortTitle,
            Artist = t.Artist,
            TrackNumber = t.TrackNumber,
            DiscNumber = t.DiscNumber,
            DurationSeconds = t.DurationSeconds,
            ContentRating = t.ContentRating,
            ContentRatingSource = MusicContentRating.SourceOf(t),
            AlbumId = t.AlbumId,
            AlbumTitle = t.Album?.Title,
            AlbumArtworkUrl = AlbumCoverArt.For(t.Album),
            IsLiked = likedIds.Contains(t.Id),
            GlobalListeners = t.GlobalListeners,
            PopularitySource = t.PopularitySource,
            GlobalPlays = t.GlobalPlays,
            LockedFields = t.LockedFields ?? new List<string>()
        }).ToList();

        return new GeneratedMixDetailVM
        {
            Id = mix.Id,
            Slot = mix.Slot,
            Name = mix.Name,
            DescriptionTag = mix.DescriptionTag,
            Kind = mix.Kind.ToString(),
            Description = mix.Description,
            Prompt = mix.Prompt,
            ArtworkUrl = access.IsRestricted ? MixReach.For(mix, MixReach.ArtOf(tracks), access)?.ArtworkUrl : mix.ArtworkUrl,
            ArtworkUrls = MixCoverArt.UsesMosaic(mix.Kind)
                ? MixCoverArt.Pick(tracks.Take(MixCoverArt.TracksSampled).Select(t =>
                    new AiTrackCandidate(t.Id, t.Artist ?? t.Album?.Artist?.Name ?? string.Empty, AlbumCoverArt.For(t.Album))))
                : new List<string>(),
            GeneratedAt = mix.GeneratedAt,
            LastDriftAt = mix.LastDriftAt,
            Tracks = trackVms
        };
    }

    public async Task<List<BecauseYouPlayedRowVM>> GetBecauseYouPlayedRowsAsync(Guid profileId, MusicAccessFilter access)
    {
        var topArtists = await _repo.GetTopArtistsForProfileAsync(profileId, access, BecauseYouPlayedWindowDays, 3);
        if (topArtists.Count == 0) return new List<BecauseYouPlayedRowVM>();

        var artistIds = topArtists.Select(a => a.ArtistId).ToList();
        var genresByArtist = await _repo.GetGenresForArtistsAsync(artistIds);

        var rows = new List<BecauseYouPlayedRowVM>();
        foreach (var seedArtist in topArtists)
        {
            var seedTracks = await _repo.GetTopTracksByArtistAsync(seedArtist.ArtistId, access, profileId, BecauseYouPlayedRowSize, BecauseYouPlayedMaxPerAlbum);
            if (seedTracks.Count == 0) continue;

            var rowTracks = seedTracks.ToList();
            rows.Add(new BecauseYouPlayedRowVM
            {
                Heading = $"Because you played {seedArtist.ArtistName}",
                SeedArtistId = seedArtist.ArtistId,
                Tracks = rowTracks.Select(MapArtistTrack).ToList()
            });
        }
        return rows;
    }

    public async Task RefreshMixesForProfileAsync(Guid profileId)
    {
        var profile = await _userRepo.GetProfileByIdAsync(profileId);
        if (profile == null) return;
        var settings = await _settingsRepo.GetSettingsAsync();
        if (!settings.EnableDailyMixes) return;

        var access = BuildAccessFilter(profile);

        var topArtists = await _repo.GetTopArtistsForProfileAsync(profileId, access, TopArtistsWindowDays, TopArtistsLimit);
        if (topArtists.Count < 3 || ProfileHasFewPlays(topArtists, settings.DailyMixMinPlays))
        {
            _logger.LogDebug("Profile {ProfileId} has insufficient plays for daily mix generation", profileId);
            return;
        }

        var genresByArtist = await _repo.GetGenresForArtistsAsync(topArtists.Select(a => a.ArtistId));
        var clusters = ClusterByGenre(topArtists, genresByArtist);
        var topClusters = clusters
            .OrderByDescending(c => c.TotalScore)
            .Take(settings.DailyMixCount)
            .ToList();

        if (topClusters.Count == 0) return;

        var newMixes = new List<GeneratedMix>();
        for (int i = 0; i < topClusters.Count; i++)
        {
            var cluster = topClusters[i];
            var trackIds = await BuildMixTrackIdsAsync(cluster, profileId, access, settings.DailyMixSize);
            if (trackIds.Count == 0) continue;

            var tracks = await _repo.GetTracksByIdsAsync(trackIds, access);
            var artwork = AlbumCoverArt.FirstFor(tracks);

            var name = string.IsNullOrWhiteSpace(cluster.DominantTag)
                ? $"Daily Mix {i + 1}"
                : $"Daily Mix {i + 1} · {cluster.DominantTag}";

            newMixes.Add(new GeneratedMix
            {
                ProfileId = profileId,
                Slot = i + 1,
                Name = name,
                DescriptionTag = cluster.DominantTag,
                Kind = GeneratedMixKind.DailyMix,
                ArtworkUrl = artwork,
                GeneratedAt = DateTime.UtcNow,
                TrackOrder = trackIds
            });
        }

        var existingMixes = await _repo.GetMixesForProfileAsync(profileId, GeneratedMixKind.DailyMix);

        foreach (var newMix in newMixes)
        {
            var existing = existingMixes.FirstOrDefault(m => m.Slot == newMix.Slot);
            if (existing == null)
            {
                await _repo.SaveMixAsync(newMix);
                continue;
            }

            var blended = DriftBlend(existing.TrackOrder, newMix.TrackOrder, settings.DailyMixDriftPercent);
            existing.Name = newMix.Name;
            existing.DescriptionTag = newMix.DescriptionTag;
            existing.ArtworkUrl = newMix.ArtworkUrl;
            existing.TrackOrder = blended;
            await _repo.SaveMixAsync(existing);
        }

        var orphanedSlots = existingMixes
            .Where(e => newMixes.All(n => n.Slot != e.Slot))
            .Select(e => e.Slot)
            .ToList();
        await _repo.DeleteMixSlotsAsync(profileId, GeneratedMixKind.DailyMix, orphanedSlots);

        await _notifier.NotifyMusicMixesUpdatedAsync(profileId);
    }

    public async Task RefreshAllActiveProfilesAsync(CancellationToken cancellationToken)
    {
        var profileIds = await _repo.GetProfileIdsWithRecentActivityAsync(14);
        foreach (var pid in profileIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await RefreshMixesForProfileAsync(pid);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Mix refresh failed for profile {ProfileId}", pid);
            }
        }

        var settings = await _settingsRepo.GetSettingsForUpdateAsync();
        settings.DailyMixLastRefreshedAt = DateTime.UtcNow;
        await _settingsRepo.SaveChangesAsync();
    }

    private async Task<HashSet<Guid>> GetLikedIdsAsync(Guid profileId, List<Track> tracks)
    {
        if (tracks.Count == 0) return new HashSet<Guid>();
        return await _musicRepo.GetLikedTrackIdsAsync(profileId, tracks.Select(t => t.Id));
    }

    internal static bool ProfileHasFewPlays(List<ArtistPlayScore> topArtists, int minPlays)
    {
        return topArtists.Sum(a => a.Score) < minPlays;
    }

    private async Task<List<Guid>> BuildMixTrackIdsAsync(GenreCluster cluster, Guid profileId, MusicAccessFilter access, int targetSize)
    {
        var headCount = Math.Max(1, targetSize * 4 / 10);
        var midCount = Math.Max(1, targetSize * 4 / 10);
        var likedCount = Math.Max(0, targetSize - headCount - midCount);

        var head = cluster.Members.OrderByDescending(m => m.Score).Take(5).ToList();
        var midTail = cluster.Members.OrderByDescending(m => m.Score).Skip(5).Take(15).ToList();

        var candidates = new List<Track>();

        foreach (var artist in head)
        {
            var tracks = await _repo.GetTopTracksByArtistAsync(artist.ArtistId, access, profileId, 4, 2);
            candidates.AddRange(tracks);
            if (candidates.Count >= headCount) break;
        }

        foreach (var artist in midTail)
        {
            var tracks = await _repo.GetTopTracksByArtistAsync(artist.ArtistId, access, profileId, 2, 2);
            candidates.AddRange(tracks);
            if (candidates.Count >= headCount + midCount) break;
        }

        if (likedCount > 0 && cluster.AllGenres.Count > 0)
        {
            var liked = await _repo.GetLikedTracksByGenreAsync(profileId, cluster.AllGenres, access, likedCount * 2);
            var existingIds = candidates.Select(c => c.Id).ToHashSet();
            foreach (var t in liked)
            {
                if (existingIds.Add(t.Id))
                {
                    candidates.Add(t);
                    if (candidates.Count >= targetSize) break;
                }
            }
        }

        candidates = DedupeBySong(candidates);
        var interleaved = InterleaveForVariety(candidates, maxConsecutiveSameArtist: 1, maxPerArtist: 3);
        return interleaved.Take(targetSize).Select(t => t.Id).ToList();
    }

    internal static List<Track> DedupeBySong(List<Track> tracks) =>
        SameSong.Group(
                tracks.DistinctBy(t => t.Id),
                t => new SongFacts(t.Artist ?? t.Album?.Artist?.Name, t.Title, t.DurationSeconds, t.AudioCodec, t.SampleRate, t.Bitrate))
            .Select(s => s.Best)
            .ToList();

    internal static List<Track> InterleaveForVariety(List<Track> input, int maxConsecutiveSameArtist, int maxPerArtist)
    {
        var groups = input
            .GroupBy(t => t.Album?.ArtistId ?? Guid.Empty)
            .Select(g => new Queue<Track>(g.Take(maxPerArtist)))
            .ToList();

        var output = new List<Track>(input.Count);
        Guid? lastArtistId = null;

        while (groups.Any(q => q.Count > 0))
        {
            var nonEmpty = groups.Where(q => q.Count > 0).ToList();
            var preferred = nonEmpty
                .Where(q => (q.Peek().Album?.ArtistId ?? Guid.Empty) != lastArtistId)
                .ToList();
            var pool = preferred.Count > 0 ? preferred : nonEmpty;

            var pick = pool.OrderByDescending(q => q.Count).First();
            var track = pick.Dequeue();
            output.Add(track);
            lastArtistId = track.Album?.ArtistId ?? Guid.Empty;
        }
        return output;
    }

    internal static List<Guid> DriftBlend(List<Guid> existing, List<Guid> fresh, int driftPercent)
    {
        if (existing.Count == 0) return fresh;
        if (fresh.Count == 0) return existing;

        var evictCount = (int)Math.Ceiling(existing.Count * (driftPercent / 100.0));
        evictCount = Math.Max(1, Math.Min(evictCount, existing.Count - 1));

        var evict = existing.TakeLast(evictCount).ToHashSet();
        var keep = existing.Where(id => !evict.Contains(id)).ToList();

        var keepSet = keep.ToHashSet();
        var newcomers = fresh.Where(id => !keepSet.Contains(id)).Take(evictCount).ToList();

        var result = new List<Guid>(keep.Count + newcomers.Count);
        result.AddRange(keep);
        result.AddRange(newcomers);
        return result.Take(existing.Count).ToList();
    }

    private static List<GenreCluster> ClusterByGenre(List<ArtistPlayScore> topArtists, Dictionary<Guid, List<string>> genresByArtist)
    {
        var remaining = topArtists.OrderByDescending(a => a.Score).ToList();
        var clusters = new List<GenreCluster>();

        while (remaining.Count > 0)
        {
            var seed = remaining[0];
            var seedGenres = genresByArtist.TryGetValue(seed.ArtistId, out var sg) ? sg : new List<string>();

            var members = new List<ArtistPlayScore> { seed };
            for (int i = 1; i < remaining.Count; i++)
            {
                var candidate = remaining[i];
                var candidateGenres = genresByArtist.TryGetValue(candidate.ArtistId, out var cg) ? cg : new List<string>();
                if (seedGenres.Count == 0 && candidateGenres.Count == 0) continue;
                if (seedGenres.Intersect(candidateGenres, StringComparer.OrdinalIgnoreCase).Any())
                {
                    members.Add(candidate);
                }
            }

            var allGenres = members
                .SelectMany(m => genresByArtist.TryGetValue(m.ArtistId, out var g) ? g : new List<string>())
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .ToList();

            var dominantTag = allGenres
                .GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => g.Key.Length)
                .Select(g => g.Key)
                .FirstOrDefault();

            clusters.Add(new GenreCluster
            {
                Members = members,
                DominantTag = dominantTag,
                AllGenres = allGenres.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                TotalScore = members.Sum(m => m.Score)
            });

            remaining.RemoveAll(r => members.Contains(r));
        }

        return clusters.Where(c => c.Members.Count >= 3 || c.Members.Count == 1 && c.TotalScore >= 5).ToList();
    }

    private static MusicAccessFilter BuildAccessFilter(UserProfile profile)
    {
        var musicRatings = profile.AllowedMusicRatings ?? new List<string>();
        return new MusicAccessFilter
        {
            HasAllLibraryAccess = profile.HasAllLibraryAccess,
            AllowedLibraryIds = profile.AllowedLibraryIds ?? new List<Guid>(),
            AllowedRatings = musicRatings,
            BlockUnratedContent = profile.BlockUnratedContent
        };
    }

    private static GeneratedMixSummaryVM MapSummary(GeneratedMix m, MixInReach reach) => new()
    {
        Id = m.Id,
        Slot = m.Slot,
        Name = m.Name,
        DescriptionTag = m.DescriptionTag,
        ArtworkUrl = reach.ArtworkUrl,
        TrackCount = reach.TrackOrder.Count,
        Kind = m.Kind.ToString(),
        GeneratedAt = m.GeneratedAt,
        LastDriftAt = m.LastDriftAt
    };

    private static ArtistTrackVM MapArtistTrack(Track t) => new()
    {
        Id = t.Id,
        Title = t.Title,
        Artist = t.Artist,
        TrackNumber = t.TrackNumber,
        DiscNumber = t.DiscNumber,
        DurationSeconds = t.DurationSeconds,
        ContentRating = t.ContentRating,
        AlbumId = t.AlbumId,
        AlbumTitle = t.Album?.Title,
        AlbumArtworkUrl = AlbumCoverArt.For(t.Album),
        IsLiked = false,
        GlobalListeners = t.GlobalListeners,
        PopularitySource = t.PopularitySource,
        GlobalPlays = t.GlobalPlays
    };

    private sealed class GenreCluster
    {
        public required List<ArtistPlayScore> Members { get; init; }
        public string? DominantTag { get; init; }
        public required List<string> AllGenres { get; init; }
        public required double TotalScore { get; init; }
    }

    public async Task<RadioQueueVM> StartRadioAsync(Guid profileId, MusicAccessFilter access, RadioSeed seed, int size)
    {
        return await BuildRadioQueueAsync(profileId, access, seed, Array.Empty<Guid>(), size);
    }

    public async Task<RadioQueueVM> ExtendRadioAsync(Guid profileId, MusicAccessFilter access, RadioSeed seed, IEnumerable<Guid> excludeTrackIds, int size)
    {
        return await BuildRadioQueueAsync(profileId, access, seed, excludeTrackIds, size);
    }

    private async Task<RadioQueueVM> BuildRadioQueueAsync(Guid profileId, MusicAccessFilter access, RadioSeed seed, IEnumerable<Guid> excludeTrackIds, int size)
    {
        var excludeSet = excludeTrackIds?.ToHashSet() ?? new HashSet<Guid>();
        var seedLabel = "Radio";
        var seedArtistId = seed.ArtistId;
        var seedGenres = new List<string>();
        var candidates = new List<Track>();

        if (seed.Kind == StationSeedKind.Artist && seed.ArtistId.HasValue)
        {
            var artistId = seed.ArtistId.Value;
            seedGenres = await _repo.GetAlbumGenresForArtistAsync(artistId);
            var artist = await _musicRepo.GetArtistByIdAsync(artistId, access);
            seedLabel = artist?.Name != null ? $"{artist.Name} Radio" : "Artist Radio";

            var seedShare = Math.Max(5, size * 30 / 100);
            var seedTracks = await _repo.GetTopTracksByArtistAsync(artistId, access, profileId, seedShare * 2, 3);
            candidates.AddRange(seedTracks.Where(t => !excludeSet.Contains(t.Id)).Take(seedShare));
        }
        else if (seed.Kind == StationSeedKind.Track && seed.TrackId.HasValue)
        {
            var track = await _musicRepo.GetTrackByIdAsync(seed.TrackId.Value, access);
            if (track == null) return new RadioQueueVM { SeedKind = seed.Kind.ToString(), SeedTrackId = seed.TrackId, SeedLabel = "Radio" };

            seedLabel = $"{track.Title} Radio";
            seedArtistId = null;
            if (track.AlbumId.HasValue)
            {
                var album = await _musicRepo.GetAlbumByIdAsync(track.AlbumId.Value, MusicAccessFilter.Unrestricted);
                if (album != null)
                {
                    track.Album ??= album;
                    seedArtistId = album.ArtistId;
                    if (!string.IsNullOrWhiteSpace(album.Genre)) seedGenres.Add(album.Genre);
                    if (seedGenres.Count == 0 && seedArtistId.HasValue)
                    {
                        seedGenres = await _repo.GetAlbumGenresForArtistAsync(seedArtistId.Value);
                    }
                }
            }

            if (!excludeSet.Contains(track.Id)) candidates.Add(track);
            if (seedArtistId.HasValue)
            {
                var seedShare = Math.Max(3, size * 20 / 100);
                var artistTracks = await _repo.GetTopTracksByArtistAsync(seedArtistId.Value, access, profileId, seedShare * 2, 3);
                candidates.AddRange(artistTracks.Where(t => !excludeSet.Contains(t.Id) && t.Id != track.Id).Take(seedShare));
            }
        }
        else if (seed.Kind == StationSeedKind.Genre && !string.IsNullOrWhiteSpace(seed.Genre))
        {
            seedGenres.Add(seed.Genre);
            seedLabel = $"{seed.Genre} Radio";
            var genreShare = Math.Max(15, size * 60 / 100);
            var genreTracks = await _repo.GetTracksByGenreAsync(seed.Genre, access, excludeSet, genreShare);
            candidates.AddRange(genreTracks);
        }

        if (seedGenres.Count > 0)
        {
            var allExcludes = excludeSet.Concat(candidates.Select(c => c.Id)).ToHashSet();
            var fillShare = Math.Max(5, size - candidates.Count);
            var sameGenre = await _repo.GetTopTracksByGenresAsync(seedGenres, access, seedArtistId, allExcludes, fillShare * 2);
            candidates.AddRange(sameGenre.Where(t => !allExcludes.Contains(t.Id)).Take(fillShare));
        }

        if (seedGenres.Count > 0 && candidates.Count < size)
        {
            var existingIds = candidates.Select(c => c.Id).Concat(excludeSet).ToHashSet();
            var liked = await _repo.GetLikedTracksByGenreAsync(profileId, seedGenres, access, (size - candidates.Count) * 2);
            foreach (var t in liked)
            {
                if (existingIds.Add(t.Id))
                {
                    candidates.Add(t);
                    if (candidates.Count >= size) break;
                }
            }
        }

        var deduped = DedupeBySong(candidates);
        var interleaved = InterleaveForVariety(deduped, maxConsecutiveSameArtist: 1, maxPerArtist: 3);
        var final = interleaved.Take(size).ToList();

        return new RadioQueueVM
        {
            SeedKind = seed.Kind.ToString(),
            SeedArtistId = seed.ArtistId,
            SeedTrackId = seed.TrackId,
            SeedGenre = seed.Genre,
            SeedLabel = seedLabel,
            Tracks = final.Select(MapMixTrack).ToList()
        };
    }

    public async Task<List<StationVM>> GetStationsForProfileAsync(Guid profileId, MusicAccessFilter access)
    {
        var stations = await _repo.GetStationsForProfileAsync(profileId);
        var results = new List<StationVM>(stations.Count);
        foreach (var s in stations)
        {
            if (await EnrichStationVMAsync(s, access) is { } station) results.Add(station);
        }
        return results;
    }

    public async Task<StationVM?> SaveStationAsync(Guid profileId, MusicAccessFilter access, string name, RadioSeed seed)
    {
        var trimmed = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (trimmed == null) trimmed = await ResolveDefaultStationNameAsync(access, seed);
        if (string.IsNullOrWhiteSpace(trimmed)) return null;
        if (!await SeedInReachAsync(access, seed)) return null;

        var station = new Station
        {
            ProfileId = profileId,
            Name = trimmed,
            SeedKind = seed.Kind,
            SeedArtistId = seed.ArtistId,
            SeedTrackId = seed.TrackId,
            SeedGenre = seed.Genre,
            CreatedAt = DateTime.UtcNow,
            LastPlayedAt = DateTime.UtcNow
        };
        await _repo.AddStationAsync(station);
        return await EnrichStationVMAsync(station, access);
    }

    public async Task DeleteStationAsync(Guid profileId, Guid stationId)
    {
        var station = await _repo.GetStationByIdAsync(stationId, profileId);
        if (station == null) return;
        await _repo.DeleteStationAsync(station);
    }

    public async Task TouchStationLastPlayedAsync(Guid profileId, Guid stationId)
    {
        var station = await _repo.GetStationByIdAsync(stationId, profileId);
        if (station == null) return;
        station.LastPlayedAt = DateTime.UtcNow;
        await _repo.UpdateStationAsync(station);
    }

    private async Task<bool> SeedInReachAsync(MusicAccessFilter access, RadioSeed seed) => seed.Kind switch
    {
        StationSeedKind.Artist => seed.ArtistId is Guid artistId && await _musicRepo.GetArtistByIdAsync(artistId, access) != null,
        StationSeedKind.Track => seed.TrackId is Guid trackId && await _musicRepo.GetTrackByIdAsync(trackId, access) != null,
        _ => true
    };

    private async Task<StationVM?> EnrichStationVMAsync(Station s, MusicAccessFilter access)
    {
        string? artwork = null;
        string? subtitle = null;
        switch (s.SeedKind)
        {
            case StationSeedKind.Artist when s.SeedArtistId.HasValue:
                var artist = await _musicRepo.GetArtistByIdAsync(s.SeedArtistId.Value, access);
                if (artist == null && access.IsRestricted) return null;
                if (artist != null)
                {
                    artwork = artist.ArtworkUrl ?? artist.BackgroundUrl;
                    subtitle = $"Artist · {artist.Name}";
                }
                break;
            case StationSeedKind.Track when s.SeedTrackId.HasValue:
                var track = await _musicRepo.GetTrackByIdAsync(s.SeedTrackId.Value, access);
                if (track == null && access.IsRestricted) return null;
                if (track != null)
                {
                    if (track.AlbumId.HasValue)
                    {
                        var album = await _musicRepo.GetAlbumByIdAsync(track.AlbumId.Value, MusicAccessFilter.Unrestricted);
                        artwork = AlbumCoverArt.For(album);
                    }
                    subtitle = $"Track · {track.Title}";
                }
                break;
            case StationSeedKind.Genre when !string.IsNullOrWhiteSpace(s.SeedGenre):
                subtitle = $"Genre · {s.SeedGenre}";
                break;
        }
        return new StationVM
        {
            Id = s.Id,
            Name = s.Name,
            SeedKind = s.SeedKind.ToString(),
            SeedArtistId = s.SeedArtistId,
            SeedTrackId = s.SeedTrackId,
            SeedGenre = s.SeedGenre,
            ArtworkUrl = artwork,
            SubtitleHint = subtitle,
            CreatedAt = s.CreatedAt,
            LastPlayedAt = s.LastPlayedAt
        };
    }

    private async Task<string?> ResolveDefaultStationNameAsync(MusicAccessFilter access, RadioSeed seed)
    {
        switch (seed.Kind)
        {
            case StationSeedKind.Artist when seed.ArtistId.HasValue:
                var artist = await _musicRepo.GetArtistByIdAsync(seed.ArtistId.Value, access);
                return artist != null ? $"{artist.Name} Radio" : null;
            case StationSeedKind.Track when seed.TrackId.HasValue:
                var track = await _musicRepo.GetTrackByIdAsync(seed.TrackId.Value, access);
                return track != null ? $"{track.Title} Radio" : null;
            case StationSeedKind.Genre when !string.IsNullOrWhiteSpace(seed.Genre):
                return $"{seed.Genre} Radio";
        }
        return null;
    }

    private static TrackVM MapMixTrack(Track t) => new()
    {
        Id = t.Id,
        Title = t.Title,
        SortTitle = t.SortTitle,
        Artist = t.Artist,
        TrackNumber = t.TrackNumber,
        DiscNumber = t.DiscNumber,
        DurationSeconds = t.DurationSeconds,
        ContentRating = t.ContentRating,
        AlbumId = t.AlbumId,
        AlbumTitle = t.Album?.Title,
        AlbumArtworkUrl = AlbumCoverArt.For(t.Album),
        IsLiked = false,
        LockedFields = t.LockedFields ?? new List<string>()
    };

    public async Task<List<int>> GetYearsWithHistoryAsync(Guid profileId)
    {
        return await _repo.GetYearsWithHistoryAsync(profileId);
    }

    public async Task<YearRecapVM> GetYearRecapAsync(Guid profileId, MusicAccessFilter access, int year)
    {
        var plays = await _repo.GetPlaysForYearAsync(profileId, access, year);
        var recap = new YearRecapVM { Year = year, TotalPlays = plays.Count };
        if (plays.Count == 0)
        {
            recap.PlaysByDayOfWeek = Enumerable.Repeat(0, 7).ToList();
            recap.PlaysByHour = Enumerable.Repeat(0, 24).ToList();
            return recap;
        }

        recap.TotalListeningSeconds = plays.Sum(p => (long)p.DurationListenedSeconds);
        recap.DistinctTrackCount = plays.Select(p => p.TrackId).Distinct().Count();
        recap.DistinctArtistCount = plays.Where(p => p.ArtistId.HasValue).Select(p => p.ArtistId!.Value).Distinct().Count();
        recap.DistinctAlbumCount = plays.Where(p => p.AlbumId.HasValue).Select(p => p.AlbumId!.Value).Distinct().Count();

        recap.TopTracks = plays
            .GroupBy(p => p.TrackId)
            .Select(g => new YearRecapTrackVM
            {
                Id = g.Key,
                Title = g.First().TrackTitle,
                Artist = g.First().TrackArtist ?? g.First().ArtistName,
                AlbumTitle = g.First().AlbumTitle,
                AlbumArtworkUrl = AlbumCoverArt.Resolve(g.First().AlbumArtworkUrl, g.First().ArtistArtworkUrl),
                PlayCount = g.Count()
            })
            .OrderByDescending(t => t.PlayCount)
            .Take(20)
            .ToList();

        recap.TopArtists = plays
            .Where(p => p.ArtistId.HasValue)
            .GroupBy(p => p.ArtistId!.Value)
            .Select(g => new YearRecapArtistVM
            {
                Id = g.Key,
                Name = g.First().ArtistName ?? "Unknown",
                ArtworkUrl = g.First().ArtistArtworkUrl,
                PlayCount = g.Count()
            })
            .OrderByDescending(a => a.PlayCount)
            .Take(10)
            .ToList();

        var genreGroups = plays
            .Where(p => !string.IsNullOrWhiteSpace(p.AlbumGenre))
            .GroupBy(p => p.AlbumGenre!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .Take(10)
            .ToList();
        var genreTotal = genreGroups.Sum(g => g.Count);
        recap.TopGenres = genreGroups
            .Select(g => new YearRecapGenreVM
            {
                Name = g.Name,
                PlayCount = g.Count,
                Percent = genreTotal > 0 ? (int)Math.Round(g.Count * 100.0 / genreTotal) : 0
            })
            .ToList();

        var dowCounts = new int[7];
        var hourCounts = new int[24];
        foreach (var p in plays)
        {
            dowCounts[(int)p.PlayedAt.DayOfWeek]++;
            hourCounts[p.PlayedAt.Hour]++;
        }
        recap.PlaysByDayOfWeek = dowCounts.ToList();
        recap.PlaysByHour = hourCounts.ToList();

        var peakDow = 0;
        for (int i = 1; i < 7; i++) if (dowCounts[i] > dowCounts[peakDow]) peakDow = i;
        recap.PeakDayOfWeekLabel = new[] { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" }[peakDow];

        var peakHour = 0;
        for (int i = 1; i < 24; i++) if (hourCounts[i] > hourCounts[peakHour]) peakHour = i;
        recap.PeakHourLabel = FormatHour(peakHour);

        var newArtistIds = await _repo.GetArtistsFirstPlayedInYearAsync(profileId, access, year);
        recap.NewDiscoveries = plays
            .Where(p => p.ArtistId.HasValue && newArtistIds.Contains(p.ArtistId.Value))
            .GroupBy(p => p.ArtistId!.Value)
            .Select(g => new YearRecapArtistVM
            {
                Id = g.Key,
                Name = g.First().ArtistName ?? "Unknown",
                ArtworkUrl = g.First().ArtistArtworkUrl,
                PlayCount = g.Count()
            })
            .OrderByDescending(a => a.PlayCount)
            .Take(12)
            .ToList();

        return recap;
    }

    private static string FormatHour(int hour)
    {
        if (hour == 0) return "12 AM";
        if (hour == 12) return "12 PM";
        return hour < 12 ? $"{hour} AM" : $"{hour - 12} PM";
    }

    private static ArtistVM MapArtistVm(Domain.Entities.Media.Artist a) => new()
    {
        Id = a.Id,
        Name = a.Name,
        SortName = a.SortName,
        Biography = a.Biography,
        BiographySource = a.BiographySource,
        ArtworkUrl = a.ArtworkUrl,
        BackgroundUrl = a.BackgroundUrl,
        BannerUrl = a.BannerUrl,
        ClearLogoUrl = a.ClearLogoUrl,
        LibraryId = a.LibraryId,
        LockedFields = a.LockedFields ?? new List<string>()
    };

    private static readonly TimeSpan SimilarityCacheTtl = TimeSpan.FromDays(30);
    private const int CoPlayedArtistLimit = 12;

    // Kept separate from GetSimilarArtistsAsync rather than blended into it. That
    // one is ListenBrainz's (or Last.fm's) global opinion of what sounds alike; this is what this
    // server actually plays alongside the artist. Merging them would put two
    // different claims under one heading, and a server with little history would
    // silently shift the meaning of the row rather than simply not showing this
    // one.
    public async Task<List<ArtistVM>> GetCoPlayedArtistsAsync(Guid artistId, MusicAccessFilter access)
    {
        var artists = await _musicRepo.GetCoPlayedArtistsAsync(artistId, access, CoPlayedArtistLimit);
        return artists.Select(MapArtistVm).ToList();
    }

    public async Task<List<ArtistVM>> GetSimilarArtistsAsync(Guid artistId, MusicAccessFilter access, CancellationToken cancellationToken)
    {
        var artist = await _musicRepo.GetArtistByIdAsync(artistId, access);
        if (artist == null) return new List<ArtistVM>();

        var cached = await _repo.GetSimilaritiesAsync(artistId);
        var fresh = cached.Any() && (DateTime.UtcNow - cached.Max(s => s.FetchedAt)) < SimilarityCacheTtl;

        if (!fresh)
        {
            var musicBrainzId = await ArtistMusicBrainzIdAsync(artist.Name, artist.MusicBrainzId, cancellationToken);
            var (fetched, source) = await FetchSimilarArtistsAsync(new ArtistQuery(artist.Name, musicBrainzId), 30, cancellationToken);
            if (fetched.Count > 0)
            {
                var fetchedAt = DateTime.UtcNow;
                var entries = fetched.Select(f => new ArtistSimilarity
                {
                    ArtistId = artistId,
                    SimilarArtistName = f.Name,
                    SimilarArtistMusicBrainzId = f.MusicBrainzId,
                    Score = f.Score,
                    Source = source,
                    FetchedAt = fetchedAt
                }).ToList();
                await _repo.ReplaceSimilaritiesAsync(artistId, entries);
                cached = entries;
            }
        }

        if (cached.Count == 0) return new List<ArtistVM>();

        var ranked = cached.OrderByDescending(c => c.Score).Select(c => (c.SimilarArtistName, c.SimilarArtistMusicBrainzId)).ToList();
        var ordered = new List<ArtistVM>();
        var seen = new HashSet<Guid> { artistId };
        foreach (var match in await MatchLocalArtistsAsync(ranked, access))
        {
            if (!seen.Add(match.Id)) continue;
            ordered.Add(MapArtistVm(match));
            if (ordered.Count >= 12) break;
        }
        return ordered;
    }

    private async Task<List<Artist>> MatchLocalArtistsAsync(IReadOnlyList<(string Name, string? MusicBrainzId)> ranked, MusicAccessFilter access)
    {
        var byId = await _repo.GetArtistsByMusicBrainzIdsAsync(ranked.Select(r => r.MusicBrainzId).OfType<string>(), access);
        var byName = await _repo.GetArtistsByNamesAsync(ranked.Select(r => r.Name), access);
        var matches = new List<Artist>();
        foreach (var (name, musicBrainzId) in ranked)
        {
            if (musicBrainzId != null && byId.TryGetValue(musicBrainzId, out var byMusicBrainzId)) matches.Add(byMusicBrainzId);
            else if (byName.TryGetValue(name, out var byArtistName)) matches.Add(byArtistName);
        }
        return matches;
    }

    private async Task<(IReadOnlyList<SimilarArtistResult> Results, string Source)> FetchSimilarArtistsAsync(ArtistQuery query, int limit, CancellationToken cancellationToken)
    {
        foreach (var provider in await _sources.SimilarityAsync(cancellationToken))
        {
            try
            {
                var results = await provider.GetSimilarArtistsAsync(query, limit, cancellationToken);
                if (results.Count > 0) return (results, provider.SimilaritySource);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "{Provider} similar-artist lookup failed for {Artist}", provider.Name, query.Name);
            }
        }
        return (Array.Empty<SimilarArtistResult>(), string.Empty);
    }

    private async Task<string?> ArtistMusicBrainzIdAsync(string artistName, string? knownId, CancellationToken cancellationToken)
    {
        var stored = string.IsNullOrWhiteSpace(knownId) ? await _musicBrainzIdCache.GetArtistIdAsync(artistName, cancellationToken) : knownId;
        var resolution = await _musicBrainzIds.ResolveAsync(artistName, stored, cancellationToken);
        if (resolution.MusicBrainzId != null && string.IsNullOrWhiteSpace(stored))
        {
            await _musicBrainzIdCache.SetArtistIdAsync(artistName, resolution.MusicBrainzId, cancellationToken);
        }
        return resolution.MusicBrainzId;
    }

    private static readonly Dictionary<string, (string[] Tags, string[] GenreKeywords)> MoodDefinitions = new()
    {
        ["Focus"] = (
            new[] { "instrumental", "ambient", "classical", "post-rock", "soundtrack", "minimal", "lo-fi", "study" },
            new[] { "classical", "ambient", "instrumental", "soundtrack", "score", "jazz" }
        ),
        ["Energetic"] = (
            new[] { "electronic", "dance", "edm", "house", "techno", "rock", "punk", "hip-hop", "high-energy", "workout" },
            new[] { "electronic", "dance", "rock", "metal", "punk", "hip-hop", "rap", "edm" }
        ),
        ["Chill"] = (
            new[] { "chill", "chillout", "downtempo", "lounge", "acoustic", "mellow", "indie", "folk", "trip-hop" },
            new[] { "indie", "folk", "acoustic", "alternative", "jazz", "soul" }
        ),
        ["Late Night"] = (
            new[] { "ambient", "jazz", "blues", "soul", "r&b", "trip-hop", "downtempo", "vaporwave", "nocturnal" },
            new[] { "jazz", "blues", "r&b", "soul", "ambient", "trip-hop" }
        )
    };

    private async Task RefreshWeeklyMixesForProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var profile = await _userRepo.GetProfileByIdAsync(profileId);
        if (profile == null) return;
        var settings = await _settingsRepo.GetSettingsAsync();
        if (!settings.EnableWeeklyMixes) return;
        var access = BuildAccessFilter(profile);

        try
        {
            await GenerateDiscoverMixAsync(profileId, access, settings, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Discover Mix generation failed for {Profile}", profileId);
        }

        try
        {
            await GenerateMoodMixesAsync(profileId, access, settings, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mood Mix generation failed for {Profile}", profileId);
        }

        try
        {
            await GenerateReleaseRadarAsync(profileId, access, settings, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Release Radar generation failed for {Profile}", profileId);
        }

        await _notifier.NotifyMusicMixesUpdatedAsync(profileId);
    }

    public async Task RefreshWeeklyMixesForAllAsync(CancellationToken cancellationToken)
    {
        var profileIds = await _repo.GetProfileIdsWithRecentActivityAsync(30);
        foreach (var pid in profileIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { await RefreshWeeklyMixesForProfileAsync(pid, cancellationToken); }
            catch (Exception ex) { _logger.LogWarning(ex, "Weekly mix refresh failed for profile {ProfileId}", pid); }
        }

        var settings = await _settingsRepo.GetSettingsForUpdateAsync();
        settings.WeeklyMixLastRefreshedAt = DateTime.UtcNow;
        await _settingsRepo.SaveChangesAsync();
    }

    private async Task GenerateDiscoverMixAsync(Guid profileId, MusicAccessFilter access, Domain.Entities.Settings.ServerSetting settings, CancellationToken cancellationToken)
    {
        var topArtists = await _repo.GetTopArtistsForProfileAsync(profileId, access, 90, 30);
        if (topArtists.Count < 3) return;

        var playedTrackIds = await GetRecentlyPlayedTrackIdsAsync(profileId, access);
        var candidates = new List<Track>();
        var seenTrackIds = new HashSet<Guid>(playedTrackIds);
        var seenArtistIds = topArtists.Select(a => a.ArtistId).ToHashSet();

        if ((await _sources.SimilarityAsync(cancellationToken)).Count > 0)
        {
            foreach (var seed in topArtists.Take(15))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var musicBrainzId = await ArtistMusicBrainzIdAsync(seed.ArtistName, null, cancellationToken);
                var (similar, _) = await FetchSimilarArtistsAsync(new ArtistQuery(seed.ArtistName, musicBrainzId), 10, cancellationToken);
                var matches = await MatchLocalArtistsAsync(similar.Select(r => (r.Name, r.MusicBrainzId)).ToList(), access);
                foreach (var artistEntity in matches)
                {
                    if (!seenArtistIds.Add(artistEntity.Id)) continue;
                    var tracks = await _repo.GetTopTracksByArtistAsync(artistEntity.Id, access, profileId, 3, 2);
                    foreach (var t in tracks)
                    {
                        if (seenTrackIds.Add(t.Id)) candidates.Add(t);
                    }
                    if (candidates.Count >= settings.DailyMixSize * 2) break;
                }
                if (candidates.Count >= settings.DailyMixSize * 2) break;
            }
        }

        if (candidates.Count < settings.DailyMixSize)
        {
            var genres = (await _repo.GetGenresForArtistsAsync(topArtists.Select(a => a.ArtistId)))
                .SelectMany(kv => kv.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var genreFill = await _repo.GetTopTracksByGenresAsync(genres, access, null, seenTrackIds, settings.DailyMixSize);
            foreach (var t in genreFill)
            {
                if (seenTrackIds.Add(t.Id)) candidates.Add(t);
            }
        }

        if (candidates.Count == 0) return;

        var deduped = DedupeBySong(candidates);
        var interleaved = InterleaveForVariety(deduped, 1, 3).Take(settings.DailyMixSize).ToList();
        var artwork = AlbumCoverArt.FirstFor(interleaved);

        var existing = await _repo.GetMixesForProfileAsync(profileId, GeneratedMixKind.DiscoverMix);
        var slot1 = existing.FirstOrDefault(m => m.Slot == 1);
        var trackIds = interleaved.Select(t => t.Id).ToList();
        if (slot1 != null)
        {
            slot1.Name = "Discover Mix";
            slot1.DescriptionTag = "Fresh finds";
            slot1.ArtworkUrl = artwork;
            slot1.TrackOrder = trackIds;
            await _repo.SaveMixAsync(slot1);
        }
        else
        {
            await _repo.SaveMixAsync(new GeneratedMix
            {
                ProfileId = profileId,
                Slot = 1,
                Name = "Discover Mix",
                DescriptionTag = "Fresh finds",
                Kind = GeneratedMixKind.DiscoverMix,
                ArtworkUrl = artwork,
                GeneratedAt = DateTime.UtcNow,
                TrackOrder = trackIds
            });
        }
    }

    private async Task GenerateMoodMixesAsync(Guid profileId, MusicAccessFilter access, Domain.Entities.Settings.ServerSetting settings, CancellationToken cancellationToken)
    {
        var topArtists = await _repo.GetTopArtistsForProfileAsync(profileId, access, 180, 50);
        if (topArtists.Count < 3) return;

        var artistTags = new Dictionary<Guid, List<string>>();
        foreach (var artist in topArtists)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tags = await _repo.GetArtistTagsAsync(artist.ArtistId);
            artistTags[artist.ArtistId] = tags.Select(t => t.Tag.ToLowerInvariant()).ToList();
        }

        var artistGenres = await _repo.GetGenresForArtistsAsync(topArtists.Select(a => a.ArtistId));

        var moodList = MoodDefinitions.ToList();
        var producedSlots = new List<int>();
        for (int i = 0; i < moodList.Count; i++)
        {
            var (moodName, def) = (moodList[i].Key, moodList[i].Value);
            var matchingArtists = new List<Guid>();
            foreach (var artist in topArtists)
            {
                var tags = artistTags.TryGetValue(artist.ArtistId, out var t) ? t : new List<string>();
                var genres = artistGenres.TryGetValue(artist.ArtistId, out var g) ? g.Select(s => s.ToLowerInvariant()).ToList() : new List<string>();
                var tagMatch = tags.Any(tag => def.Tags.Any(mt => tag.Contains(mt, StringComparison.OrdinalIgnoreCase)));
                var genreMatch = genres.Any(genre => def.GenreKeywords.Any(gk => genre.Contains(gk, StringComparison.OrdinalIgnoreCase)));
                if (tagMatch || genreMatch) matchingArtists.Add(artist.ArtistId);
            }

            if (matchingArtists.Count == 0) continue;

            var candidates = new List<Track>();
            var seen = new HashSet<Guid>();
            foreach (var artistId in matchingArtists.Take(20))
            {
                var tracks = await _repo.GetTopTracksByArtistAsync(artistId, access, profileId, 4, 2);
                foreach (var t in tracks)
                {
                    if (seen.Add(t.Id)) candidates.Add(t);
                }
                if (candidates.Count >= settings.DailyMixSize) break;
            }

            if (candidates.Count == 0) continue;

            var interleaved = InterleaveForVariety(DedupeBySong(candidates), 1, 3).Take(settings.DailyMixSize).ToList();
            var artwork = AlbumCoverArt.FirstFor(interleaved);
            var trackIds = interleaved.Select(t => t.Id).ToList();

            var existing = await _repo.GetMixesForProfileAsync(profileId, GeneratedMixKind.MoodMix);
            var slot = i + 1;
            var slotMix = existing.FirstOrDefault(m => m.Slot == slot);
            if (slotMix != null)
            {
                slotMix.Name = moodName;
                slotMix.DescriptionTag = "Mood";
                slotMix.ArtworkUrl = artwork;
                slotMix.TrackOrder = trackIds;
                await _repo.SaveMixAsync(slotMix);
            }
            else
            {
                await _repo.SaveMixAsync(new GeneratedMix
                {
                    ProfileId = profileId,
                    Slot = slot,
                    Name = moodName,
                    DescriptionTag = "Mood",
                    Kind = GeneratedMixKind.MoodMix,
                    ArtworkUrl = artwork,
                    GeneratedAt = DateTime.UtcNow,
                    TrackOrder = trackIds
                });
            }

            producedSlots.Add(slot);
        }

        var existingMoodMixes = await _repo.GetMixesForProfileAsync(profileId, GeneratedMixKind.MoodMix);
        var staleMoodSlots = existingMoodMixes
            .Where(m => !producedSlots.Contains(m.Slot))
            .Select(m => m.Slot)
            .ToList();
        await _repo.DeleteMixSlotsAsync(profileId, GeneratedMixKind.MoodMix, staleMoodSlots);
    }

    private async Task<HashSet<Guid>> GetRecentlyPlayedTrackIdsAsync(Guid profileId, MusicAccessFilter access)
    {
        var recent = await _repo.GetRecentTopPlayedTracksAsync(profileId, access, 365, 500);
        return recent.Select(t => t.Id).ToHashSet();
    }

    private async Task GenerateReleaseRadarAsync(Guid profileId, MusicAccessFilter access, Domain.Entities.Settings.ServerSetting settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var activeArtistIds = await _repo.GetActiveArtistIdsForProfileAsync(profileId, 60);
        if (activeArtistIds.Count < 3)
        {
            await _repo.DeleteMixesForProfileAsync(profileId, GeneratedMixKind.ReleaseRadar);
            return;
        }

        var candidates = await _repo.GetRecentlyAddedTracksByArtistsAsync(activeArtistIds, access, 30, 100);
        if (candidates.Count == 0)
        {
            await _repo.DeleteMixesForProfileAsync(profileId, GeneratedMixKind.ReleaseRadar);
            return;
        }

        var deduped = DedupeBySong(candidates);
        var interleaved = InterleaveForVariety(deduped, 1, 3).Take(Math.Max(20, settings.DailyMixSize)).ToList();
        var trackIds = interleaved.Select(t => t.Id).ToList();
        var artwork = AlbumCoverArt.FirstFor(interleaved);

        var existing = await _repo.GetMixesForProfileAsync(profileId, GeneratedMixKind.ReleaseRadar);
        var slotMix = existing.FirstOrDefault(m => m.Slot == 1);
        if (slotMix != null)
        {
            slotMix.Name = "Release Radar";
            slotMix.DescriptionTag = "New from artists you love";
            slotMix.ArtworkUrl = artwork;
            slotMix.TrackOrder = trackIds;
            await _repo.SaveMixAsync(slotMix);
        }
        else
        {
            await _repo.SaveMixAsync(new GeneratedMix
            {
                ProfileId = profileId,
                Slot = 1,
                Name = "Release Radar",
                DescriptionTag = "New from artists you love",
                Kind = GeneratedMixKind.ReleaseRadar,
                ArtworkUrl = artwork,
                GeneratedAt = DateTime.UtcNow,
                TrackOrder = trackIds
            });
        }
    }
}

public class GeneratedMixSummaryVM
{
    public Guid Id { get; set; }
    public int Slot { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? DescriptionTag { get; set; }
    public string? ArtworkUrl { get; set; }
    public int TrackCount { get; set; }
    public string Kind { get; set; } = "DailyMix";
    public DateTime GeneratedAt { get; set; }
    public DateTime? LastDriftAt { get; set; }
}

public class GeneratedMixDetailVM
{
    public Guid Id { get; set; }
    public int Slot { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? DescriptionTag { get; set; }
    // DailyMix, DiscoverMix, MoodMix, ReleaseRadar - or, for an AI playlist,
    // AiPlaylist, Bridge, Blend or Requested, with why it was made and the
    // request's words.
    public string Kind { get; set; } = "DailyMix";
    public string? Description { get; set; }
    public string? Prompt { get; set; }
    public string? ArtworkUrl { get; set; }
    public List<string> ArtworkUrls { get; set; } = new();
    public DateTime GeneratedAt { get; set; }
    public DateTime? LastDriftAt { get; set; }
    public List<TrackVM> Tracks { get; set; } = new();
}

public class BecauseYouPlayedRowVM
{
    public string Heading { get; set; } = string.Empty;
    public Guid SeedArtistId { get; set; }
    public List<ArtistTrackVM> Tracks { get; set; } = new();
}
