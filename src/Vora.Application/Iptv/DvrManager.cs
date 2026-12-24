using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Iptv;

public sealed class NothingToRecordException(string message) : Exception(message);

public interface IDvrManager
{
    Task<IptvRecordingSchedule> ScheduleRecordingAsync(Guid profileId, Guid channelId, string title, string? programId, bool isSeries, int keepMaxEpisodes = 0);
    Task MarkSessionFailedAsync(Guid sessionId, string reason);
    Task ProcessSchedulesIntoSessionsAsync(CancellationToken cancellationToken = default);
    Task EnforceRetentionPolicyAsync(Guid scheduleId);
    Task DeleteRecordingAsync(Guid sessionId);
    Task StopRecordingAsync(Guid sessionId);
    Task CancelSeriesAsync(Guid sessionId);
    Task<LiveTvPermissionsVM> GetPermissionsAsync(Guid profileId);
}

public class DvrManager : IDvrManager
{
    private const int SessionLookaheadDays = 14;

    private readonly IIptvRepository _repository;
    private readonly IIptvEpgService _epgService;
    private readonly IUserManager _userManager;
    private readonly ILogger<DvrManager> _logger;
    private readonly IClientNotifier _notifier;
    private readonly ISystemSettingsRepository _settingsRepo;
    private readonly IDvrRecordingService _recordings;
    private readonly IDvrConversions _conversions;

    public DvrManager(IIptvRepository repository, IIptvEpgService epgService, IUserManager userManager, ILogger<DvrManager> logger, IClientNotifier notifier, ISystemSettingsRepository settingsRepo, IDvrRecordingService recordings, IDvrConversions conversions)
    {
        _recordings = recordings;
        _conversions = conversions;
        _repository = repository;
        _epgService = epgService;
        _userManager = userManager;
        _logger = logger;
        _notifier = notifier;
        _settingsRepo = settingsRepo;
    }

    public async Task<IptvRecordingSchedule> ScheduleRecordingAsync(Guid profileId, Guid channelId, string title, string? programId, bool isSeries, int keepMaxEpisodes = 0)
    {
        var profile = await _repository.GetUserProfileAsync(profileId);
        if (profile == null)
        {
            throw new UnauthorizedAccessException("Profile not found.");
        }

        if (!LiveTvPermissions.CanRecord(await _repository.GetUserWithQuotaAsync(profile.UserId), profile))
        {
            throw new UnauthorizedAccessException("This profile does not have DVR permissions.");
        }

        var channel = await _repository.GetChannelByIdAsync(channelId)
            ?? throw new UnauthorizedAccessException("Channel not found.");

        if (!await IptvPlaylistAccess.AllowsAsync(_userManager, profile.UserId, profileId, channel.PlaylistId))
        {
            throw new UnauthorizedAccessException("This profile does not have access to the channel's playlist.");
        }

        if (!isSeries && string.IsNullOrEmpty(programId))
        {
            var program = ProgramToRecord(channel.ExternalChannelId, title)
                ?? throw new NothingToRecordException($"The guide lists nothing on {channel.Name} to record now or later.");
            programId = program.Id;
            title = program.Title;
        }

        if (!isSeries && GuideProgram(channel.ExternalChannelId, programId) is { } chosen && !LiveTvPermissions.AllowsProgram(profile, chosen))
        {
            throw new UnauthorizedAccessException("This programme is rated beyond what the profile may watch.");
        }

        var existing = await _repository.FindActiveScheduleAsync(profileId, channelId, title, programId, isSeries);
        if (existing != null)
        {
            _logger.LogInformation("[DVR] '{Title}' is already scheduled for Profile {ProfileId}; keeping that schedule.", existing.Title, profileId);
            return existing;
        }

        var schedule = new IptvRecordingSchedule
        {
            UserId = profile.UserId,
            ProfileId = profileId,
            ChannelId = channelId,
            Title = title,
            ProgramId = programId,
            IsSeriesRecording = isSeries,
            KeepMaxEpisodes = keepMaxEpisodes
        };

        await _repository.CreateRecordingScheduleAsync(schedule);
        await ProcessSchedulesIntoSessionsAsync();

        _logger.LogInformation("DVR Schedule created: '{Title}' for Profile {ProfileId} (Parent User: {UserId}).", title, profileId, profile.UserId);
        return schedule;
    }

    public Task MarkSessionFailedAsync(Guid sessionId, string reason) =>
        _repository.MarkSessionFailedAsync(sessionId, reason);

    public async Task ProcessSchedulesIntoSessionsAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("[DVR] Starting EPG-to-Session translation.");

        var schedules = await _repository.GetAllActiveSchedulesAsync();
        if (!schedules.Any()) return;

        var settings = await _settingsRepo.GetSettingsAsync();

        var schedulesByChannel = schedules.GroupBy(s => s.Channel.ExternalChannelId).ToList();

        var startTime = DateTime.UtcNow;
        var endTime = startTime.AddDays(SessionLookaheadDays);
        var requestedChannelIds = schedulesByChannel.Select(g => g.Key).ToList();

        var epgData = _epgService.GetProgramsForChannels(requestedChannelIds, startTime, endTime);

        var newSessionsCreated = 0;
        var recorders = new Dictionary<Guid, UserProfile?>();

        foreach (var channelGroup in schedulesByChannel)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!epgData.TryGetValue(channelGroup.Key, out var programs)) continue;

            foreach (var schedule in channelGroup)
            {
                if (await RecorderAsync(schedule, recorders) is not { } recorder) continue;

                foreach (var program in programs)
                {
                    if (!IsScheduleMatch(schedule, program) || !LiveTvPermissions.AllowsProgram(recorder, program)) continue;

                    var exists = await _repository.SessionExistsForProgramAsync(schedule.Id, program.Id);
                    if (exists) continue;

                    var created = await CreateSessionForProgramAsync(schedule, program, settings);
                    if (created) newSessionsCreated++;
                }
            }
        }

        _logger.LogInformation("[DVR] Translation complete. Created {NewSessionCount} new recording sessions.", newSessionsCreated);
    }

    public async Task EnforceRetentionPolicyAsync(Guid scheduleId)
    {
        var schedule = await _repository.GetScheduleWithSessionsAsync(scheduleId);
        if (schedule == null || schedule.KeepMaxEpisodes <= 0) return;

        var completedSessions = schedule.Sessions
            .Where(s => s.Status == IptvRecordingSessionStatus.Completed && !string.IsNullOrEmpty(s.OutputFilePath))
            .OrderByDescending(s => s.StartTime)
            .ToList();

        if (completedSessions.Count <= schedule.KeepMaxEpisodes) return;

        var toDelete = completedSessions.Skip(schedule.KeepMaxEpisodes);
        foreach (var session in toDelete)
        {
            DeleteFileIfExists(session.OutputFilePath);
            await _repository.DeleteSessionAsync(session.Id);
            _logger.LogInformation("[DVR] Retention Policy: Deleted old episode '{Title}'.", session.Title);
        }
    }

    public async Task StopRecordingAsync(Guid sessionId)
    {
        var session = await _repository.GetSessionByIdAsync(sessionId);
        if (session?.Status != IptvRecordingSessionStatus.Recording) return;

        await _recordings.StopEarlyAsync(sessionId);
    }

    public async Task DeleteRecordingAsync(Guid sessionId)
    {
        var session = await _repository.GetSessionByIdAsync(sessionId);
        if (session == null) return;

        if (session.Status == IptvRecordingSessionStatus.Recording)
        {
            await _recordings.StopEarlyAsync(sessionId);
            session = await _repository.GetSessionByIdAsync(sessionId);
            if (session == null) return;
        }

        if (session.Status is IptvRecordingSessionStatus.PostProcessing or IptvRecordingSessionStatus.DetectingCommercials)
        {
            await _conversions.StopAsync(sessionId);
            if (!string.IsNullOrWhiteSpace(session.OutputFilePath)) DeleteFileIfExists(Path.ChangeExtension(session.OutputFilePath, ".mp4"));
        }

        DeleteFileIfExists(session.OutputFilePath);

        if (session.Status == IptvRecordingSessionStatus.Pending)
        {
            await _repository.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Cancelled, errorMessage: "Manually cancelled by user.");
        }
        else if (CouldRecordAgain(session))
        {
            await _repository.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Dismissed);
        }
        else
        {
            await _repository.DeleteSessionAsync(sessionId);
        }

        if (session.Schedule is { IsSeriesRecording: false, IsActive: true })
        {
            await _repository.DisableScheduleAsync(session.ScheduleId);
        }

        await _notifier.NotifyDvrSessionsUpdatedAsync();
    }

    public async Task CancelSeriesAsync(Guid sessionId)
    {
        var session = await _repository.GetSessionByIdAsync(sessionId);
        if (session == null) return;

        await _repository.DisableScheduleAsync(session.ScheduleId);

        var scheduleWithSessions = await _repository.GetScheduleWithSessionsAsync(session.ScheduleId);
        if (scheduleWithSessions != null)
        {
            var pendingSessions = scheduleWithSessions.Sessions.Where(s => s.Status == IptvRecordingSessionStatus.Pending).ToList();
            foreach (var pending in pendingSessions)
            {
                await _repository.DeleteSessionAsync(pending.Id);
            }
        }

        await _notifier.NotifyDvrSessionsUpdatedAsync();
    }

    private async Task<bool> CreateSessionForProgramAsync(IptvRecordingSchedule schedule, IptvProgramDto program, Vora.Domain.Entities.Settings.ServerSetting settings)
    {
        var startTime = program.StartTime.AddSeconds(-settings.DvrPreRollSeconds);
        var endTime = program.EndTime.AddSeconds(settings.DvrPostRollSeconds);

        var playlistId = schedule.Channel?.PlaylistId;
        if (playlistId.HasValue && settings.DvrConflictPolicy != DvrConflictPolicy.AlwaysRecord)
        {
            var maxStreams = await _repository.GetConnectionLimitAsync(playlistId.Value);
            if (maxStreams > 0)
            {
                var overlapping = await _repository.GetPendingSessionsOverlappingAsync(playlistId.Value, startTime, endTime);
                if (overlapping.Count >= maxStreams)
                {
                    if (settings.DvrConflictPolicy == DvrConflictPolicy.DropNewest)
                    {
                        _logger.LogWarning("[DVR] Skipped session for '{Title}' — tuner limit reached on playlist, DropNewest policy.", program.Title);
                        return false;
                    }
                    if (settings.DvrConflictPolicy == DvrConflictPolicy.DropOldest)
                    {
                        var oldest = overlapping.OrderBy(s => s.StartTime).First();
                        if (oldest.Status == IptvRecordingSessionStatus.Recording)
                        {
                            await _recordings.StopEarlyAsync(oldest.Id);
                        }
                        else
                        {
                            await _repository.UpdateSessionStatusAsync(oldest.Id, IptvRecordingSessionStatus.Cancelled, errorMessage: $"Cancelled to make room for '{program.Title}'.");
                        }
                        _logger.LogWarning("[DVR] Cancelled conflicting session '{OldTitle}' to make room for '{NewTitle}' (DropOldest policy).", oldest.Title, program.Title);
                    }
                }
            }
        }

        var session = new IptvRecordingSession
        {
            ScheduleId = schedule.Id,
            Title = program.Title,
            EpisodeTitle = program.Description,
            SeasonNumber = program.SeasonNumber,
            EpisodeNumber = program.EpisodeNumber,
            StartTime = startTime,
            EndTime = endTime,
            Status = IptvRecordingSessionStatus.Pending,
            ExternalProgramId = program.Id
        };

        await _repository.CreateRecordingSessionAsync(session);
        _logger.LogInformation("[DVR] Queued session for '{Title}' starting at {StartTime}.", session.Title, session.StartTime.ToLocalTime());
        return true;
    }

    public Task<LiveTvPermissionsVM> GetPermissionsAsync(Guid profileId) =>
        LiveTvPermissions.ForProfileAsync(_repository, profileId);

    private async Task<UserProfile?> RecorderAsync(IptvRecordingSchedule schedule, Dictionary<Guid, UserProfile?> recorders)
    {
        var key = schedule.ProfileId;
        if (recorders.TryGetValue(key, out var known)) return known;

        var profile = await _repository.GetUserProfileAsync(key);
        var allowed = profile != null
            && LiveTvPermissions.CanRecord(await _repository.GetUserWithQuotaAsync(profile.UserId), profile)
            && await IptvPlaylistAccess.AllowsAsync(_userManager, profile.UserId, profile.Id, schedule.Channel.PlaylistId);
        if (!allowed)
        {
            _logger.LogInformation("[DVR] Not recording '{Title}': profile {ProfileId} may no longer record it.", schedule.Title, key);
        }

        recorders[key] = allowed ? profile : null;
        return recorders[key];
    }

    private IptvProgramDto? GuideProgram(string externalChannelId, string? programId)
    {
        if (string.IsNullOrEmpty(programId)) return null;
        var now = DateTime.UtcNow;
        return _epgService.GetProgramsForChannels([externalChannelId], now.AddDays(-1), now.AddDays(SessionLookaheadDays))
            .GetValueOrDefault(externalChannelId)?.FirstOrDefault(p => p.Id == programId);
    }

    private IptvProgramDto? ProgramToRecord(string externalChannelId, string title)
    {
        var now = DateTime.UtcNow;
        var programs = _epgService.GetProgramsForChannels([externalChannelId], now, now.AddDays(SessionLookaheadDays))
            .GetValueOrDefault(externalChannelId)?.Where(p => p.EndTime > now).OrderBy(p => p.StartTime).ToList() ?? [];
        var named = programs.Where(p => string.Equals(p.Title.Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        return named.FirstOrDefault(p => p.StartTime <= now)
            ?? named.FirstOrDefault()
            ?? programs.FirstOrDefault(p => p.StartTime <= now);
    }

    private static bool CouldRecordAgain(IptvRecordingSession session) =>
        session.Schedule is { IsSeriesRecording: true, IsActive: true } && session.EndTime > DateTime.UtcNow;

    private static bool IsScheduleMatch(IptvRecordingSchedule schedule, IptvProgramDto program)
    {
        if (!string.IsNullOrEmpty(schedule.ProgramId) && schedule.ProgramId == program.Id)
        {
            return true;
        }

        if (schedule.IsSeriesRecording &&
            program.Title.Contains(schedule.Title, StringComparison.OrdinalIgnoreCase) &&
            program.StartTime > DateTime.UtcNow)
        {
            return true;
        }

        return false;
    }

    private void DeleteFileIfExists(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete DVR file: {FilePath}.", path);
        }
    }
}
