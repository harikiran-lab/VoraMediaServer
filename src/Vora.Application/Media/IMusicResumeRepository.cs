using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Application.Media;

public static class MusicResumeLimits
{
    public const int MaxPoints = 20;
    public const int MaxQueue = 300;
    public const int MaxAccepted = 1000;
    public const int LookBehind = 50;
    public const double MaxPositionSeconds = 86400;
    public const int MaxSourceName = 128;
}

public interface IMusicResumeRepository
{
    Task SaveAsync(Guid profileId, MusicPlaySource source, Guid sourceId, string? sourceName, IReadOnlyList<Guid> trackIds, int trackIndex, double positionSeconds);
    Task RemoveAsync(Guid profileId, MusicPlaySource source, Guid sourceId);
    Task<List<MusicResumePoint>> GetAsync(Guid profileId, int limit);
    Task<MusicResumePoint?> GetAsync(Guid profileId, MusicPlaySource source, Guid sourceId);
}
