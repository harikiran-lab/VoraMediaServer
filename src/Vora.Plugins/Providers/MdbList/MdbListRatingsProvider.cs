using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.MdbList;

public abstract class MdbListRatingsProvider : IRatingsProvider
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly MdbListLookups _lookups;

    private protected MdbListRatingsProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, MdbListLookups lookups)
    {
        _httpClientFactory = httpClientFactory;
        _scopeFactory = scopeFactory;
        _lookups = lookups;
    }

    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }
    public abstract string RatingSourceName { get; }
    private protected abstract string MdbListSource { get; }

    public string Version => "1.0.0";
    public bool IsSystemPlugin => true;
    public string Type => "Ratings";
    public string DeveloperName => "Andy Xufuris";
    public string? ExternalConfigurationHint => "Uses the API key saved on the MDbList.com plugin.";
    public string? SettingsFromPluginId => MdbListLookups.SettingsPluginId;
    public IEnumerable<LibraryKind> SupportedLibraryKinds => new[] { LibraryKind.Movie, LibraryKind.TvShow };

    public bool IsCurrentlyAvailable => !_lookups.Pause.IsPaused;

    public void ResumeLookups() => _lookups.Pause.Resume();

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => new List<PluginSettingDefinitionDto>();

    public Task<decimal?> FetchRatingAsync(string? imdbId, string? tmdbId, string? tvdbId, string mediaType, CancellationToken cancellationToken = default) =>
        _lookups.ScoreAsync(_httpClientFactory, _scopeFactory, MdbListSource, imdbId, tmdbId, mediaType, cancellationToken);
}

public sealed class MdbListRottenTomatoesRatingsProvider : MdbListRatingsProvider
{
    public MdbListRottenTomatoesRatingsProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory)
        : base(httpClientFactory, scopeFactory, MdbListLookups.Shared)
    {
    }

    internal MdbListRottenTomatoesRatingsProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, MdbListLookups lookups)
        : base(httpClientFactory, scopeFactory, lookups)
    {
    }

    public override string Id => "mdblist_rotten_tomatoes";
    public override string Name => "MDbList - Rotten Tomatoes (Critic)";
    public override string Description => "Fetches the Rotten Tomatoes critic score (Tomatometer) for movies and TV shows from MDbList. Uses the API key saved on the MDbList.com plugin. The free key allows 1,000 lookups a day, shared with the audience score (one lookup fills both) and collection syncs.";
    public override string RatingSourceName => "Rotten Tomatoes";
    private protected override string MdbListSource => "tomatoes";
}

public sealed class MdbListRottenTomatoesAudienceRatingsProvider : MdbListRatingsProvider
{
    public MdbListRottenTomatoesAudienceRatingsProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory)
        : base(httpClientFactory, scopeFactory, MdbListLookups.Shared)
    {
    }

    internal MdbListRottenTomatoesAudienceRatingsProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, MdbListLookups lookups)
        : base(httpClientFactory, scopeFactory, lookups)
    {
    }

    public override string Id => "mdblist_rotten_tomatoes_audience";
    public override string Name => "MDbList - Rotten Tomatoes (Audience)";
    public override string Description => "Fetches the Rotten Tomatoes audience score (Popcornmeter) for movies and TV shows from MDbList. Uses the API key saved on the MDbList.com plugin. The free key allows 1,000 lookups a day, shared with the critic score (one lookup fills both) and collection syncs.";
    public override string RatingSourceName => "Rotten Tomatoes Audience";
    private protected override string MdbListSource => "popcorn";
}

internal sealed class MdbListLookups
{
    public const string SettingsPluginId = "mdblist_collection_sync";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PauseAfterOutage = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan PauseAfterRefusedKey = TimeSpan.FromHours(1);
    private const int CacheSizeBeforePruning = 2000;

    private static readonly IReadOnlyDictionary<string, decimal> NotFound = new Dictionary<string, decimal>();

    public static MdbListLookups Shared { get; } = new();

    public LookupPause Pause { get; } = new();

    private sealed record Cached(DateTime FetchedAt, Lazy<Task<IReadOnlyDictionary<string, decimal>?>> Scores);

    private readonly ConcurrentDictionary<string, Cached> _cache = new();

    public async Task<decimal?> ScoreAsync(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, string source, string? imdbId, string? tmdbId, string mediaType, CancellationToken cancellationToken)
    {
        if (Pause.IsPaused) return null;

        var path = LookupPath(imdbId, tmdbId, mediaType);
        if (path == null) return null;

        var scores = await ScoresAsync(httpClientFactory, scopeFactory, path, cancellationToken);
        return scores != null && scores.TryGetValue(source, out var score) ? score : null;
    }

    internal static string? LookupPath(string? imdbId, string? tmdbId, string mediaType)
    {
        var kind = mediaType switch
        {
            "Movie" => "movie",
            "TvShow" => "show",
            _ => null
        };
        if (kind == null) return null;

        if (!string.IsNullOrWhiteSpace(imdbId)) return $"imdb/{kind}/{Uri.EscapeDataString(imdbId.Trim())}";
        if (!string.IsNullOrWhiteSpace(tmdbId)) return $"tmdb/{kind}/{Uri.EscapeDataString(tmdbId.Trim())}";
        return null;
    }

    private Task<IReadOnlyDictionary<string, decimal>?> ScoresAsync(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, string path, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        if (_cache.Count > CacheSizeBeforePruning)
        {
            foreach (var stale in _cache.Where(entry => now - entry.Value.FetchedAt > CacheTtl).Select(entry => entry.Key).ToList())
            {
                _cache.TryRemove(stale, out _);
            }
        }

        var entry = _cache.AddOrUpdate(
            path,
            _ => Fresh(),
            (_, existing) => now - existing.FetchedAt > CacheTtl || Failed(existing) ? Fresh() : existing);
        return entry.Scores.Value;

        Cached Fresh() => new(now, new Lazy<Task<IReadOnlyDictionary<string, decimal>?>>(() => FetchAsync(httpClientFactory, scopeFactory, path, cancellationToken)));
    }

    private static bool Failed(Cached cached) =>
        cached.Scores.IsValueCreated && cached.Scores.Value.IsCompleted && !cached.Scores.Value.IsCompletedSuccessfully;

    private async Task<IReadOnlyDictionary<string, decimal>?> FetchAsync(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, string path, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var logger = scope.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger("MdbList");
        var apiKey = await scope.ServiceProvider.GetRequiredService<IPluginSettingsProvider>().GetSettingAsync(SettingsPluginId, "api_key");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            if (Pause.PauseUntil(DateTime.UtcNow + PauseAfterRefusedKey))
            {
                logger?.LogWarning("No MDbList API key is saved on the MDbList.com plugin, so Rotten Tomatoes lookups are paused until {Until:u}.", Pause.Until);
            }
            return null;
        }

        HttpResponseMessage response;
        try
        {
            response = await httpClientFactory.CreateClient().GetAsync($"https://api.mdblist.com/{path}?apikey={Uri.EscapeDataString(apiKey.Trim())}", cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            if (Pause.PauseUntil(DateTime.UtcNow + PauseAfterOutage))
            {
                logger?.LogWarning("MDbList could not be reached ({Reason}); Rotten Tomatoes lookups are paused until {Until:u}. Titles not looked up are asked again on the next ratings pass.", ex.Message, Pause.Until);
            }
            return null;
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound) return NotFound;

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                if (Pause.PauseUntil(DateTime.UtcNow + PauseAfterRefusedKey))
                {
                    logger?.LogError("MDbList rejected the API key saved on the MDbList.com plugin (HTTP {Status}). Rotten Tomatoes lookups are paused until {Until:u}.", (int)response.StatusCode, Pause.Until);
                }
                return null;
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                PauseForTheDay(response, logger);
                return null;
            }

            var scores = response.IsSuccessStatusCode ? ReadScores(await response.Content.ReadAsStringAsync(cancellationToken)) : null;
            if (scores == null)
            {
                if (Pause.PauseUntil(DateTime.UtcNow + PauseAfterOutage))
                {
                    logger?.LogWarning("MDbList answered HTTP {Status} for {Path}; Rotten Tomatoes lookups are paused until {Until:u}. Titles not looked up are asked again on the next ratings pass.", (int)response.StatusCode, path, Pause.Until);
                }
                return null;
            }

            if (LookupsLeft(response) == 0) PauseForTheDay(response, logger);
            return scores;
        }
    }

    private void PauseForTheDay(HttpResponseMessage response, ILogger? logger)
    {
        if (Pause.PauseUntil(QuotaResetsAt(response)))
        {
            logger?.LogWarning("MDbList's daily request limit is used up; Rotten Tomatoes lookups are paused until {Until:u}. Existing ratings are preserved, and the titles not looked up are asked again once the pause ends.", Pause.Until);
        }
    }

    private static int? LookupsLeft(HttpResponseMessage response) =>
        HeaderNumber(response, "x-ratelimit-remaining") is { } left ? (int)left : null;

    private static DateTime QuotaResetsAt(HttpResponseMessage response)
    {
        var reset = HeaderNumber(response, "x-ratelimit-reset");
        if (reset is { } seconds && seconds > 0)
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
            if (at > DateTime.UtcNow && at < DateTime.UtcNow.AddDays(2)) return at;
        }
        return LookupPause.NextUtcMidnight();
    }

    private static long? HeaderNumber(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values)
            && long.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    internal static IReadOnlyDictionary<string, decimal>? ReadScores(string body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            var scores = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!document.RootElement.TryGetProperty("ratings", out var ratings) || ratings.ValueKind != JsonValueKind.Array) return scores;

            foreach (var rating in ratings.EnumerateArray())
            {
                if (rating.ValueKind == JsonValueKind.Object
                    && rating.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.String
                    && rating.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Number
                    && value.TryGetDecimal(out var score)
                    && source.GetString() is { Length: > 0 } name)
                {
                    scores[name] = score;
                }
            }
            return scores;
        }
    }
}
