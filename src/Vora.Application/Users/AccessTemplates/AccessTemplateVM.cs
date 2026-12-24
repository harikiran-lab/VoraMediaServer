using System.Linq.Expressions;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Users.AccessTemplates;

public class AccessTemplateVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsDefault { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int AccountCount { get; set; }
    public bool HasAllLibraryAccess { get; set; }
    public List<Guid> AllowedLibraryIds { get; set; } = new();
    public bool HasAllIptvAccess { get; set; }
    public List<Guid> AllowedIptvPlaylistIds { get; set; } = new();
    public bool CanRequestMedia { get; set; }
    public AccountRequestApproval RequestApproval { get; set; }
    public bool AutoApproveRequests => RequestApproval == AccountRequestApproval.Automatic;
    public bool EnableAiRecommendations { get; set; }
    public bool CanRecordLiveTv { get; set; }
    public long DvrStorageQuotaBytes { get; set; }
    public bool CanTimeshiftIptv { get; set; }
    public bool CanAddCustomPodcastFeeds { get; set; }
    public bool CanUseDiscover { get; set; }
    public bool CanUseReleaseCalendar { get; set; }

    public static Expression<Func<AccessTemplate, AccessTemplateVM>> ProjectionWith(IQueryable<User> users) =>
        t => new AccessTemplateVM
        {
            Id = t.Id,
            Name = t.Name,
            Description = t.Description,
            IsDefault = t.IsDefault,
            CreatedAt = t.CreatedAt,
            UpdatedAt = t.UpdatedAt,
            AccountCount = users.Count(u => u.AccessTemplateId == t.Id && !u.IsAdmin),
            HasAllLibraryAccess = t.HasAllLibraryAccess,
            AllowedLibraryIds = t.AllowedLibraryIds,
            HasAllIptvAccess = t.HasAllIptvAccess,
            AllowedIptvPlaylistIds = t.AllowedIptvPlaylistIds,
            CanRequestMedia = t.CanRequestMedia,
            RequestApproval = t.RequestApproval,
            EnableAiRecommendations = t.EnableAiRecommendations,
            CanRecordLiveTv = t.CanRecordLiveTv,
            DvrStorageQuotaBytes = t.DvrStorageQuotaBytes,
            CanTimeshiftIptv = t.CanTimeshiftIptv,
            CanAddCustomPodcastFeeds = t.CanAddCustomPodcastFeeds,
            CanUseDiscover = t.CanUseDiscover,
            CanUseReleaseCalendar = t.CanUseReleaseCalendar
        };
}

public class SaveAccessTemplateRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsDefault { get; set; }
    public bool HasAllLibraryAccess { get; set; } = true;
    public List<Guid> AllowedLibraryIds { get; set; } = new();
    public bool HasAllIptvAccess { get; set; } = true;
    public List<Guid> AllowedIptvPlaylistIds { get; set; } = new();
    public bool CanRequestMedia { get; set; }
    public AccountRequestApproval? RequestApproval { get; set; }
    public bool AutoApproveRequests { get; set; }
    public bool EnableAiRecommendations { get; set; }
    public bool CanRecordLiveTv { get; set; }
    public long DvrStorageQuotaBytes { get; set; }
    public bool CanTimeshiftIptv { get; set; }
    public bool CanAddCustomPodcastFeeds { get; set; }
    public bool CanUseDiscover { get; set; } = true;
    public bool CanUseReleaseCalendar { get; set; } = true;
}

public class ApplyAccessTemplateRequest
{
    public List<Guid> UserIds { get; set; } = new();
}

public class ApplyAccessTemplateResponse
{
    public int Applied { get; set; }
    public int SkippedAdmins { get; set; }
    public int NotFound { get; set; }
}
