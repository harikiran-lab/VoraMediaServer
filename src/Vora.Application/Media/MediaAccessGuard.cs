namespace Vora.Application.Media;

public interface IMediaAccessGuard
{
    Task<bool> CanOpenAsync(Guid mediaItemId, MediaAccessFilter access);
    Task<bool> CanOpenExtraAsync(Guid extraId, MediaAccessFilter access);
    Task<HashSet<Guid>> OpenableAsync(IEnumerable<Guid> mediaItemIds, MediaAccessFilter access);
}

public sealed class MediaAccessGuard(IMediaRepository media) : IMediaAccessGuard
{
    public async Task<bool> CanOpenAsync(Guid mediaItemId, MediaAccessFilter access) =>
        !access.LimitsAnyTitle() || (await media.GetAccessibleIdsAsync([mediaItemId], access)).Contains(mediaItemId);

    public async Task<bool> CanOpenExtraAsync(Guid extraId, MediaAccessFilter access)
    {
        if (!access.LimitsAnyTitle()) return true;
        return await media.GetExtraOwnerIdAsync(extraId) is Guid owner && await CanOpenAsync(owner, access);
    }

    public async Task<HashSet<Guid>> OpenableAsync(IEnumerable<Guid> mediaItemIds, MediaAccessFilter access) =>
        access.LimitsAnyTitle() ? await media.GetAccessibleIdsAsync(mediaItemIds, access) : mediaItemIds.ToHashSet();
}
