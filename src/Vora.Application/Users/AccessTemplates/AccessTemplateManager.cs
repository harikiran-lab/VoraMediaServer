using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Requests.Approval;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Users.AccessTemplates;

public enum AccessTemplateOutcome
{
    Done,
    NotFound,
    NameRequired,
    NameTooLong,
    DescriptionTooLong,
    NameInUse,
    NegativeQuota
}

public sealed record AccessTemplateResult(AccessTemplateOutcome Outcome, AccessTemplateVM? Template = null);

public sealed record AccessTemplateApplyResult(AccessTemplateOutcome Outcome, ApplyAccessTemplateResponse? Counts = null);

public interface IAccessTemplateManager
{
    Task<List<AccessTemplateVM>> GetAllAsync();
    Task<AccessTemplateResult> CreateAsync(SaveAccessTemplateRequest request);
    Task<AccessTemplateResult> UpdateAsync(Guid id, SaveAccessTemplateRequest request);
    Task<bool> DeleteAsync(Guid id);
    Task<AccessTemplateApplyResult> ApplyAsync(Guid id, IReadOnlyCollection<Guid> userIds);
    Task<AccessTemplate?> ForNewAccountAsync(Guid? chosenTemplateId);
}

public sealed class AccessTemplateManager(
    IAccessTemplateRepository repository,
    IClientNotifier notifier,
    ILogger<AccessTemplateManager> logger) : IAccessTemplateManager
{
    public Task<List<AccessTemplateVM>> GetAllAsync() => repository.GetAllAsync();

    public async Task<AccessTemplateResult> CreateAsync(SaveAccessTemplateRequest request)
    {
        var problem = await ValidateAsync(request, null);
        if (problem is not null)
        {
            return new AccessTemplateResult(problem.Value);
        }

        var template = new AccessTemplate { Name = request.Name.Trim() };
        CopyInto(template, request);
        if (template.IsDefault)
        {
            await repository.ClearDefaultExceptAsync(template.Id);
        }

        await repository.AddAsync(template);
        logger.LogInformation("Access template {TemplateId} created", template.Id);
        return new AccessTemplateResult(AccessTemplateOutcome.Done, await FindVmAsync(template.Id));
    }

    public async Task<AccessTemplateResult> UpdateAsync(Guid id, SaveAccessTemplateRequest request)
    {
        var template = await repository.GetByIdAsync(id);
        if (template is null)
        {
            return new AccessTemplateResult(AccessTemplateOutcome.NotFound);
        }

        var problem = await ValidateAsync(request, id);
        if (problem is not null)
        {
            return new AccessTemplateResult(problem.Value);
        }

        var before = AccessOf(template);
        template.Name = request.Name.Trim();
        CopyInto(template, request);
        template.UpdatedAt = DateTime.UtcNow;
        if (template.IsDefault)
        {
            await repository.ClearDefaultExceptAsync(template.Id);
        }

        var linked = before == AccessOf(template) ? new List<User>() : await repository.GetLinkedUsersAsync(id);
        foreach (var user in linked)
        {
            Grant(template, user);
        }

        await repository.SaveChangesAsync();
        await NotifyAsync(linked);
        logger.LogInformation("Access template {TemplateId} updated, {Count} accounts given its new access", id, linked.Count);
        return new AccessTemplateResult(AccessTemplateOutcome.Done, await FindVmAsync(id));
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var removed = await repository.DeleteAsync(id);
        if (removed)
        {
            logger.LogInformation("Access template {TemplateId} deleted", id);
        }
        return removed;
    }

    public async Task<AccessTemplateApplyResult> ApplyAsync(Guid id, IReadOnlyCollection<Guid> userIds)
    {
        var template = await repository.GetByIdAsync(id);
        if (template is null)
        {
            return new AccessTemplateApplyResult(AccessTemplateOutcome.NotFound);
        }

        var wanted = userIds.Distinct().ToList();
        var users = await repository.GetUsersAsync(wanted);
        var changed = users.Where(u => !u.IsAdmin).ToList();
        foreach (var user in changed)
        {
            Grant(template, user);
        }

        await repository.SaveChangesAsync();
        await NotifyAsync(changed);
        logger.LogInformation("Access template {TemplateId} given to {Count} accounts", id, changed.Count);
        return new AccessTemplateApplyResult(AccessTemplateOutcome.Done, new ApplyAccessTemplateResponse
        {
            Applied = changed.Count,
            SkippedAdmins = users.Count - changed.Count,
            NotFound = wanted.Count - users.Count
        });
    }

    public async Task<AccessTemplate?> ForNewAccountAsync(Guid? chosenTemplateId)
    {
        if (chosenTemplateId is Guid chosen && await repository.GetByIdAsync(chosen) is { } template)
        {
            return template;
        }
        return await repository.GetDefaultAsync();
    }

    private static string AccessOf(AccessTemplate t) => string.Join('|',
        t.HasAllLibraryAccess,
        string.Join(',', t.AllowedLibraryIds.Order()),
        t.HasAllIptvAccess,
        string.Join(',', t.AllowedIptvPlaylistIds.Order()),
        t.CanRequestMedia,
        t.RequestApproval,
        t.EnableAiRecommendations,
        t.CanRecordLiveTv,
        t.DvrStorageQuotaBytes,
        t.CanTimeshiftIptv,
        t.CanAddCustomPodcastFeeds,
        t.CanUseDiscover,
        t.CanUseReleaseCalendar);

    private static void Grant(AccessTemplate template, User user)
    {
        template.ApplyTo(user);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
    }

    private async Task NotifyAsync(IEnumerable<User> users)
    {
        foreach (var user in users)
        {
            await notifier.NotifyUserAccessUpdatedAsync(user.Id);
        }
    }

    private async Task<AccessTemplateVM?> FindVmAsync(Guid id) =>
        (await repository.GetAllAsync()).FirstOrDefault(t => t.Id == id);

    private async Task<AccessTemplateOutcome?> ValidateAsync(SaveAccessTemplateRequest request, Guid? exceptId)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length == 0) return AccessTemplateOutcome.NameRequired;
        if (name.Length > AccessTemplateLimits.NameLength) return AccessTemplateOutcome.NameTooLong;
        if ((request.Description?.Trim().Length ?? 0) > AccessTemplateLimits.DescriptionLength) return AccessTemplateOutcome.DescriptionTooLong;
        if (request.DvrStorageQuotaBytes < 0) return AccessTemplateOutcome.NegativeQuota;
        if (await repository.NameInUseAsync(name, exceptId)) return AccessTemplateOutcome.NameInUse;
        return null;
    }

    private static void CopyInto(AccessTemplate template, SaveAccessTemplateRequest request)
    {
        var description = request.Description?.Trim();
        template.Description = string.IsNullOrEmpty(description) ? null : description;
        template.IsDefault = request.IsDefault;
        template.HasAllLibraryAccess = request.HasAllLibraryAccess;
        template.AllowedLibraryIds = request.HasAllLibraryAccess ? new List<Guid>() : (request.AllowedLibraryIds ?? new List<Guid>()).Distinct().ToList();
        template.HasAllIptvAccess = request.HasAllIptvAccess;
        template.AllowedIptvPlaylistIds = request.HasAllIptvAccess ? new List<Guid>() : (request.AllowedIptvPlaylistIds ?? new List<Guid>()).Distinct().ToList();
        template.CanRequestMedia = request.CanRequestMedia;
        template.RequestApproval = AccountRequestApprovals.Resolve(request.RequestApproval, request.AutoApproveRequests, template.RequestApproval);
        template.EnableAiRecommendations = request.EnableAiRecommendations;
        template.CanRecordLiveTv = request.CanRecordLiveTv;
        template.DvrStorageQuotaBytes = request.DvrStorageQuotaBytes;
        template.CanTimeshiftIptv = request.CanTimeshiftIptv;
        template.CanAddCustomPodcastFeeds = request.CanAddCustomPodcastFeeds;
        template.CanUseDiscover = request.CanUseDiscover;
        template.CanUseReleaseCalendar = request.CanUseReleaseCalendar;
    }
}
