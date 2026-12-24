using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Search.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;

namespace Vora.Application.Search;

public sealed record LiveTvSearchViewer(Guid? AccountId, Guid? ProfileId, string? DeviceId, bool IsAdmin);

public interface ILiveTvSearch
{
    Task<List<LiveTvSearchResultVM>> SearchAsync(string query, LiveTvSearchViewer viewer, int limit = LiveTvSearch.ResultLimit, CancellationToken cancellationToken = default);
}

public class LiveTvSearch(
    IIptvRepository iptvRepository,
    IIptvEpgService epgService,
    IProgramReminderRepository reminderRepository,
    IUserManager userManager,
    ISystemSettingsRepository settingsRepository,
    TimeProvider timeProvider) : ILiveTvSearch
{
    public const int ResultLimit = 20;
    public const int GuideResultLimit = 50;
    private static readonly TimeSpan GuideHorizon = TimeSpan.FromDays(30);

    private static readonly HashSet<IptvRecordingSessionStatus> UpcomingOrRecording =
        [IptvRecordingSessionStatus.Pending, IptvRecordingSessionStatus.Recording];

    public async Task<List<LiveTvSearchResultVM>> SearchAsync(string query, LiveTvSearchViewer viewer, int limit = ResultLimit, CancellationToken cancellationToken = default)
    {
        if (viewer.AccountId is not { } accountId || string.IsNullOrWhiteSpace(query)) return [];

        if (!viewer.IsAdmin && !(await settingsRepository.GetSettingsAsync()).EnableLiveTv) return [];

        var user = await userManager.GetUserAccountAsync(accountId);
        if (user is null) return [];

        var profile = viewer.ProfileId is { } profileId ? user.Profiles.FirstOrDefault(p => p.Id == profileId) : null;
        var prefs = profile is not null && !string.IsNullOrWhiteSpace(viewer.DeviceId)
            ? GuideDevicePrefs.Parse(await userManager.GetProfileDeviceIptvPrefsAsync(profile.Id, viewer.DeviceId))
            : GuideDevicePrefs.None;
        cancellationToken.ThrowIfCancellationRequested();

        var playlists = (await iptvRepository.GetAllPlaylistsAsync())
            .Where(p => p.IsActive && IptvPlaylistAccess.Allows(user, profile, p.Id))
            .ToList();
        var shown = prefs.ShownPlaylists(playlists.Select(p => p.Id));

        var playlistOf = new Dictionary<Guid, IptvPlaylist>();
        var channels = new List<IptvChannel>();
        foreach (var playlist in playlists.Where(p => shown.Contains(p.Id)))
        {
            playlistOf[playlist.Id] = playlist;
            channels.AddRange((playlist.Channels ?? []).Where(c => IsWatchable(c, playlist) && !prefs.HiddenChannels.Contains(c.ExternalChannelId)));
        }

        var inGuideOrder = channels
            .InGuideOrder()
            .DistinctBy(c => c.ExternalChannelId, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (inGuideOrder.Count == 0) return [];

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var programs = epgService.GetProgramsForChannels(inGuideOrder.Select(c => c.ExternalChannelId).ToList(), now, now + GuideHorizon);
        var isAllowed = ProgramRule(profile);

        var hits = LiveTvSearchMatcher.Find(query, inGuideOrder, programs, isAllowed, now, limit);
        if (hits.Count == 0) return [];

        var scheduled = profile is null ? new HashSet<string>() : await ScheduledProgramIdsAsync(profile.Id);
        var reminders = profile is null ? new Dictionary<(string, DateTime), Guid>() : await RemindersAsync(profile.Id, now);

        return hits.Select(hit =>
        {
            var program = hit.Program is { } p && !isAllowed(p) ? IptvEpgService.Restricted(p) : hit.Program;
            return new LiveTvSearchResultVM
            {
                Channel = IptvPlaylistView.ClientChannel(hit.Channel, playlistOf.GetValueOrDefault(hit.Channel.PlaylistId), epgService.GuideLogoFor),
                Program = program,
                IsLive = hit.IsLive,
                Match = hit.Match,
                RecordingScheduled = program is not null && scheduled.Contains(program.Id),
                ReminderId = program is not null && !hit.IsLive && reminders.TryGetValue((hit.Channel.ExternalChannelId.ToLowerInvariant(), program.StartTime), out var reminderId) ? reminderId : null
            };
        }).ToList();
    }

    private static bool IsWatchable(IptvChannel channel, IptvPlaylist playlist) =>
        channel.Kind == IptvChannelKind.Tv
        && !channel.IsHiddenByAdmin
        && channel.IsHealthy != false
        && (string.IsNullOrWhiteSpace(playlist.CountryFilter) || string.Equals(channel.CountryCode, playlist.CountryFilter, StringComparison.OrdinalIgnoreCase));

    private static Func<IptvProgramDto, bool> ProgramRule(UserProfileVM? profile)
    {
        if (profile is null) return _ => true;

        var ratings = profile.AllowedTvRatings ?? [];
        return program => IptvEpgService.IsProgramAllowed(program, ratings, profile.BlockUnratedContent);
    }

    private async Task<Dictionary<(string, DateTime), Guid>> RemindersAsync(Guid profileId, DateTime now)
    {
        var reminders = await reminderRepository.ListEndingAfterAsync(profileId, now);
        return reminders
            .Where(r => r.Channel is not null)
            .GroupBy(r => (r.Channel?.ExternalChannelId.ToLowerInvariant() ?? string.Empty, r.StartTime))
            .ToDictionary(g => g.Key, g => g.First().Id);
    }

    private async Task<HashSet<string>> ScheduledProgramIdsAsync(Guid profileId)
    {
        var sessions = await iptvRepository.GetSessionsForProfileAsync(profileId);
        return sessions
            .Where(s => UpcomingOrRecording.Contains(s.Status) && !string.IsNullOrWhiteSpace(s.ExternalProgramId))
            .Select(s => s.ExternalProgramId ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
    }
}
