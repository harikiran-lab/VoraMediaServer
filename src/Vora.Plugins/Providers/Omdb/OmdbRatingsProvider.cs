using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.Omdb;

public class OmdbImdbRatingsProvider : IRatingsProvider, IPluginConnectionTest
{
    private readonly HttpClient _httpClient;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OmdbLookups _lookups;

    public string Id => OmdbLookups.SettingsPluginId;
    public string Name => "OMDb - IMDb Ratings";
    public string Version => "1.0.0";
    public string Description => "Fetches IMDb ratings from the OMDb API.";
    public bool IsSystemPlugin => true;
    public string Type => "Ratings";
    public string DeveloperName => "Andy Xufuris";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => new[] { LibraryKind.Movie, LibraryKind.TvShow };

    public string RatingSourceName => OmdbLookups.ImdbSource;

    public bool IsCurrentlyAvailable => !_lookups.Pause.IsPaused;

    public void ResumeLookups() => _lookups.Pause.Resume();

    public OmdbImdbRatingsProvider(HttpClient httpClient, IServiceScopeFactory scopeFactory)
        : this(httpClient, scopeFactory, OmdbLookups.Shared)
    {
    }

    internal OmdbImdbRatingsProvider(HttpClient httpClient, IServiceScopeFactory scopeFactory, OmdbLookups lookups)
    {
        _httpClient = OmdbLookups.WithBaseAddress(httpClient);
        _scopeFactory = scopeFactory;
        _lookups = lookups;
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions()
    {
        return new List<PluginSettingDefinitionDto>
        {
            new PluginSettingDefinitionDto
            {
                Key = "api_key",
                Label = "OMDb API Key",
                Type = "password",
                Required = true,
                Placeholder = "Paste your OMDb API key",
                Description = "OMDb API key. Request a free key at https://www.omdbapi.com/apikey.aspx (1,000 daily requests on the free tier). Click the activation link in the confirmation email before using the key. Paid tiers are available for higher quotas. This single key is shared by the OMDb IMDb and Metacritic ratings providers. OMDb no longer has Rotten Tomatoes scores; those come from MDbList. On the free tier a large library takes a while to fill in: Vora stops for the day when the 1,000 lookups run out and picks up the rest on later library scans (the nightly scan, if it is on), so expect a few days before every title has its scores."
            }
        };
    }

    public Task<decimal?> FetchRatingAsync(string? imdbId, string? tmdbId, string? tvdbId, string mediaType, CancellationToken cancellationToken = default) =>
        _lookups.ScoreAsync(_httpClient, _scopeFactory, imdbId, RatingSourceName, cancellationToken);

    public async Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default)
    {
        if (!settings.TryGetValue("api_key", out var apiKey) || string.IsNullOrWhiteSpace(apiKey))
        {
            return PluginConnectionTestResult.Fail("Enter an API key first.");
        }

        var response = await _httpClient.GetAsync($"?apikey={Uri.EscapeDataString(apiKey.Trim())}&i=tt3896198", cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (body.Contains("\"Response\":\"True\"", StringComparison.OrdinalIgnoreCase))
        {
            return PluginConnectionTestResult.Ok("OMDb accepted the API key.");
        }
        if (body.Contains(OmdbLookups.RequestLimitReached, StringComparison.OrdinalIgnoreCase))
        {
            return PluginConnectionTestResult.Ok("OMDb accepted the API key, but today's lookups are used up. Ratings fill in again after OMDb's daily limit resets.");
        }
        if (body.Contains("Invalid API key", StringComparison.OrdinalIgnoreCase) || body.Contains("No API key", StringComparison.OrdinalIgnoreCase))
        {
            return PluginConnectionTestResult.Fail("OMDb rejected the API key. Check the key and that you clicked the activation link in the confirmation email.");
        }
        return PluginConnectionTestResult.Fail($"Unexpected response from OMDb (HTTP {(int)response.StatusCode}).");
    }
}

public class OmdbMetacriticRatingsProvider : IRatingsProvider
{
    private readonly HttpClient _httpClient;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OmdbLookups _lookups;

    public string Id => "omdb_metacritic";
    public string Name => "OMDb - Metacritic (Critic)";
    public string Version => "1.0.0";
    public string Description => "Fetches the Metacritic critic score (Metascore) for movies from the OMDb API. OMDb has no Metacritic score for TV shows. Uses the API key saved on the OMDb - IMDb Ratings plugin.";
    public bool IsSystemPlugin => true;
    public string Type => "Ratings";
    public string DeveloperName => "Andy Xufuris";
    public string? ExternalConfigurationHint => "Uses the API key saved on the OMDb - IMDb Ratings plugin.";
    public string? SettingsFromPluginId => OmdbLookups.SettingsPluginId;
    public IEnumerable<LibraryKind> SupportedLibraryKinds => new[] { LibraryKind.Movie };

    public string RatingSourceName => OmdbLookups.MetacriticSource;

    public bool IsCurrentlyAvailable => !_lookups.Pause.IsPaused;

    public void ResumeLookups() => _lookups.Pause.Resume();

    public OmdbMetacriticRatingsProvider(HttpClient httpClient, IServiceScopeFactory scopeFactory)
        : this(httpClient, scopeFactory, OmdbLookups.Shared)
    {
    }

    internal OmdbMetacriticRatingsProvider(HttpClient httpClient, IServiceScopeFactory scopeFactory, OmdbLookups lookups)
    {
        _httpClient = OmdbLookups.WithBaseAddress(httpClient);
        _scopeFactory = scopeFactory;
        _lookups = lookups;
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => new List<PluginSettingDefinitionDto>();

    public Task<decimal?> FetchRatingAsync(string? imdbId, string? tmdbId, string? tvdbId, string mediaType, CancellationToken cancellationToken = default) =>
        _lookups.ScoreAsync(_httpClient, _scopeFactory, imdbId, RatingSourceName, cancellationToken);
}

internal sealed class OmdbLookups
{
    public const string SettingsPluginId = "omdb_imdb";
    public const string ImdbSource = "Internet Movie Database";
    public const string MetacriticSource = "Metacritic";
    public const string RequestLimitReached = "Request limit reached";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PauseAfterOutage = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan PauseAfterRefusedKey = TimeSpan.FromHours(1);
    private static readonly TimeSpan PauseAfterLimit = TimeSpan.FromDays(1);
    private const int CacheSizeBeforePruning = 2000;

    public static OmdbLookups Shared { get; } = new();

    public LookupPause Pause { get; } = new();

    private sealed record Cached(DateTime FetchedAt, Lazy<Task<OmdbAnswer?>> Answer);

    private sealed class OmdbAnswer
    {
        public static readonly OmdbAnswer NotFound = new();
        public Dictionary<string, string> RatingsBySource { get; } = new(StringComparer.Ordinal);
        public string? ImdbRating { get; set; }
        public string? Metascore { get; set; }
    }

    private readonly ConcurrentDictionary<string, Cached> _cache = new();

    public static HttpClient WithBaseAddress(HttpClient httpClient)
    {
        httpClient.BaseAddress ??= new Uri("http://www.omdbapi.com/");
        return httpClient;
    }

    public async Task<decimal?> ScoreAsync(HttpClient httpClient, IServiceScopeFactory scopeFactory, string? imdbId, string sourceName, CancellationToken cancellationToken)
    {
        if (Pause.IsPaused || string.IsNullOrWhiteSpace(imdbId)) return null;

        var answer = await AnswerAsync(httpClient, scopeFactory, imdbId.Trim(), cancellationToken);
        if (answer == null) return null;

        if (answer.RatingsBySource.TryGetValue(sourceName, out var value) && !string.IsNullOrEmpty(value))
        {
            return ParseRating(value);
        }

        if (sourceName == ImdbSource && !string.IsNullOrEmpty(answer.ImdbRating) && answer.ImdbRating != "N/A")
        {
            return ParseRating(answer.ImdbRating);
        }

        if (sourceName == MetacriticSource && !string.IsNullOrEmpty(answer.Metascore) && answer.Metascore != "N/A")
        {
            return ParseRating(answer.Metascore);
        }

        return null;
    }

    private Task<OmdbAnswer?> AnswerAsync(HttpClient httpClient, IServiceScopeFactory scopeFactory, string imdbId, CancellationToken cancellationToken)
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
            imdbId,
            _ => Fresh(),
            (_, existing) => now - existing.FetchedAt > CacheTtl || Failed(existing) ? Fresh() : existing);
        return entry.Answer.Value;

        Cached Fresh() => new(now, new Lazy<Task<OmdbAnswer?>>(() => FetchAsync(httpClient, scopeFactory, imdbId, cancellationToken)));
    }

    private static bool Failed(Cached cached) =>
        cached.Answer.IsValueCreated && cached.Answer.Value.IsCompleted && !cached.Answer.Value.IsCompletedSuccessfully;

    private async Task<OmdbAnswer?> FetchAsync(HttpClient httpClient, IServiceScopeFactory scopeFactory, string imdbId, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var logger = scope.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger("Omdb");
        var apiKey = await scope.ServiceProvider.GetRequiredService<IPluginSettingsProvider>().GetSettingAsync(SettingsPluginId, "api_key");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            if (Pause.PauseUntil(DateTime.UtcNow + PauseAfterRefusedKey))
            {
                logger?.LogWarning("No OMDb API key is saved on the OMDb - IMDb Ratings plugin, so IMDb and Metacritic lookups are paused until {Until:u}.", Pause.Until);
            }
            return null;
        }

        HttpResponseMessage response;
        try
        {
            response = await httpClient.GetAsync($"?i={Uri.EscapeDataString(imdbId)}&apikey={Uri.EscapeDataString(apiKey.Trim())}", cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            if (Pause.PauseUntil(DateTime.UtcNow + PauseAfterOutage))
            {
                logger?.LogWarning("OMDb could not be reached ({Reason}); rating lookups are paused until {Until:u}. Titles not looked up are asked again on the next ratings pass.", ex.Message, Pause.Until);
            }
            return null;
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = TryParse(body);
            var root = document?.RootElement;

            if (root is { } refused && refused.TryGetProperty("Response", out var res) && res.GetString() == "False")
            {
                var error = refused.TryGetProperty("Error", out var err) ? err.GetString() ?? "" : "";
                if (error.Contains(RequestLimitReached, StringComparison.OrdinalIgnoreCase))
                {
                    if (Pause.PauseUntil(DateTime.UtcNow + PauseAfterLimit))
                    {
                        logger?.LogWarning("OMDb daily request limit reached; rating lookups are paused until {Until:u}. Existing ratings are preserved, and the titles not looked up are asked again once the pause ends. Use a higher-quota OMDb API key to fill a large library faster.", Pause.Until);
                    }
                    return null;
                }

                if (error.Contains("API key", StringComparison.OrdinalIgnoreCase))
                {
                    if (Pause.PauseUntil(DateTime.UtcNow + PauseAfterRefusedKey))
                    {
                        logger?.LogError("OMDb rejected the API key saved on the OMDb - IMDb Ratings plugin (\"{Error}\"). Check the key and that its activation link was clicked. Rating lookups are paused until {Until:u}.", error, Pause.Until);
                    }
                    return null;
                }

                if (response.IsSuccessStatusCode) return OmdbAnswer.NotFound;
            }

            if (!response.IsSuccessStatusCode || root is not { } found)
            {
                if (Pause.PauseUntil(DateTime.UtcNow + PauseAfterOutage))
                {
                    logger?.LogWarning("OMDb answered HTTP {Status} for {ImdbId}; rating lookups are paused until {Until:u}. Titles not looked up are asked again on the next ratings pass.", (int)response.StatusCode, imdbId, Pause.Until);
                }
                return null;
            }

            return Read(found);
        }
    }

    private static JsonDocument? TryParse(string body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static OmdbAnswer Read(JsonElement root)
    {
        var answer = new OmdbAnswer();

        if (root.TryGetProperty("Ratings", out var ratings) && ratings.ValueKind == JsonValueKind.Array)
        {
            foreach (var rating in ratings.EnumerateArray())
            {
                var source = rating.TryGetProperty("Source", out var s) ? s.GetString() : null;
                var value = rating.TryGetProperty("Value", out var v) ? v.GetString() : null;
                if (!string.IsNullOrEmpty(source) && !string.IsNullOrEmpty(value))
                {
                    answer.RatingsBySource[source] = value;
                }
            }
        }

        if (root.TryGetProperty("imdbRating", out var imdbRating) && imdbRating.ValueKind == JsonValueKind.String)
        {
            answer.ImdbRating = imdbRating.GetString();
        }

        if (root.TryGetProperty("Metascore", out var metascore) && metascore.ValueKind == JsonValueKind.String)
        {
            answer.Metascore = metascore.GetString();
        }

        return answer;
    }

    private static decimal? ParseRating(string value)
    {
        value = value.Replace("%", "").Split('/')[0].Trim();
        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var result) ? result : null;
    }
}
