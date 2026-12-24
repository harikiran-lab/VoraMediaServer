using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Discovery;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Application.Watchlist.ViewModels;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Enums;

namespace Vora.Application.Watchlist;

public class WatchlistRequest
{
    public Guid? MediaItemId { get; set; }
    public string? ExternalId { get; set; }
    public string? ProviderId { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? PosterUrl { get; set; }
    public DateOnly? ExpectedReleaseDate { get; set; }
    public DateOnly? ReleaseDate { get; set; }
}

public interface IWatchlistManager
{
    Task<List<WatchlistItemVM>> GetWatchlistAsync(Guid profileId, MediaViewer? viewer = null);
    Task<bool> ToggleAsync(Guid profileId, WatchlistRequest request);
    Task<bool> IsInWatchlistAsync(Guid profileId, string? externalId, string? providerId, Guid? mediaItemId);
    Task<bool> RemoveIfFinishedAsync(Guid profileId, Guid mediaItemId);
}

// The watchlist spans both library items and titles that aren't in the library,
// so it is deliberately not part of Discovery and is not gated behind the
// Discover feature.
//
// An entry is keyed by its external provider identity whenever one is known.
// That is what makes the two halves the same list: bookmark a film from
// Discovery, acquire it later, and the library item resolves to the same row
// rather than a second one. A library item with no external match is keyed by
// its own id instead.
public class WatchlistManager(
    IWatchlistRepository repository,
    IMediaRepository mediaRepository,
    IRequestRepository requestRepository,
    IDiscoveryManager discovery,
    IClientNotifier notifier,
    ILogger<WatchlistManager> logger) : IWatchlistManager
{
    private const string TmdbProviderId = "tmdb_discovery";
    private const int MaxReleaseDateLookups = 10;
    private static readonly TimeSpan ReleaseDateLookupBudget = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ReleaseDateRetryAfter = TimeSpan.FromMinutes(15);
    private static readonly ConcurrentDictionary<Guid, DateTime> ReleaseDateLookups = new();

    public async Task<List<WatchlistItemVM>> GetWatchlistAsync(Guid profileId, MediaViewer? viewer = null)
    {
        viewer ??= MediaViewer.Everyone;
        var items = await repository.GetWatchlistAsync(profileId);

        // Rows added before a title was in the library carry no MediaItemId.
        // Resolve them on read so the client can link locally without needing a
        // backfill pass.
        var unresolved = items.Where(i => i.MediaItemId == null && !string.IsNullOrWhiteSpace(i.ExternalId)).ToList();
        var resolved = new Dictionary<Guid, Guid>();

        foreach (var group in unresolved.GroupBy(i => i.Type))
        {
            var externalIds = group.Select(i => i.ExternalId).Distinct().ToList();
            var localIds = await mediaRepository.GetLocalIdsByExternalIdsAsync(externalIds, group.Key);
            foreach (var item in group)
            {
                if (localIds.TryGetValue(item.ExternalId, out var localId)) resolved[item.Id] = localId;
            }
        }

        var knownIdsByEntry = items.ToDictionary(i => i.Id, i => i.MediaItemId ?? (resolved.TryGetValue(i.Id, out var localId) ? localId : null));
        var knownIds = knownIdsByEntry.Values.OfType<Guid>().Distinct().ToList();
        var reachable = await mediaRepository.GetAccessibleIdsAsync(knownIds, viewer.Access);
        var localIdsByEntry = knownIdsByEntry.ToDictionary(e => e.Key, e => e.Value is Guid id && reachable.Contains(id) ? e.Value : null);
        var discoveryKeys = await GetDiscoveryKeysAsync(items, knownIdsByEntry, localIdsByEntry);
        var libraryPosters = await mediaRepository.GetPosterUrlsByIdsAsync(knownIds);
        var requested = viewer.CanRequest
            ? await GetRequestedEntryIdsAsync(items.Where(i => localIdsByEntry[i.Id] is null).ToList())
            : new HashSet<Guid>();
        var releaseDates = await GetReleaseDatesAsync(items, knownIdsByEntry);

        (string ExternalId, string ProviderId) DiscoveryKey(UserWatchlistItem i) =>
            discoveryKeys.TryGetValue(i.Id, out var key) ? key : (i.ExternalId, i.ProviderId);

        return items.Where(i => localIdsByEntry[i.Id] is not null || !string.IsNullOrWhiteSpace(DiscoveryKey(i).ExternalId)).Select(i =>
        {
            var mediaItemId = localIdsByEntry[i.Id];
            var discoveryKey = DiscoveryKey(i);
            return new WatchlistItemVM
            {
                Id = i.Id,
                ProfileId = i.ProfileId,
                ExternalId = discoveryKey.ExternalId,
                ProviderId = discoveryKey.ProviderId,
                Type = i.Type,
                Title = i.Title,
                PosterUrl = knownIdsByEntry[i.Id] is Guid id && libraryPosters.TryGetValue(id, out var poster) ? poster : i.PosterUrl,
                ReleaseDate = releaseDates.TryGetValue(i.Id, out var releaseDate) ? releaseDate : null,
                AddedAt = i.AddedAt,
                MediaItemId = mediaItemId,
                IsRequested = requested.Contains(i.Id),
            };
        }).ToList();
    }

    private async Task<Dictionary<Guid, (string ExternalId, string ProviderId)>> GetDiscoveryKeysAsync(
        List<UserWatchlistItem> items, Dictionary<Guid, Guid?> knownIdsByEntry, Dictionary<Guid, Guid?> localIdsByEntry)
    {
        var keys = new Dictionary<Guid, (string ExternalId, string ProviderId)>();
        foreach (var item in items)
        {
            if (localIdsByEntry[item.Id] is not null || knownIdsByEntry[item.Id] is not Guid hidden) continue;
            if (!string.IsNullOrWhiteSpace(item.ExternalId) && !string.IsNullOrWhiteSpace(item.ProviderId)) continue;

            var tmdbId = await mediaRepository.GetTmdbIdAsync(hidden);
            if (!string.IsNullOrWhiteSpace(tmdbId)) keys[item.Id] = (tmdbId, TmdbProviderId);
        }
        return keys;
    }

    private async Task<Dictionary<Guid, DateOnly>> GetReleaseDatesAsync(List<UserWatchlistItem> items, Dictionary<Guid, Guid?> localIdsByEntry)
    {
        var libraryDates = await mediaRepository.GetReleaseDatesByIdsAsync(localIdsByEntry.Values.OfType<Guid>().Distinct().ToList());
        var dates = new Dictionary<Guid, DateOnly>();
        var unknown = new List<UserWatchlistItem>();

        foreach (var item in items)
        {
            var mediaItemId = localIdsByEntry[item.Id];
            if (mediaItemId is Guid id && libraryDates.TryGetValue(id, out var libraryDate)) dates[item.Id] = libraryDate;
            else if (item.ReleaseDate is DateOnly stored) dates[item.Id] = stored;
            else if (mediaItemId is null && item.ProviderId.Length > 0 && item.ExternalId.Length > 0) unknown.Add(item);
        }

        foreach (var (entryId, date) in await LookUpReleaseDatesAsync(unknown)) dates[entryId] = date;
        return dates;
    }

    private async Task<Dictionary<Guid, DateOnly>> LookUpReleaseDatesAsync(List<UserWatchlistItem> unknown)
    {
        var found = new Dictionary<Guid, DateOnly>();
        var now = DateTime.UtcNow;
        var due = unknown
            .Where(i => !ReleaseDateLookups.TryGetValue(i.Id, out var tried) || now - tried > ReleaseDateRetryAfter)
            .Take(MaxReleaseDateLookups);

        using var budget = new CancellationTokenSource(ReleaseDateLookupBudget);
        foreach (var item in due)
        {
            if (budget.IsCancellationRequested) break;

            ReleaseDateLookups[item.Id] = now;
            try
            {
                var details = await discovery.GetItemDetailsAsync(item.ProviderId, item.ExternalId, item.Type, budget.Token);
                if (details?.ReleaseDate is not DateOnly date) continue;

                await repository.SetReleaseDateAsync(item.Id, date);
                found[item.Id] = date;
                ReleaseDateLookups.TryRemove(item.Id, out _);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Couldn't look up the release date of watchlist entry {EntryId}.", item.Id);
            }
        }
        return found;
    }

    // The entries, none of them in a library, that someone has asked for and
    // that haven't arrived: a request that is pending, approved or being worked
    // on. A denied one is no promise, and an available one is in the library.
    private async Task<HashSet<Guid>> GetRequestedEntryIdsAsync(List<UserWatchlistItem> notInLibrary)
    {
        var requested = new HashSet<Guid>();
        foreach (var group in notInLibrary.Where(i => !string.IsNullOrWhiteSpace(i.ExternalId)).GroupBy(i => i.Type))
        {
            var requests = await requestRepository.GetRequestsAsync(group.Select(i => i.ExternalId).Distinct().ToList(), group.Key);
            foreach (var item in group)
            {
                if (requests.TryGetValue(item.ExternalId, out var request)
                    && request.Status is RequestStatus.Pending or RequestStatus.Approved or RequestStatus.Processing)
                {
                    requested.Add(item.Id);
                }
            }
        }
        return requested;
    }

    public async Task<bool> ToggleAsync(Guid profileId, WatchlistRequest request)
    {
        bool added;
        try
        {
            added = await AddOrRemoveAsync(profileId, request);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to toggle watchlist entry for profile {ProfileId}.", profileId);
            throw;
        }

        await NotifyChangedAsync(profileId);
        return added;
    }

    // A title leaves the watchlist once the profile has finished it: a movie
    // that has played through, or a show with every episode in the library
    // watched, by the same rule that puts the watched check on its poster.
    // Called when an item's progress crosses the finish line and when someone
    // marks it watched, with whichever item that was: an episode or season
    // counts toward its show. Best effort, since a playback ping or a Mark as
    // watched mustn't fail over the watchlist.
    public async Task<bool> RemoveIfFinishedAsync(Guid profileId, Guid mediaItemId)
    {
        try
        {
            var title = await repository.GetTitleAsync(mediaItemId);
            if (title is null) return false;

            var key = await ResolveKeyAsync(new WatchlistRequest { MediaItemId = title.Id });
            var entry = await repository.FindAsync(profileId, key.ExternalId, key.ProviderId, key.MediaItemId);

            // A movie and a show can share a TMDB id, so the match also has to
            // be the same kind of title.
            if (entry is null || !string.Equals(entry.Type, title.Type, StringComparison.OrdinalIgnoreCase)) return false;
            if (!await repository.IsFinishedAsync(profileId, title.Id)) return false;

            await repository.RemoveAsync(entry);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't check whether profile {ProfileId} finished {MediaItemId} off its watchlist.", profileId, mediaItemId);
            return false;
        }

        await NotifyChangedAsync(profileId);
        return true;
    }

    // Every device on the profile re-reads its watchlist, so a title taken
    // off on one is gone from the others too (docs/realtime.md). The change
    // is already saved: a failed push mustn't turn it into an error.
    private async Task NotifyChangedAsync(Guid profileId)
    {
        try
        {
            await notifier.NotifyWatchlistUpdatedAsync(profileId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't tell the clients that profile {ProfileId}'s watchlist changed.", profileId);
        }
    }

    private async Task<bool> AddOrRemoveAsync(Guid profileId, WatchlistRequest submitted)
    {
        var request = await ResolveToShowOrMovieAsync(submitted);
        var key = await ResolveKeyAsync(request);

        var existing = await repository.FindAsync(profileId, key.ExternalId, key.ProviderId, key.MediaItemId);
        if (existing != null)
        {
            await repository.RemoveAsync(existing);
            return false;
        }

        await repository.AddAsync(new UserWatchlistItem
        {
            ProfileId = profileId,
            ExternalId = key.ExternalId ?? string.Empty,
            ProviderId = key.ProviderId ?? string.Empty,
            MediaItemId = key.MediaItemId,
            Type = request.Type,
            Title = request.Title,
            PosterUrl = request.PosterUrl,
            ExpectedReleaseDate = request.ExpectedReleaseDate,
            ReleaseDate = request.ReleaseDate ?? (string.Equals(request.Type, "Movie", StringComparison.OrdinalIgnoreCase) ? request.ExpectedReleaseDate : null),
        });
        return true;
    }

    public async Task<bool> IsInWatchlistAsync(Guid profileId, string? externalId, string? providerId, Guid? mediaItemId)
    {
        var title = await ResolveToShowOrMovieAsync(new WatchlistRequest
        {
            ExternalId = externalId,
            ProviderId = providerId,
            MediaItemId = mediaItemId,
        });
        var key = await ResolveKeyAsync(title);

        return await repository.FindAsync(profileId, key.ExternalId, key.ProviderId, key.MediaItemId) != null;
    }

    private async Task<WatchlistRequest> ResolveToShowOrMovieAsync(WatchlistRequest request)
    {
        if (request.MediaItemId is not Guid mediaItemId) return request;

        var title = await repository.GetTitleAsync(mediaItemId);
        if (title is null || title.Id == mediaItemId) return request;

        return new WatchlistRequest
        {
            MediaItemId = title.Id,
            Type = title.Type,
            Title = title.Title,
            PosterUrl = title.PosterUrl,
        };
    }

    // Fills in whichever half of the identity the caller didn't supply: a
    // library item contributes its TMDB id so it dedupes with a Discovery entry,
    // and a Discovery entry picks up the local id when a copy already exists.
    private async Task<(string? ExternalId, string? ProviderId, Guid? MediaItemId)> ResolveKeyAsync(WatchlistRequest request)
    {
        if (request.MediaItemId.HasValue)
        {
            var tmdbId = await mediaRepository.GetTmdbIdAsync(request.MediaItemId.Value);
            return string.IsNullOrWhiteSpace(tmdbId)
                ? (null, null, request.MediaItemId)
                : (tmdbId, TmdbProviderId, request.MediaItemId);
        }

        if (string.IsNullOrWhiteSpace(request.ExternalId)) return (null, null, null);

        var localIds = await mediaRepository.GetLocalIdsByExternalIdsAsync([request.ExternalId], request.Type);
        var localId = localIds.TryGetValue(request.ExternalId, out var found) ? found : (Guid?)null;
        return (request.ExternalId, request.ProviderId, localId);
    }
}
