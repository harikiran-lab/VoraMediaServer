using Microsoft.Extensions.Logging;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Media;

public interface ILyricsManager
{
    Task<LyricsResult?> GetTrackLyricsAsync(Guid trackId, MusicAccessFilter access, CancellationToken cancellationToken);
}

public sealed class LyricsManager : ILyricsManager
{
    private readonly IMusicRepository _repository;
    private readonly ILocalLyricsReader _localLyrics;
    private readonly IEnumerable<ILyricsProvider> _providers;
    private readonly ILogger<LyricsManager> _logger;

    public LyricsManager(IMusicRepository repository, ILocalLyricsReader localLyrics, IEnumerable<ILyricsProvider> providers, ILogger<LyricsManager> logger)
    {
        _repository = repository;
        _localLyrics = localLyrics;
        _providers = providers;
        _logger = logger;
    }

    public async Task<LyricsResult?> GetTrackLyricsAsync(Guid trackId, MusicAccessFilter access, CancellationToken cancellationToken)
    {
        var track = await _repository.GetTrackByIdAsync(trackId, access);
        if (track == null) return null;

        var filePath = await _repository.GetTrackFilePathAsync(trackId, access);
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            var local = await _localLyrics.ReadAsync(filePath, cancellationToken);
            if (local != null && local.HasAnyLyrics) return local;
        }

        var album = track.AlbumId.HasValue
            ? await _repository.GetAlbumByIdAsync(track.AlbumId.Value, MusicAccessFilter.Unrestricted)
            : null;

        var trackTitle = track.Title;
        if (string.IsNullOrWhiteSpace(trackTitle)) return null;

        var artists = LyricsArtists.For(track.Artist, album?.Artist?.Name, album?.IsCompilation == true);
        var providers = _providers
            .OrderBy(p => string.Equals(p.ProviderName, "LRClib", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p.ProviderName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var artistName in artists)
        {
            foreach (var provider in providers)
            {
                try
                {
                    var result = await provider.GetLyricsAsync(artistName, trackTitle, album?.Title, track.DurationSeconds, cancellationToken);
                    if (result != null && result.HasAnyLyrics) return result;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Lyrics provider {Provider} failed for {Artist} / {Track}", provider.ProviderName, artistName, trackTitle);
                }
            }
        }

        return null;
    }
}

public static class LyricsArtists
{
    public static IReadOnlyList<string> For(string? trackArtist, string? albumArtist, bool isCompilation)
    {
        var ordered = isCompilation ? new[] { trackArtist, albumArtist } : new[] { albumArtist, trackArtist };
        return ordered
            .OfType<string>()
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
