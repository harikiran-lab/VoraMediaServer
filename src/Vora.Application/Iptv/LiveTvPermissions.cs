using Vora.Application.Iptv.Dtos;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Iptv;

public sealed class LiveTvPermissionsVM
{
    public bool CanTimeshift { get; set; }
    public bool CanRecord { get; set; }
}

public static class LiveTvPermissions
{
    public static bool CanRecord(User account, UserProfile profile) =>
        account.DisabledAt is null
        && (account.IsAdmin || account.CanRecordLiveTv)
        && (profile.IsAdmin || profile.CanRecordLiveTv);

    public static bool CanTimeshift(User account) =>
        account.DisabledAt is null && (account.IsAdmin || account.CanTimeshiftIptv);

    public static bool AllowsProgram(UserProfile profile, IptvProgramDto program) =>
        IptvEpgService.IsProgramAllowed(program, profile.AllowedTvRatings, profile.BlockUnratedContent);

    public static async Task<bool> CanRecordAsync(IIptvRepository repository, Guid profileId)
    {
        if (await repository.GetUserProfileAsync(profileId) is not { } profile) return false;
        return CanRecord(await repository.GetUserWithQuotaAsync(profile.UserId), profile);
    }

    public static async Task<LiveTvPermissionsVM> ForProfileAsync(IIptvRepository repository, Guid profileId)
    {
        if (await repository.GetUserProfileAsync(profileId) is not { } profile) return new LiveTvPermissionsVM();
        var account = await repository.GetUserWithQuotaAsync(profile.UserId);
        return new LiveTvPermissionsVM { CanTimeshift = CanTimeshift(account), CanRecord = CanRecord(account, profile) };
    }
}
