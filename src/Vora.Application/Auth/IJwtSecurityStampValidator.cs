using Microsoft.Extensions.Caching.Memory;
using Vora.Application.Users;

namespace Vora.Application.Auth;

public interface IJwtSecurityStampValidator
{
    Task<bool> IsStampValidAsync(Guid userId, string stamp, Guid? profileId, string? profileStamp);
    Task<bool> HoldsServerAdminAsync(Guid profileId);
}

public class JwtSecurityStampValidator(IUserRepository repository, IMemoryCache cache) : IJwtSecurityStampValidator
{
    private const string UserStampCachePrefix = "auth:stamp:user:";
    private const string ProfileStampCachePrefix = "auth:stamp:profile:";
    private const string ServerAdminCachePrefix = "auth:admin:profile:";
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);

    public async Task<bool> IsStampValidAsync(Guid userId, string stamp, Guid? profileId, string? profileStamp)
    {
        if (string.IsNullOrEmpty(stamp)) return false;

        var userKey = UserStampCachePrefix + userId.ToString("N");
        if (!await MatchesAsync(userKey, stamp, () => repository.GetUserSecurityStampAsync(userId))) return false;

        if (profileId is not Guid profile) return true;
        if (string.IsNullOrEmpty(profileStamp)) return false;

        var profileKey = ProfileStampCachePrefix + profile.ToString("N");
        return await MatchesAsync(profileKey, profileStamp, () => repository.GetProfileSecurityStampAsync(profile));
    }

    public async Task<bool> HoldsServerAdminAsync(Guid profileId)
    {
        var key = ServerAdminCachePrefix + profileId.ToString("N");
        if (cache.TryGetValue<bool>(key, out var held)) return held;

        held = await repository.IsServerAdminProfileAsync(profileId);
        cache.Set(key, held, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheLifetime });
        return held;
    }

    private async Task<bool> MatchesAsync(string key, string presented, Func<Task<string?>> readCurrent)
    {
        if (cache.TryGetValue<string>(key, out var cached) && string.Equals(cached, presented, StringComparison.Ordinal))
        {
            return true;
        }

        var current = await readCurrent();
        if (current is null)
        {
            cache.Remove(key);
            return false;
        }

        cache.Set(key, current, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheLifetime });
        return string.Equals(current, presented, StringComparison.Ordinal);
    }
}
