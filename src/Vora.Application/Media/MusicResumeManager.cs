using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Media.ViewModels;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Application.Media;

public enum MusicResumeSaveOutcome
{
    Saved,
    Cleared,
    Invalid,
    NotFound
}

public interface IMusicResumeManager
{
    Task<MusicResumeSaveOutcome> SaveAsync(Guid profileId, MusicAccessFilter access, MusicPlaySource source, Guid? sourceId, string? sourceName, IReadOnlyList<Guid> trackIds, int index, double positionSeconds);
    Task<List<MusicResumeItemVM>> GetItemsAsync(Guid profileId, PlaylistAccessFilter access, int limit);
    Task<MusicResumeQueueVM?> GetQueueAsync(Guid profileId, MusicAccessFilter access, MusicPlaySource source, Guid? sourceId, string? sourceName);
}

public class MusicResumeManager(
    IMusicResumeRepository points,
    IMusicRepository music,
    IRecentlyPlayedManager tiles,
    IClientNotifier notifier,
    ILogger<MusicResumeManager> logger) : IMusicResumeManager
{
    public const int DefaultLimit = 10;
    public const int MaxLimit = 20;

    public async Task<MusicResumeSaveOutcome> SaveAsync(Guid profileId, MusicAccessFilter access, MusicPlaySource source, Guid? sourceId, string? sourceName, IReadOnlyList<Guid> trackIds, int index, double positionSeconds)
    {
        if (!Enum.IsDefined(source)) return MusicResumeSaveOutcome.Invalid;

        var name = source == MusicPlaySource.Mood ? NameOf(sourceName) : null;
        if (name?.Length > MusicResumeLimits.MaxSourceName) return MusicResumeSaveOutcome.Invalid;
        if (source == MusicPlaySource.Mood && trackIds.Count > 0 && name == null) return MusicResumeSaveOutcome.Invalid;

        var key = name == null ? KeyOf(source, sourceId) : MoodKey(name);
        if (source != MusicPlaySource.None && key == Guid.Empty) return MusicResumeSaveOutcome.Invalid;
        if (trackIds.Count > MusicResumeLimits.MaxAccepted) return MusicResumeSaveOutcome.Invalid;

        if (trackIds.Count == 0)
        {
            await points.RemoveAsync(profileId, source, key);
            await NotifyAsync(profileId);
            return MusicResumeSaveOutcome.Cleared;
        }

        if (index < 0 || index >= trackIds.Count) return MusicResumeSaveOutcome.Invalid;

        if (access.IsRestricted)
        {
            var openable = (await music.GetTracksByIdsAsync(trackIds.Distinct().ToList(), access)).Select(t => t.Id).ToHashSet();
            if (!openable.Contains(trackIds[index])) return MusicResumeSaveOutcome.NotFound;
            index = trackIds.Take(index).Count(openable.Contains);
            trackIds = trackIds.Where(openable.Contains).ToList();
        }

        var (window, windowIndex) = Window(trackIds, index);
        await points.SaveAsync(profileId, source, key, name, window, windowIndex, Position(positionSeconds));
        await NotifyAsync(profileId);
        return MusicResumeSaveOutcome.Saved;
    }

    public async Task<List<MusicResumeItemVM>> GetItemsAsync(Guid profileId, PlaylistAccessFilter access, int limit)
    {
        var take = Math.Clamp(limit, 1, MaxLimit);
        var stored = (await points.GetAsync(profileId, MusicResumeLimits.MaxPoints))
            .Where(p => p.TrackIndex >= 0 && p.TrackIndex < p.TrackIds.Count)
            .ToList();
        if (stored.Count == 0) return new List<MusicResumeItemVM>();

        var built = await tiles.TilesAsync(profileId, access, stored.Select(EntryOf).ToList());
        var currentTracks = (await music.GetTracksByIdsAsync(stored.Select(CurrentTrackId).Distinct().ToList(), access.Music))
            .ToDictionary(t => t.Id);

        var items = new List<MusicResumeItemVM>();
        for (var i = 0; i < stored.Count; i++)
        {
            var tile = built[i];
            var point = stored[i];
            if (tile == null || !currentTracks.TryGetValue(CurrentTrackId(point), out var current)) continue;

            var item = From(tile);
            if (item.Kind != RecentlyPlayedKind.Track) item.Subtitle = current.Title;
            if (point.Source == MusicPlaySource.Artist)
            {
                var artist = await music.GetArtistByIdAsync(point.SourceId, access.Music);
                if (artist == null) continue;
                item.Title = artist.Name;
                item.Subtitle = current.Title;
                item.ArtworkUrl = artist.ArtworkUrl ?? item.ArtworkUrl;
            }
            else if (point.Source == MusicPlaySource.Mood)
            {
                if (point.SourceName == null) continue;
                item.Title = point.SourceName;
                item.Subtitle = current.Title;
                item.SourceName = point.SourceName;
            }
            item.PlayedAt = point.UpdatedAt;
            item.Source = point.Source;
            item.SourceId = point.Source == MusicPlaySource.None ? null : point.SourceId;
            item.TrackIndex = point.TrackIndex;
            items.Add(item);
            if (items.Count == take) break;
        }
        return items;
    }

    public async Task<MusicResumeQueueVM?> GetQueueAsync(Guid profileId, MusicAccessFilter access, MusicPlaySource source, Guid? sourceId, string? sourceName)
    {
        var name = source == MusicPlaySource.Mood ? NameOf(sourceName) : null;
        var key = name == null ? KeyOf(source, sourceId) : MoodKey(name);
        if (!Enum.IsDefined(source) || (source != MusicPlaySource.None && key == Guid.Empty)) return null;

        var point = await points.GetAsync(profileId, source, key);
        if (point == null) return null;

        var found = (await music.GetTracksByIdsAsync(point.TrackIds.Distinct().ToList(), access)).ToDictionary(t => t.Id);
        if (found.Count == 0) return null;

        var liked = await music.GetLikedTrackIdsAsync(profileId, found.Keys);
        var tracks = new List<ArtistTrackVM>();
        int? startAt = null;
        var startsOnSavedSong = false;
        for (var i = 0; i < point.TrackIds.Count; i++)
        {
            if (!found.TryGetValue(point.TrackIds[i], out var track)) continue;
            if (startAt == null && i >= point.TrackIndex)
            {
                startAt = tracks.Count;
                startsOnSavedSong = i == point.TrackIndex;
            }
            tracks.Add(MusicManager.ToArtistTrack(track, liked.Contains(track.Id)));
        }

        var (index, place) = ResumePlace(tracks, startAt ?? 0, startsOnSavedSong ? point.PositionSeconds : 0);
        return new MusicResumeQueueVM
        {
            Source = source,
            SourceId = source == MusicPlaySource.None ? null : key,
            Index = index,
            PositionSeconds = place,
            Tracks = tracks
        };
    }

    internal static (int Index, double PositionSeconds) ResumePlace(IReadOnlyList<ArtistTrackVM> tracks, int index, double positionSeconds)
    {
        if (index >= tracks.Count || positionSeconds < MusicResumeLimits.MinimumPlaceSeconds) return (index, 0);
        if (tracks[index].DurationSeconds is not { } duration || positionSeconds <= duration - MusicResumeLimits.EndAllowanceSeconds) return (index, positionSeconds);
        return index + 1 < tracks.Count ? (index + 1, 0) : (index, 0);
    }

    internal static (List<Guid> Ids, int Index) Window(IReadOnlyList<Guid> ids, int index)
    {
        if (ids.Count <= MusicResumeLimits.MaxQueue) return (ids.ToList(), index);

        var start = Math.Min(Math.Max(0, index - MusicResumeLimits.LookBehind), ids.Count - MusicResumeLimits.MaxQueue);
        return (ids.Skip(start).Take(MusicResumeLimits.MaxQueue).ToList(), index - start);
    }

    internal static double Position(double seconds) =>
        double.IsFinite(seconds) && seconds > 0 ? Math.Round(Math.Min(seconds, MusicResumeLimits.MaxPositionSeconds), 1) : 0;

    internal static Guid MoodKey(string mood) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes("mood:" + mood.ToLowerInvariant())).AsSpan(0, 16));

    private static string? NameOf(string? sourceName) =>
        string.IsNullOrWhiteSpace(sourceName) ? null : sourceName.Trim();

    private static Guid KeyOf(MusicPlaySource source, Guid? sourceId) =>
        source == MusicPlaySource.None ? Guid.Empty : sourceId.GetValueOrDefault();

    private static Guid CurrentTrackId(MusicResumePoint point) => point.TrackIds[point.TrackIndex];

    private static (RecentlyPlayedKind Kind, Guid Id) EntryOf(MusicResumePoint point) => point.Source switch
    {
        MusicPlaySource.Playlist => (RecentlyPlayedKind.Playlist, point.SourceId),
        MusicPlaySource.SmartPlaylist => (RecentlyPlayedKind.SmartPlaylist, point.SourceId),
        MusicPlaySource.Mix => (RecentlyPlayedKind.Mix, point.SourceId),
        _ => (RecentlyPlayedKind.Track, CurrentTrackId(point))
    };

    private static MusicResumeItemVM From(RecentlyPlayedItemVM tile) => new()
    {
        Kind = tile.Kind,
        Id = tile.Id,
        Title = tile.Title,
        Subtitle = tile.Subtitle,
        ArtworkUrl = tile.ArtworkUrl,
        ArtworkUrls = tile.ArtworkUrls,
        MixKind = tile.MixKind,
        TrackCount = tile.TrackCount,
        PlayedAt = tile.PlayedAt,
        Track = tile.Track
    };

    private async Task NotifyAsync(Guid profileId)
    {
        try
        {
            await notifier.NotifyMusicResumeUpdatedAsync(profileId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not tell profile {Profile}'s devices about a new resume point", profileId);
        }
    }
}
