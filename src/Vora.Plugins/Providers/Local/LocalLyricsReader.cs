using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.Local;

public sealed class LocalLyricsReader : ILocalLyricsReader
{
    public const string SidecarSource = "the .lrc file";
    public const string EmbeddedSource = "the song's tags";

    private readonly ILogger<LocalLyricsReader> _logger;

    public LocalLyricsReader(ILogger<LocalLyricsReader> logger)
    {
        _logger = logger;
    }

    public async Task<LyricsResult?> ReadAsync(string audioFilePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath)) return null;

        var sidecar = await ReadSidecarAsync(audioFilePath, cancellationToken);
        if (sidecar != null) return LyricsText.From(sidecar, SidecarSource);

        var embedded = ReadEmbedded(audioFilePath);
        return embedded == null ? null : LyricsText.From(embedded, EmbeddedSource);
    }

    private async Task<string?> ReadSidecarAsync(string audioFilePath, CancellationToken cancellationToken)
    {
        try
        {
            var folder = Path.GetDirectoryName(audioFilePath);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;

            var name = Path.GetFileNameWithoutExtension(audioFilePath) + ".lrc";
            var options = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, RecurseSubdirectories = false };
            var path = Directory.EnumerateFiles(folder, name, options)
                .FirstOrDefault(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase));
            if (path == null) return null;

            var text = await File.ReadAllTextAsync(path, cancellationToken);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not read the lyrics file beside {FilePath}", audioFilePath);
            return null;
        }
    }

    private string? ReadEmbedded(string audioFilePath)
    {
        try
        {
            if (!File.Exists(audioFilePath)) return null;
            using var file = TagLib.File.Create(audioFilePath);
            var lyrics = file.Tag.Lyrics;
            return string.IsNullOrWhiteSpace(lyrics) ? null : lyrics;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read embedded lyrics from {FilePath}", audioFilePath);
            return null;
        }
    }
}

public static partial class LyricsText
{
    public static LyricsResult? From(string text, string source)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var synced = lines.Any(line => TimedLine().IsMatch(line));

        var plain = string.Join("\n", lines
                .Where(line => !synced || !TagLine().IsMatch(line))
                .Select(line => synced ? Timestamps().Replace(line, string.Empty).Trim() : line.TrimEnd()))
            .Trim('\n');

        if (string.IsNullOrWhiteSpace(plain)) return null;

        return new LyricsResult
        {
            PlainLyrics = plain,
            SyncedLyrics = synced ? string.Join("\n", lines).Trim() : null,
            ProviderName = source
        };
    }

    [GeneratedRegex(@"^\s*\[\d{1,3}:\d{2}(?:[.:]\d{1,3})?\]")]
    private static partial Regex TimedLine();

    [GeneratedRegex(@"\[\d{1,3}:\d{2}(?:[.:]\d{1,3})?\]|<\d{1,3}:\d{2}(?:[.:]\d{1,3})?>")]
    private static partial Regex Timestamps();

    [GeneratedRegex(@"^\s*\[[a-zA-Z#]+:[^\]]*\]\s*$")]
    private static partial Regex TagLine();
}
