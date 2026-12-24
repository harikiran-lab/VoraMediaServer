using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Requests.Approval;
using Vora.Application.Requests.Dtos;
using Vora.Application.Requests.ViewModels;
using Vora.Application.Users;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Requests;

public interface IRequestManager
{
    Task<WatchlistRequestVM?> ProcessWatchlistAdditionAsync(string externalId, string providerId, string title, string type, string posterUrl, Guid profileId, DateOnly? expectedReleaseDate);

    Task<bool> ApproveRequestAsync(Guid requestId, Guid? specificServerId = null, int? overrideProfileId = null, CancellationToken cancellationToken = default);
    Task<List<RequestServerVM>> GetAllServersAsync();
    Task<RequestServer> AddServerAsync(SaveRequestServerDto dto);
    Task UpdateServerAsync(Guid id, SaveRequestServerDto dto);
    Task DeleteServerAsync(Guid id);
    Task<List<MediaRequestVM>> GetAllRequestsAsync();
    Task<int> GetPendingCountAsync();
    Task<IEnumerable<ProviderOptionDto>> GetProviderOptionsAsync(string providerId, string optionType, string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default);
    Task DeleteRequestAsync(Guid id);
    Task ResolveRequestAsync(string externalId, string type, Guid? mediaItemId = null);
    Task<int> ReconcileOpenRequestsAsync(CancellationToken cancellationToken = default);
    Task<RequestStatus?> GetRequestStatusAsync(string externalId, string type, MediaViewer? viewer = null);
    Task<bool> CanRequestAsync(Guid accountId);
}

public class RequestManager : IRequestManager
{
    private readonly IRequestRepository _requestRepo;
    private readonly IMediaRepository _mediaRepo;
    private readonly IUserRepository _userRepo;
    private readonly IRequestNotificationService _notificationService;
    private readonly IClientNotifier _clients;
    private readonly ILogger<RequestManager> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly IRequestApprovalManager _approval;

    public RequestManager(
        IRequestRepository requestRepo,
        IMediaRepository mediaRepo,
        IUserRepository userRepo,
        IRequestNotificationService notificationService,
        IClientNotifier clients,
        ILogger<RequestManager> logger,
        IServiceProvider serviceProvider,
        IRequestApprovalManager approval)
    {
        _requestRepo = requestRepo;
        _mediaRepo = mediaRepo;
        _userRepo = userRepo;
        _notificationService = notificationService;
        _clients = clients;
        _logger = logger;
        _serviceProvider = serviceProvider;
        _approval = approval;
    }

    private async Task NotifyQueueChangedAsync()
    {
        try
        {
            await _clients.NotifyRequestQueueChangedAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't tell the admins that the request queue changed.");
        }
    }

    public async Task<WatchlistRequestVM?> ProcessWatchlistAdditionAsync(string externalId, string providerId, string title, string type, string posterUrl, Guid profileId, DateOnly? expectedReleaseDate)
    {
        var alreadyInLibrary = await _mediaRepo.MediaExistsByExternalIdAsync(externalId, type);
        if (alreadyInLibrary) return null;

        var profile = await _userRepo.GetProfileByIdAsync(profileId);
        if (profile == null) return null;

        var user = await _userRepo.GetUserByIdAsync(profile.UserId);
        if (user == null || !user.CanRequestMedia) return null;

        var policy = await _approval.ForAccountAsync(user);
        if (policy.Mode == RequestApprovalMode.Disabled) return null;

        var activeServers = await _requestRepo.GetAllServersAsync();
        var hasValidServer = activeServers.Any(s =>
            s.MediaType.Equals(type, StringComparison.OrdinalIgnoreCase) &&
            s.IsEnabled);

        if (!hasValidServer)
        {
            return null;
        }

        var existingRequest = await _requestRepo.GetRequestAsync(externalId, type);

        if (existingRequest != null)
        {
            if (!existingRequest.Requesters.Any(r => r.ProfileId == profileId))
            {
                existingRequest.Requesters.Add(new MediaRequestUser { ProfileId = profileId });
                await _requestRepo.UpdateRequestAsync(existingRequest);
            }

            if (existingRequest.Status != RequestStatus.Pending) return Outcome(existingRequest.Status, existingRequest.AutoApproved);

            var decisionForExisting = await _approval.DecideAsync(policy, externalId, existingRequest.ProviderId, type);
            if (!decisionForExisting.Approve) return Outcome(existingRequest.Status, false);

            Record(existingRequest, decisionForExisting);
            await _requestRepo.UpdateRequestAsync(existingRequest);
            var sent = await ApproveRequestAsync(existingRequest.Id);
            return Outcome(sent ? RequestStatus.Processing : existingRequest.Status, true);
        }

        var decision = await _approval.DecideAsync(policy, externalId, providerId, type);

        var newRequest = new MediaRequest
        {
            ExternalId = externalId,
            ProviderId = providerId,
            Title = title,
            Type = type,
            PosterUrl = posterUrl,
            Status = RequestStatus.Pending,
            ExpectedReleaseDate = expectedReleaseDate
        };
        Record(newRequest, decision);
        newRequest.Requesters.Add(new MediaRequestUser { ProfileId = profileId });

        await _requestRepo.AddRequestAsync(newRequest);
        await NotifyQueueChangedAsync();

        if (decision.Approve)
        {
            var sent = await ApproveRequestAsync(newRequest.Id);
            return Outcome(sent ? RequestStatus.Processing : newRequest.Status, true);
        }

        await MarkSentIfAServerHasItAsync(newRequest, CancellationToken.None);
        return Outcome(newRequest.Status, false);
    }

    private static void Record(MediaRequest request, RequestApprovalDecision decision)
    {
        request.AutoApproved = decision.Approve;
        request.ApprovalReasons = decision.Reasons.ToList();
        request.ApprovalNotes = decision.Messages.ToList();
        request.MissingEpisodes = decision.MissingEpisodes;
        request.MissingSeasons = decision.MissingSeasons;
    }

    private static WatchlistRequestVM Outcome(RequestStatus status, bool autoApproved) =>
        new() { RequestStatus = status, AutoApproved = autoApproved };

    public async Task<bool> ApproveRequestAsync(Guid requestId, Guid? specificServerId = null, int? overrideProfileId = null, CancellationToken cancellationToken = default)
    {
        var request = await _requestRepo.GetRequestByIdAsync(requestId);
        if (request == null || request.Status == RequestStatus.Available) return false;

        if (await _mediaRepo.MediaExistsByExternalIdAsync(request.ExternalId, request.Type))
        {
            await MarkAvailableAsync(request, null, notifyRequesters: true);
            return true;
        }

        var serverToUse = await _requestRepo.GetServerAsync(specificServerId, request.Type);
        if (serverToUse == null || !serverToUse.IsEnabled) return false;

        var allPlugins = _serviceProvider.GetServices<IVoraPlugin>();
        var plugin = allPlugins.OfType<IRequestProvider>().FirstOrDefault(p => p.Id == serverToUse.ProviderId);

        if (plugin == null) throw new InvalidOperationException($"Request plugin '{serverToUse.ProviderId}' is not loaded in the system.");
        if (!plugin.SupportedMediaTypes.Contains(request.Type)) return false;

        var settingsJson = serverToUse.ProviderSettingsJson;
        if (overrideProfileId.HasValue && !string.IsNullOrWhiteSpace(settingsJson))
        {
            try
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(settingsJson);
                if (dict != null)
                {
                    dict["qualityProfileId"] = overrideProfileId.Value;
                    settingsJson = JsonSerializer.Serialize(dict);
                }
            }
            catch { }
        }

        var success = await plugin.SubmitRequestAsync(
            request.ExternalId,
            request.Title,
            serverToUse.Hostname,
            serverToUse.Port,
            serverToUse.UseSsl,
            serverToUse.UrlBase,
            serverToUse.ApiKey,
            settingsJson,
            cancellationToken);

        if (success)
        {
            request.Status = RequestStatus.Processing;
            request.AssignedServerId = serverToUse.Id;
            request.UpdatedAt = DateTime.UtcNow;
            await _requestRepo.UpdateRequestAsync(request);
            await NotifyQueueChangedAsync();
        }

        return success;
    }

    public async Task<List<RequestServerVM>> GetAllServersAsync() => await _requestRepo.GetAllServersAsync();

    public async Task<RequestServer> AddServerAsync(SaveRequestServerDto dto)
    {
        var server = new RequestServer
        {
            Name = dto.Name,
            ProviderId = dto.ProviderId,
            MediaType = dto.MediaType,
            Hostname = dto.Hostname,
            Port = dto.Port,
            UseSsl = dto.UseSsl,
            ApiKey = dto.ApiKey,
            UrlBase = dto.UrlBase,
            IsDefault = dto.IsDefault,
            Is4K = dto.Is4K,
            ProvidesReleaseCalendar = dto.ProvidesReleaseCalendar,
            ProviderSettingsJson = dto.ProviderSettingsJson,
            IsEnabled = dto.IsEnabled
        };

        await _requestRepo.AddServerAsync(server);
        return server;
    }

    public async Task UpdateServerAsync(Guid id, SaveRequestServerDto dto)
    {
        var server = new RequestServer
        {
            Id = id,
            Name = dto.Name,
            ProviderId = dto.ProviderId,
            MediaType = dto.MediaType,
            Hostname = dto.Hostname,
            Port = dto.Port,
            UseSsl = dto.UseSsl,
            ApiKey = dto.ApiKey,
            UrlBase = dto.UrlBase,
            IsDefault = dto.IsDefault,
            Is4K = dto.Is4K,
            ProvidesReleaseCalendar = dto.ProvidesReleaseCalendar,
            ProviderSettingsJson = dto.ProviderSettingsJson,
            IsEnabled = dto.IsEnabled
        };

        await _requestRepo.UpdateServerAsync(server);
    }

    public async Task DeleteServerAsync(Guid id) => await _requestRepo.DeleteServerAsync(id);

    public async Task<List<MediaRequestVM>> GetAllRequestsAsync() => await _requestRepo.GetAllRequestsAsync();

    public async Task<int> GetPendingCountAsync() => await _requestRepo.GetPendingCountAsync();

    public async Task<IEnumerable<ProviderOptionDto>> GetProviderOptionsAsync(string providerId, string optionType, string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default)
    {
        var allPlugins = _serviceProvider.GetServices<IVoraPlugin>();
        var plugin = allPlugins.OfType<IRequestProvider>().FirstOrDefault(p => p.Id == providerId);

        if (plugin == null)
        {
            throw new InvalidOperationException($"Request plugin '{providerId}' is not loaded in the system.");
        }

        if (optionType.Equals("qualityProfiles", StringComparison.OrdinalIgnoreCase))
        {
            return await plugin.GetQualityProfilesAsync(host, port, useSsl, urlBase, apiKey, cancellationToken);
        }
        else if (optionType.Equals("rootFolders", StringComparison.OrdinalIgnoreCase))
        {
            return await plugin.GetRootFoldersAsync(host, port, useSsl, urlBase, apiKey, cancellationToken);
        }

        return new List<ProviderOptionDto>();
    }

    public async Task DeleteRequestAsync(Guid id)
    {
        await _requestRepo.DeleteRequestAsync(id);
        await NotifyQueueChangedAsync();
    }

    public async Task ResolveRequestAsync(string externalId, string type, Guid? mediaItemId = null)
    {
        if (string.IsNullOrWhiteSpace(externalId)) return;

        var request = await _requestRepo.GetRequestAsync(externalId, type);
        if (request == null || !IsOpen(request.Status)) return;

        await MarkAvailableAsync(request, mediaItemId, notifyRequesters: true);
    }

    public async Task<int> ReconcileOpenRequestsAsync(CancellationToken cancellationToken = default)
    {
        var changed = 0;
        foreach (var request in await _requestRepo.GetOpenRequestsAsync())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await _mediaRepo.MediaExistsByExternalIdAsync(request.ExternalId, request.Type))
            {
                await MarkAvailableAsync(request, null, notifyRequesters: false);
                changed++;
            }
            else if (request.Status == RequestStatus.Pending && await MarkSentIfAServerHasItAsync(request, cancellationToken))
            {
                changed++;
            }
        }
        return changed;
    }

    private static bool IsOpen(RequestStatus status) =>
        status is RequestStatus.Pending or RequestStatus.Approved or RequestStatus.Processing;

    private async Task MarkAvailableAsync(MediaRequest request, Guid? mediaItemId, bool notifyRequesters)
    {
        request.Status = RequestStatus.Available;
        request.UpdatedAt = DateTime.UtcNow;
        await _requestRepo.UpdateRequestAsync(request);
        await NotifyQueueChangedAsync();

        if (notifyRequesters)
        {
            await _notificationService.NotifyRequestAvailableAsync(request, mediaItemId);
        }
    }

    private async Task<bool> MarkSentIfAServerHasItAsync(MediaRequest request, CancellationToken cancellationToken)
    {
        var plugins = (_serviceProvider.GetService<IEnumerable<IVoraPlugin>>() ?? []).OfType<IRequestProvider>().ToList();
        var servers = (await _requestRepo.GetAllServersAsync())
            .Where(s => s.IsEnabled && s.MediaType.Equals(request.Type, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.IsDefault);

        foreach (var server in servers)
        {
            var plugin = plugins.FirstOrDefault(p => p.Id == server.ProviderId);
            if (plugin == null || !plugin.SupportedMediaTypes.Contains(request.Type)) continue;

            bool hasTitle;
            try
            {
                hasTitle = await plugin.HasTitleAsync(request.ExternalId, server.Hostname, server.Port, server.UseSsl, server.UrlBase, server.ApiKey, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Couldn't ask {Server} whether it already has \"{Title}\".", server.Name, request.Title);
                continue;
            }

            if (!hasTitle) continue;

            request.Status = RequestStatus.Processing;
            request.AssignedServerId = server.Id;
            request.UpdatedAt = DateTime.UtcNow;
            await _requestRepo.UpdateRequestAsync(request);
            await NotifyQueueChangedAsync();
            _logger.LogInformation("{Server} already has \"{Title}\"; the request is marked as sent.", server.Name, request.Title);
            return true;
        }
        return false;
    }

    public async Task<RequestStatus?> GetRequestStatusAsync(string externalId, string type, MediaViewer? viewer = null)
    {
        viewer ??= MediaViewer.Everyone;
        if (!viewer.CanRequest) return null;

        var request = await _requestRepo.GetRequestAsync(externalId, type);
        if (request?.Status != RequestStatus.Available || !viewer.Access.IsRestricted()) return request?.Status;

        var reachable = await _mediaRepo.GetExistingExternalIdsAsync([externalId], type, viewer.Access);
        return reachable.Count > 0 ? request.Status : null;
    }

    public async Task<bool> CanRequestAsync(Guid accountId)
    {
        var user = await _userRepo.GetUserByIdAsync(accountId);
        if (user == null || !user.CanRequestMedia) return false;

        var policy = await _approval.ForAccountAsync(user);
        return policy.Mode != RequestApprovalMode.Disabled;
    }
}