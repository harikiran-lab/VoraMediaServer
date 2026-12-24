using Vora.Domain.Entities.Media;

namespace Vora.Application.Media.Ai;

public sealed record MixInReach(IReadOnlyList<Guid> TrackOrder, string? ArtworkUrl, List<string> ArtworkUrls);

public static class MixReach
{
    public static List<Guid> TracksToLookUp(IEnumerable<GeneratedMix> mixes, MusicAccessFilter access) =>
        mixes
            .SelectMany(m => access.IsRestricted
                ? m.TrackOrder
                : MixCoverArt.UsesMosaic(m.Kind) ? m.TrackOrder.Take(MixCoverArt.TracksSampled) : Enumerable.Empty<Guid>())
            .Distinct()
            .ToList();

    public static async Task<Dictionary<Guid, AiTrackCandidate>> ArtAsync(IAiPlaylistRepository repository, IEnumerable<GeneratedMix> mixes, MusicAccessFilter access)
    {
        var trackIds = TracksToLookUp(mixes, access);
        if (trackIds.Count == 0) return new Dictionary<Guid, AiTrackCandidate>();
        return (await repository.GetTrackArtAsync(trackIds, access)).ToDictionary(a => a.TrackId);
    }

    public static Dictionary<Guid, AiTrackCandidate> ArtOf(IEnumerable<Track> tracks) =>
        tracks
            .GroupBy(t => t.Id)
            .ToDictionary(g => g.Key, g => new AiTrackCandidate(g.Key, g.First().Artist ?? g.First().Album?.Artist?.Name ?? string.Empty, AlbumCoverArt.For(g.First().Album)));

    public static MixInReach? For(GeneratedMix mix, IReadOnlyDictionary<Guid, AiTrackCandidate> art, MusicAccessFilter access)
    {
        if (!access.IsRestricted) return new MixInReach(mix.TrackOrder, mix.ArtworkUrl, Mosaic(mix.Kind, mix.TrackOrder, art));

        var order = mix.TrackOrder.Where(art.ContainsKey).ToList();
        if (order.Count == 0) return null;

        var cover = order.Select(id => art[id].ArtworkUrl).FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));
        return new MixInReach(order, cover, Mosaic(mix.Kind, order, art));
    }

    private static List<string> Mosaic(GeneratedMixKind kind, IEnumerable<Guid> order, IReadOnlyDictionary<Guid, AiTrackCandidate> art) =>
        MixCoverArt.UsesMosaic(kind)
            ? MixCoverArt.Pick(order.Take(MixCoverArt.TracksSampled).Where(art.ContainsKey).Select(id => art[id]))
            : new List<string>();
}
