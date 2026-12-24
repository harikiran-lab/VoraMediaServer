using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;

namespace Vora.Application.Iptv;

public interface IIptvEpgService
{
    Task SyncEpgDataAsync(CancellationToken cancellationToken = default);
    Task LoadCacheIntoMemoryAsync();
    Task RemoveChannelsFromCacheAsync(List<string> channelIds);
    Dictionary<string, List<IptvProgramDto>> GetProgramsForChannels(List<string> channelIds, DateTime startTime, DateTime endTime);
    Task<Dictionary<string, List<IptvProgramDto>>> GetFilteredGuideAsync(Guid userId, Guid profileId, List<string> requestedChannelIds, DateTime startTime, DateTime endTime);
    IReadOnlyDictionary<Guid, IptvSourceSyncStats> GetAllSyncStats();
    IReadOnlySet<string> GetCoveredChannelIds();
    string? GuideLogoFor(string externalChannelId);
}

public class IptvSourceSyncStats
{
    public int TotalProgrammes { get; set; }
    public int MatchedProgrammes { get; set; }
    public int MatchedChannels { get; set; }
    public List<string> UnmatchedSamples { get; set; } = new();
    public DateTime SyncedAt { get; set; }
    public string? Error { get; set; }
}

public class IptvEpgService : IIptvEpgService
{
    private const string CacheFileName = "epg_cache.json";
    private const string IconsFileName = "epg_channel_icons.json";
    private const int EpgPastWindowHours = 4;
    private const int EpgFutureWindowDays = 3;
    private const string GzipExtension = ".gz";
    private const string UnratedRating = "NR";
    private const string RestrictedTitle = "Restricted Content";
    private const string RestrictedDescription = "This program exceeds the content rating limits for this profile.";

    private static readonly SemaphoreSlim _cacheLock = new(1, 1);
    private static ConcurrentDictionary<string, List<IptvProgramDto>> _memoryCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<Guid, IptvSourceSyncStats> _syncStats = new();
    private static HashSet<string> _channelsCovered = new(StringComparer.OrdinalIgnoreCase);
    private static ConcurrentDictionary<string, string> _channelIcons = new(StringComparer.OrdinalIgnoreCase);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<IptvEpgService> _logger;
    private readonly HdHomeRunGuideFeed _deviceGuide;
    private readonly string _cacheFilePath;
    private readonly string _iconsFilePath;

    public IptvEpgService(
        IServiceScopeFactory scopeFactory,
        IHttpClientFactory httpClientFactory,
        IOptions<StoragePathsOptions> storagePaths,
        ILogger<IptvEpgService> logger,
        IHdHomeRunClient? deviceClient = null,
        TimeProvider? timeProvider = null)
    {
        _scopeFactory = scopeFactory;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _deviceGuide = new HdHomeRunGuideFeed(httpClientFactory, deviceClient ?? new HdHomeRunClient(httpClientFactory), timeProvider ?? TimeProvider.System);

        var cacheDirectory = StorageRoots.EpgCache(storagePaths.Value);
        if (!Directory.Exists(cacheDirectory)) Directory.CreateDirectory(cacheDirectory);
        _cacheFilePath = Path.Combine(cacheDirectory, CacheFileName);
        _iconsFilePath = Path.Combine(cacheDirectory, IconsFileName);
    }

    public async Task LoadCacheIntoMemoryAsync()
    {
        await LoadIconsAsync();
        if (!File.Exists(_cacheFilePath)) return;

        try
        {
            await using var stream = File.OpenRead(_cacheFilePath);
            var diskCache = await JsonSerializer.DeserializeAsync<Dictionary<string, List<IptvProgramDto>>>(stream);

            if (diskCache != null)
            {
                _memoryCache = new ConcurrentDictionary<string, List<IptvProgramDto>>(diskCache, StringComparer.OrdinalIgnoreCase);
                _logger.LogInformation("Loaded {ChannelCount} channels of EPG data into memory.", _memoryCache.Count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load EPG cache from disk.");
        }
    }

    public Dictionary<string, List<IptvProgramDto>> GetProgramsForChannels(List<string> channelIds, DateTime startTime, DateTime endTime)
    {
        startTime = startTime.ToUniversalTime();
        endTime = endTime.ToUniversalTime();

        var result = new Dictionary<string, List<IptvProgramDto>>();

        foreach (var channelId in channelIds)
        {
            if (string.IsNullOrWhiteSpace(channelId)) continue;

            if (_memoryCache.TryGetValue(channelId, out var channelPrograms))
            {
                result[channelId] = channelPrograms
                    .Where(p => p.EndTime > startTime && p.StartTime < endTime)
                    .OrderBy(p => p.StartTime)
                    .ToList();
            }
            else
            {
                result[channelId] = new List<IptvProgramDto>();
            }
        }

        return result;
    }

    public async Task SyncEpgDataAsync(CancellationToken cancellationToken = default)
    {
        await _cacheLock.WaitAsync(cancellationToken);
        try
        {
            _logger.LogInformation("Starting global IPTV EPG sync across all active sources.");

            using var scope = _scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IIptvRepository>();
            var resolver = scope.ServiceProvider.GetRequiredService<IIptvUpstreamResolver>();

            var sources = await repository.GetActiveEpgSourcesAsync(cancellationToken);
            var activePlaylists = await repository.GetActivePlaylistsAsync(cancellationToken);
            var providerGuides = activePlaylists
                .Where(p => p.SourceType == IptvSourceType.Xtream && p.UseProviderGuide)
                .OrderBy(p => p.AddedAt)
                .ToList();
            var deviceGuides = activePlaylists
                .Where(p => p.SourceType == IptvSourceType.HdHomeRun && p.UseProviderGuide)
                .OrderBy(p => p.AddedAt)
                .ToList();
            var tunerPlaylistIds = activePlaylists.Where(p => p.SourceType == IptvSourceType.HdHomeRun).Select(p => p.Id).ToHashSet();
            if (sources.Count == 0 && providerGuides.Count == 0 && deviceGuides.Count == 0)
            {
                _logger.LogInformation("No active EPG sources configured — skipping sync.");
                return;
            }

            var allChannels = await repository.GetActiveChannelsAsync(cancellationToken);
            var cutoffTime = DateTime.UtcNow.AddHours(-EpgPastWindowHours);
            var maxFutureTime = DateTime.UtcNow.AddDays(EpgFutureWindowDays);

            var dbIdSamples = allChannels.Take(15).Select(c => c.ExternalChannelId).ToList();
            _logger.LogInformation("EPG sync: {ChannelCount} known channels in DB. Sample IDs: [{Samples}]",
                allChannels.Count,
                string.Join(", ", dbIdSamples));

            var mergedCache = new Dictionary<string, List<IptvProgramDto>>(StringComparer.OrdinalIgnoreCase);
            var claimedBy = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            var icons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var source in sources)
            {
                await SyncSourceAsync(repository, source, allChannels, tunerPlaylistIds, mergedCache, claimedBy, icons, cutoffTime, maxFutureTime, cancellationToken);
            }

            foreach (var playlist in providerGuides)
            {
                await SyncProviderGuideAsync(resolver, playlist, allChannels, mergedCache, claimedBy, icons, cutoffTime, maxFutureTime, cancellationToken);
            }

            foreach (var playlist in deviceGuides)
            {
                await SyncDeviceGuideAsync(playlist, allChannels, mergedCache, claimedBy, icons, cutoffTime, maxFutureTime, cancellationToken);
            }

            foreach (var kvp in mergedCache)
            {
                kvp.Value.Sort((a, b) => a.StartTime.CompareTo(b.StartTime));
            }

            await PersistCacheAsync(mergedCache, cancellationToken);
            await PersistIconsAsync(icons, cancellationToken);
            _channelIcons = new ConcurrentDictionary<string, string>(icons, StringComparer.OrdinalIgnoreCase);
            _memoryCache =new ConcurrentDictionary<string, List<IptvProgramDto>>(mergedCache, StringComparer.OrdinalIgnoreCase);
            _channelsCovered = new HashSet<string>(mergedCache.Keys, StringComparer.OrdinalIgnoreCase);

            _logger.LogInformation("Completed EPG sync. {ChannelCount} channels populated from {SourceCount} sources.", mergedCache.Count, sources.Count + providerGuides.Count + deviceGuides.Count);
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    public IReadOnlyDictionary<Guid, IptvSourceSyncStats> GetAllSyncStats() => _syncStats;

    public IReadOnlySet<string> GetCoveredChannelIds() => _channelsCovered;

    public string? GuideLogoFor(string externalChannelId) =>
        !string.IsNullOrWhiteSpace(externalChannelId) && _channelIcons.TryGetValue(externalChannelId, out var icon) ? icon : null;

    public async Task RemoveChannelsFromCacheAsync(List<string> channelIds)
    {
        await _cacheLock.WaitAsync();
        try
        {
            foreach (var id in channelIds)
            {
                _memoryCache.TryRemove(id, out _);
            }

            await using var fileStream = File.Create(_cacheFilePath);
            await JsonSerializer.SerializeAsync(fileStream, _memoryCache);
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    public async Task<Dictionary<string, List<IptvProgramDto>>> GetFilteredGuideAsync(Guid userId, Guid profileId, List<string> requestedChannelIds, DateTime startTime, DateTime endTime)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IIptvRepository>();
        var userManager = scope.ServiceProvider.GetRequiredService<IUserManager>();

        var user = await userManager.GetUserAccountAsync(userId);
        if (user is null) return new Dictionary<string, List<IptvProgramDto>>();

        var profile = user.Profiles.FirstOrDefault(p => p.Id == profileId);
        var allChannels = await repository.GetActiveChannelsAsync(CancellationToken.None);

        var validChannels = allChannels
            .Where(c => !c.IsHiddenByAdmin && IptvPlaylistAccess.Allows(user, profile, c.PlaylistId))
            .ToList();

        var validChannelIds = validChannels.Select(c => c.ExternalChannelId).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var targetIds = requestedChannelIds.Any()
            ? requestedChannelIds
            : validChannels.Select(c => c.ExternalChannelId).ToList();

        var allowedIds = targetIds.Where(id => validChannelIds.Contains(id)).ToList();

        var rawGuide = GetProgramsForChannels(allowedIds, startTime, endTime);

        if (profile == null) return rawGuide;

        return ApplyParentalControls(rawGuide, profile.AllowedTvRatings ?? new List<string>(), profile.BlockUnratedContent);
    }

    private async Task SyncSourceAsync(
        IIptvRepository repository,
        IptvEpgSource source,
        List<IptvChannel> allChannels,
        IReadOnlySet<Guid> tunerPlaylistIds,
        Dictionary<string, List<IptvProgramDto>> mergedCache,
        Dictionary<string, Guid> claimedBy,
        Dictionary<string, string> icons,
        DateTime cutoffTime,
        DateTime maxFutureTime,
        CancellationToken cancellationToken)
    {
        try
        {
            var parsed = new Dictionary<string, List<IptvProgramDto>>(StringComparer.OrdinalIgnoreCase);

            var httpClient = _httpClientFactory.CreateClient(IptvManager.HttpClientName);
            using var response = await httpClient.GetAsync(source.XmlTvUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            stream = await DecompressIfNeededAsync(stream, IsGzip(source.XmlTvUrl, response), cancellationToken);

            var stats = await XmlTvParser.ParseAsync(stream, allChannels, parsed, cutoffTime, maxFutureTime, cancellationToken, tunerPlaylistIds, icons);

            _syncStats[source.Id] = new IptvSourceSyncStats
            {
                TotalProgrammes = stats.ProgrammesSeen,
                MatchedProgrammes = stats.ProgrammesMatched,
                MatchedChannels = parsed.Count,
                UnmatchedSamples = stats.UnmatchedIdSamples.ToList(),
                SyncedAt = DateTime.UtcNow
            };

            _logger.LogInformation(
                "EPG source {Name}: parsed {Seen} programmes, matched {Matched} ({MatchedPct:P0}). Sample unmatched IDs: [{Unmatched}]",
                source.Name,
                stats.ProgrammesSeen,
                stats.ProgrammesMatched,
                stats.ProgrammesSeen == 0 ? 0 : (double)stats.ProgrammesMatched / stats.ProgrammesSeen,
                string.Join(", ", stats.UnmatchedIdSamples));

            ClaimChannelsForSource(source.Id, parsed, mergedCache, claimedBy);

            source.LastError = null;
            source.LastSyncedAt = DateTime.UtcNow;
            await repository.UpdateEpgSourceAsync(source);
        }
        catch (Exception ex)
        {
            var error = IptvUrlRedactor.Redact(ex.Message);
            _logger.LogError("Failed to process XMLTV for EPG source {Name} ({ErrorType}): {Error}", source.Name, ex.GetType().Name, error);
            source.LastError = error;
            await repository.UpdateEpgSourceAsync(source);
        }
    }

    private async Task SyncProviderGuideAsync(
        IIptvUpstreamResolver resolver,
        IptvPlaylist playlist,
        List<IptvChannel> allChannels,
        Dictionary<string, List<IptvProgramDto>> mergedCache,
        Dictionary<string, Guid> claimedBy,
        Dictionary<string, string> icons,
        DateTime cutoffTime,
        DateTime maxFutureTime,
        CancellationToken cancellationToken)
    {
        string? password = null;
        try
        {
            var account = resolver.XtreamAccountFor(playlist);
            password = account.Password;

            var httpClient = _httpClientFactory.CreateClient(IptvManager.HttpClientName);
            using var request = resolver.PolicyFor(playlist).Get(account.XmlTvUrl());
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new IptvSourceException($"The provider's guide answered HTTP {(int)response.StatusCode}.");
            }

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            stream = await DecompressIfNeededAsync(stream, IsGzip(null, response), cancellationToken);

            var parsed = new Dictionary<string, List<IptvProgramDto>>(StringComparer.OrdinalIgnoreCase);
            var stats = await XmlTvParser.ParseAsync(stream, allChannels, parsed, cutoffTime, maxFutureTime, cancellationToken, icons: icons);

            _syncStats[playlist.Id] = new IptvSourceSyncStats
            {
                TotalProgrammes = stats.ProgrammesSeen,
                MatchedProgrammes = stats.ProgrammesMatched,
                MatchedChannels = parsed.Count,
                UnmatchedSamples = stats.UnmatchedIdSamples.ToList(),
                SyncedAt = DateTime.UtcNow
            };

            _logger.LogInformation(
                "Provider guide of {Name}: parsed {Seen} programmes, matched {Matched}.",
                playlist.Name,
                stats.ProgrammesSeen,
                stats.ProgrammesMatched);

            ClaimChannelsForSource(playlist.Id, parsed, mergedCache, claimedBy);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var error = IptvUrlRedactor.Redact(ex.Message, password);
            _syncStats[playlist.Id] = new IptvSourceSyncStats { SyncedAt = DateTime.UtcNow, Error = error };
            _logger.LogWarning("Failed to load the provider guide of {Name} ({ErrorType}): {Error}", playlist.Name, ex.GetType().Name, error);
        }
    }

    private async Task SyncDeviceGuideAsync(
        IptvPlaylist playlist,
        List<IptvChannel> allChannels,
        Dictionary<string, List<IptvProgramDto>> mergedCache,
        Dictionary<string, Guid> claimedBy,
        Dictionary<string, string> icons,
        DateTime cutoffTime,
        DateTime maxFutureTime,
        CancellationToken cancellationToken)
    {
        var channels = allChannels.Where(c => c.PlaylistId == playlist.Id).ToList();
        var result = await _deviceGuide.ReadAsync(playlist, channels, cutoffTime, maxFutureTime, cancellationToken);
        if (result is null) return;

        _syncStats[playlist.Id] = result.Stats;
        if (result.Stats.Error is { } error)
        {
            _logger.LogWarning("Failed to load the HDHomeRun guide of {Name}: {Error}", playlist.Name, error);
        }
        else
        {
            _logger.LogInformation(
                "HDHomeRun guide of {Name}: parsed {Seen} programmes, matched {Matched}. Sample unmatched IDs: [{Unmatched}]",
                playlist.Name,
                result.Stats.TotalProgrammes,
                result.Stats.MatchedProgrammes,
                string.Join(", ", result.Stats.UnmatchedSamples));
        }

        ClaimChannelsForSource(playlist.Id, result.Programs, mergedCache, claimedBy);
        foreach (var (channelId, icon) in result.Icons) icons.TryAdd(channelId, icon);
    }

    private static bool IsGzip(string? url, HttpResponseMessage response) =>
        (url is not null && url.EndsWith(GzipExtension, StringComparison.OrdinalIgnoreCase))
        || response.Content.Headers.ContentEncoding.Contains("gzip", StringComparer.OrdinalIgnoreCase)
        || response.Content.Headers.ContentType?.MediaType is "application/gzip" or "application/x-gzip";

    internal static void ClaimChannelsForSource(
        Guid sourceId,
        Dictionary<string, List<IptvProgramDto>> parsed,
        Dictionary<string, List<IptvProgramDto>> mergedCache,
        Dictionary<string, Guid> claimedBy)
    {
        foreach (var (channelId, programs) in parsed)
        {
            if (programs.Count == 0) continue;

            if (claimedBy.TryGetValue(channelId, out var owner) && owner != sourceId)
            {
                continue;
            }

            claimedBy[channelId] = sourceId;

            if (!mergedCache.TryGetValue(channelId, out var existing))
            {
                existing = new List<IptvProgramDto>();
                mergedCache[channelId] = existing;
            }

            var seen = new HashSet<DateTime>(existing.Select(p => p.StartTime));
            foreach (var program in programs)
            {
                if (seen.Add(program.StartTime))
                {
                    existing.Add(program);
                }
            }
        }
    }

    private static async Task<Stream> DecompressIfNeededAsync(Stream stream, bool gzip, CancellationToken cancellationToken)
    {
        if (!gzip)
        {
            return stream;
        }

        var memoryStream = new MemoryStream();
        await using (var gzipStream = new GZipStream(stream, CompressionMode.Decompress))
        {
            await gzipStream.CopyToAsync(memoryStream, cancellationToken);
        }
        memoryStream.Position = 0;
        return memoryStream;
    }

    private async Task PersistCacheAsync(Dictionary<string, List<IptvProgramDto>> cache, CancellationToken cancellationToken)
    {
        await using var fileStream = File.Create(_cacheFilePath);
        await JsonSerializer.SerializeAsync(fileStream, cache, cancellationToken: cancellationToken);
    }

    private async Task PersistIconsAsync(Dictionary<string, string> icons, CancellationToken cancellationToken)
    {
        await using var fileStream = File.Create(_iconsFilePath);
        await JsonSerializer.SerializeAsync(fileStream, icons, cancellationToken: cancellationToken);
    }

    private async Task LoadIconsAsync()
    {
        if (!File.Exists(_iconsFilePath)) return;

        try
        {
            await using var stream = File.OpenRead(_iconsFilePath);
            if (await JsonSerializer.DeserializeAsync<Dictionary<string, string>>(stream) is { } saved)
            {
                _channelIcons = new ConcurrentDictionary<string, string>(saved, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load the guide's channel logos from disk; they come back with the next guide sync.");
        }
    }

    internal static Dictionary<string, List<IptvProgramDto>> ApplyParentalControls(Dictionary<string, List<IptvProgramDto>> guide, List<string> allowedRatings, bool blockUnratedContent)
    {
        var result = new Dictionary<string, List<IptvProgramDto>>(guide.Count);
        foreach (var channel in guide)
        {
            var programs = new List<IptvProgramDto>(channel.Value.Count);
            foreach (var program in channel.Value)
            {
                if (IsProgramAllowed(program, allowedRatings, blockUnratedContent))
                {
                    programs.Add(program);
                }
                else
                {
                    programs.Add(Restricted(program));
                }
            }
            result[channel.Key] = programs;
        }
        return result;
    }

    internal static IptvProgramDto Restricted(IptvProgramDto program) => new()
    {
        Id = program.Id,
        ChannelId = program.ChannelId,
        Title = RestrictedTitle,
        Description = RestrictedDescription,
        StartTime = program.StartTime,
        EndTime = program.EndTime,
        ContentRating = program.ContentRating,
        SeasonNumber = program.SeasonNumber,
        EpisodeNumber = program.EpisodeNumber
    };

    internal static bool IsProgramAllowed(IptvProgramDto program, List<string> allowedRatings, bool blockUnratedContent)
    {
        var isUnrated = string.IsNullOrWhiteSpace(program.ContentRating) || program.ContentRating == UnratedRating;
        if (isUnrated) return !blockUnratedContent;
        return allowedRatings.Count == 0 || allowedRatings.Contains(program.ContentRating);
    }
}
