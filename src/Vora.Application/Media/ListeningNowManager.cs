namespace Vora.Application.Media;

public interface IListeningNowManager
{
    Task<List<ServerPlaybackSessionVM>> GetAsync(Guid? viewerProfileId, Guid? onlyAccountId, MusicAccessFilter access);
}

public class ListeningNowManager(IServerPlaybackTracker tracker, IMusicRepository music) : IListeningNowManager
{
    public async Task<List<ServerPlaybackSessionVM>> GetAsync(Guid? viewerProfileId, Guid? onlyAccountId, MusicAccessFilter access)
    {
        var active = tracker.GetActive(viewerProfileId, onlyAccountId);
        if (active.Count == 0 || !access.IsRestricted) return active;

        var trackIds = active.Select(s => s.TrackId).Distinct().ToList();
        var openable = (await music.GetTracksByIdsAsync(trackIds, access)).Select(t => t.Id).ToHashSet();
        return active.Where(s => openable.Contains(s.TrackId)).ToList();
    }
}
