using Vora.Domain.Entities.Media;

namespace Vora.Application.Posters;

// The three ratings a poster overlay's ratings cluster draws, each in its own
// slot: the server (Vora) rating, then the library's Third Party Rating 1 and 2
// (docs/artwork-image-cache.md, "Ratings cluster").
public sealed record OverlayRatings(
    decimal? ServerAdminRating,
    string? Rating1Name,
    decimal? Rating1,
    string? Rating2Name,
    decimal? Rating2)
{
    public static OverlayRatings Of(MediaItem item) => new(
        item.ServerAdminRating,
        item.ThirdPartyRating1Name,
        item.ThirdPartyRating1,
        item.ThirdPartyRating2Name,
        item.ThirdPartyRating2);

    // A season's ratings with its show's standing in for the ones it doesn't
    // have, one rating at a time: a season with its own Rotten Tomatoes score but
    // no Vora rating draws its own Rotten Tomatoes score and the show's Vora
    // rating. Once the season has a score of its own, that one is drawn instead.
    // A show's score fills the same slot on the season, unless the season already
    // draws a score from that source in its other slot, so no source is drawn
    // twice. A season's score from another source than the show draws in that
    // slot (a TMDB score an older scan put in every season) is not the library's
    // choice for the slot, so the show's score is drawn there instead.
    public OverlayRatings OrShows(OverlayRatings show)
    {
        var own = new OverlayRatings(
            ServerAdminRating,
            OwnsSlot(Rating1Name, Rating1, show.Rating1Name, show.Rating1) ? Rating1Name : null,
            OwnsSlot(Rating1Name, Rating1, show.Rating1Name, show.Rating1) ? Rating1 : null,
            OwnsSlot(Rating2Name, Rating2, show.Rating2Name, show.Rating2) ? Rating2Name : null,
            OwnsSlot(Rating2Name, Rating2, show.Rating2Name, show.Rating2) ? Rating2 : null);

        var (name1, rating1) = own.Rating1.HasValue ? (own.Rating1Name, own.Rating1) : own.Borrow(show.Rating1Name, show.Rating1, Rating1Name, Rating1);
        var (name2, rating2) = own.Rating2.HasValue ? (own.Rating2Name, own.Rating2) : own.Borrow(show.Rating2Name, show.Rating2, Rating2Name, Rating2);
        return new OverlayRatings(ServerAdminRating ?? show.ServerAdminRating, name1, rating1, name2, rating2);
    }

    private static bool OwnsSlot(string? ownName, decimal? ownRating, string? showName, decimal? showRating) =>
        ownRating.HasValue && (!showRating.HasValue || SameSource(ownName, showName));

    private (string? Name, decimal? Rating) Borrow(string? showName, decimal? showRating, string? ownName, decimal? ownRating)
    {
        var alreadyDrawn = (Rating1.HasValue && SameSource(Rating1Name, showName))
            || (Rating2.HasValue && SameSource(Rating2Name, showName));
        return showRating.HasValue && !alreadyDrawn ? (showName, showRating) : (ownName, ownRating);
    }

    private static bool SameSource(string? a, string? b) =>
        a != null && b != null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
