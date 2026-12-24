using Vora.Application.Search.ViewModels;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Application.Media;

public interface IMusicRepository
{
    Task<List<MusicSearchResultVM>> SearchAsync(string query, MusicAccessFilter access, int limit);

    Task<bool> SetTrackLikedAsync(Guid profileId, Guid trackId, bool liked);
    Task<HashSet<Guid>> GetLikedTrackIdsAsync(Guid profileId, IEnumerable<Guid> trackIds);
    Task<List<Track>> GetLikedTracksAsync(Guid profileId, MusicAccessFilter access);

    Task<SetMusicRatingResult> SetAlbumRatingAsync(Guid profileId, Guid albumId, decimal? rating, bool isAdmin);
    Task<SetMusicRatingResult> SetArtistRatingAsync(Guid profileId, Guid artistId, decimal? rating, bool isAdmin);

    Task RecordPlayAsync(Guid profileId, Guid trackId, int durationListenedSeconds, bool completed, MusicPlaySource source = MusicPlaySource.None, Guid? sourceId = null);
    Task<List<RecentPlay>> GetRecentPlaysAsync(Guid profileId, int limit);
    Task<List<Track>> GetTracksByIdsAsync(IReadOnlyCollection<Guid> trackIds, MusicAccessFilter access);
    Task<List<Track>> GetRecentlyPlayedTracksAsync(Guid profileId, MusicAccessFilter access, int limit);
    Task<List<Track>> GetTopPlayedTracksAsync(Guid profileId, MusicAccessFilter access, int limit);
    Task<List<Artist>> GetTopPlayedArtistsAsync(Guid profileId, MusicAccessFilter access, int limit);
    Task<List<Artist>> GetCoPlayedArtistsAsync(Guid artistId, MusicAccessFilter access, int limit);
    Task<List<Album>> GetRecentlyAddedAlbumsAsync(MusicAccessFilter access, int limit);
    Task<(List<Album> Albums, int Total)> GetAlbumsPageAsync(Guid? libraryId, MusicAccessFilter access, AlbumSortOrder sort, int offset, int limit, string? search = null, string? genre = null);

    Task<Artist?> GetArtistByNameAsync(Guid libraryId, string name);
    Task<Artist?> FindArtistByNameAsync(string name);
    Task<Album?> FindAlbumByArtistAndTitleAsync(string artistName, string albumTitle);
    Task<List<Album>> GetAlbumsByTitleAsync(Guid artistId, string title);
    Task<List<(Guid AlbumId, string FilePath)>> GetAlbumFilePathsAsync(IReadOnlyCollection<Guid> albumIds);
    Task<List<Track>> GetTracksByAlbumAndNumberAsync(Guid albumId, int trackNumber, int? discNumber);
    Task<List<Vora.Plugins.Dtos.MusicFilePlacement>> GetMusicFilePlacementsAsync(Guid libraryId);
    Task AddArtistAsync(Artist artist);
    Task AddAlbumAsync(Album album);
    Task UpdateArtistAsync(Artist artist);
    Task UpdateAlbumAsync(Album album);

    Task<List<Artist>> GetArtistsAsync(Guid? libraryId, MusicAccessFilter access, int? limit = null);
    Task<List<Guid>> GetArtistIdsForArtworkRefreshAsync(Guid libraryId, bool force, DateTime checkedBefore);
    Task<List<Guid>> GetAlbumIdsForArtworkRefreshAsync(Guid libraryId, bool force, DateTime checkedBefore);
    Task<Artist?> GetArtistByIdAsync(Guid artistId, MusicAccessFilter access);
    Task<Album?> GetAlbumByIdAsync(Guid albumId, MusicAccessFilter access);

    // The artist and album pages. Each is one query and carries the profile's
    // own marks (likes, ratings) with it; with no profile, there are none.
    Task<ArtistPage?> GetArtistPageAsync(Guid artistId, Guid? profileId, MusicAccessFilter access);
    Task<List<ViewerAlbum>> GetAlbumsForArtistAsync(Guid artistId, Guid? profileId, MusicAccessFilter access);
    Task<AlbumPage?> GetAlbumPageAsync(Guid albumId, Guid? profileId, MusicAccessFilter access);
    Task<List<ViewerTrack>> GetTracksForAlbumAsync(Guid albumId, Guid? profileId, MusicAccessFilter access);
    Task<List<ViewerTrack>> GetTracksForArtistAsync(Guid artistId, Guid? profileId, MusicAccessFilter access);
    Task<List<ViewerTrack>> GetTopTracksForArtistAsync(Guid artistId, Guid? profileId, MusicAccessFilter access, int limit);

    // The profile's likes and ratings of songs already chosen, in one query.
    Task<Dictionary<Guid, TrackMarks>> GetTrackMarksAsync(Guid profileId, IReadOnlyCollection<Guid> trackIds);
    Task<Track?> GetTrackByIdAsync(Guid trackId, MusicAccessFilter access);
    Task<string?> GetTrackFilePathAsync(Guid trackId, MusicAccessFilter access);

    Task<Artist?> GetArtistForUpdateAsync(Guid artistId);
    Task<List<PopularityRefreshTarget>> GetArtistsDueForPopularityRefreshAsync(DateTime staleBefore, int limit);
    Task<List<PopularityRefreshTarget>> GetLibraryArtistsForPopularityRefreshAsync(Guid libraryId, DateTime refreshedBefore);
    Task<Artist?> GetArtistCatalogForUpdateAsync(Guid artistId);
    Task StageArtistTagsAsync(Guid artistId, IReadOnlyList<string> tags, string source);
    Task SaveMusicChangesAsync(CancellationToken cancellationToken);
    Task<List<ContentRatingTarget>> GetAlbumsDueForContentRatingAsync(DateTime recheckBefore, int limit);
    Task<List<TrackForProfile>> GetTracksNeedingProfilesAsync();
    Task<int> SaveTrackProfilesAsync(IReadOnlyList<TrackProfileUpdate> profiles);
    Task<List<TrackDescriptor>> GetTrackDescriptorsAsync();
    Task<Dictionary<Guid, List<string>>> GetAllArtistTagNamesAsync(int perArtist);
    Task<int> SaveTrackEmbeddingsAsync(IReadOnlyList<TrackEmbeddingUpdate> embeddings);
    Task<List<Track>> GetAlbumTracksForUpdateAsync(Guid albumId);
    Task<Album?> GetAlbumForUpdateAsync(Guid albumId);
    Task<Track?> GetTrackForUpdateAsync(Guid trackId);
    Task<(Guid AlbumId, Guid TrackId, int FileCount)?> GetMusicFileOwnerAsync(Guid libraryId, string filePath);
    Task MovePartAsync(string filePath, Guid trackId, long? sizeBytes);
    Task DeleteTrackIfItHasNoFilesAsync(Guid trackId);
    Task UpdateTrackAsync(Track track);

    Task<List<GenreSummary>> GetGenreSummariesAsync(MusicAccessFilter access);
    Task<GenreContent> GetGenreContentAsync(string genre, MusicAccessFilter access);

    /// <summary>
    /// Each mood's track count and the album covers of its most played tracks
    /// (up to <paramref name="coversPerMood"/>, in the order a mood's page
    /// lists them; null where a track has no cover), in two queries.
    /// </summary>
    Task<Dictionary<string, MoodSample>> GetMoodSamplesAsync(MusicAccessFilter access, int coversPerMood);
    Task<int> CountTracksForMoodAsync(string mood, MusicAccessFilter access);
    Task<List<Track>> GetTracksForMoodAsync(string mood, MusicAccessFilter access, int skip, int take);
    Task<List<Track>> GetRandomTracksForMoodAsync(string mood, MusicAccessFilter access, int count);

    Task<(List<AdminPlayHistoryRow> Rows, int Total)> GetAdminPlayHistoryAsync(Guid? profileId, DateTime? from, DateTime? to, string? search, int page, int pageSize);
    Task<List<AdminTopTrackRow>> GetServerTopTracksAsync(DateTime? from, DateTime? to, int limit);
    Task<List<AdminTopArtistRow>> GetServerTopArtistsAsync(DateTime? from, DateTime? to, int limit);
    Task<List<AdminProfilePlayCount>> GetPlaysPerProfileAsync(DateTime? from, DateTime? to);
}

public sealed class AdminPlayHistoryRow
{
    public Guid Id { get; init; }
    public Guid ProfileId { get; init; }
    public required string ProfileName { get; init; }
    public Guid TrackId { get; init; }
    public required string TrackTitle { get; init; }
    public string? Artist { get; init; }
    public string? AlbumTitle { get; init; }
    public string? AlbumArtworkUrl { get; init; }
    public DateTime PlayedAt { get; init; }
    public int DurationListenedSeconds { get; init; }
    public bool Completed { get; init; }
}

public sealed class AdminTopTrackRow
{
    public Guid TrackId { get; init; }
    public required string TrackTitle { get; init; }
    public string? Artist { get; init; }
    public string? AlbumTitle { get; init; }
    public string? AlbumArtworkUrl { get; init; }
    public int PlayCount { get; init; }
}

public sealed class AdminTopArtistRow
{
    public Guid ArtistId { get; init; }
    public required string ArtistName { get; init; }
    public string? ArtworkUrl { get; init; }
    public int PlayCount { get; init; }
}

public sealed class AdminProfilePlayCount
{
    public Guid ProfileId { get; init; }
    public required string ProfileName { get; init; }
    public int PlayCount { get; init; }
}

public sealed record MoodSample(int TrackCount, IReadOnlyList<string?> Covers);

public sealed class GenreSummary
{
    public required string Name { get; init; }
    public int TrackCount { get; init; }
    public int AlbumCount { get; init; }
    public int ArtistCount { get; init; }
    public string? SampleArtworkUrl { get; init; }
}

public sealed class GenreContent
{
    public required string Name { get; init; }
    public List<Artist> Artists { get; set; } = new();
    public List<Album> Albums { get; set; } = new();
    public int AlbumCount { get; set; }
    public string? SampleArtworkUrl { get; set; }
    public List<Track> Tracks { get; set; } = new();
}

public sealed class SetMusicRatingResult
{
    public bool Found { get; init; }
    public bool ServerAdminRatingChanged { get; init; }
}

public class MusicAccessFilter
{
    public bool HasAllLibraryAccess { get; init; } = true;
    public List<Guid> AllowedLibraryIds { get; init; } = new();

    // The music ratings this profile may hear — "Clean", "Explicit". Empty means
    // no music restriction, the same meaning an empty allowlist has for movies
    // and TV.
    public List<string> AllowedRatings { get; init; } = new();

    // Derived, never set. It used to be set from the profile's single
    // hasAllRatings claim, which is true only when movies, TV AND music are all
    // unrestricted. So a parent who restricted a child's movies and left music
    // open got HasAllRatings=false with an empty music allowlist — and the
    // filter then hid every track tagged Clean or Explicit, leaving only the
    // untagged ones. Music's restriction has to come from music's allowlist, and
    // making this computed is what stops a construction site getting it wrong.
    public bool HasAllRatings => AllowedRatings.Count == 0;

    public bool BlockUnratedContent { get; init; }

    public bool IsRestricted => !HasAllLibraryAccess || !HasAllRatings || BlockUnratedContent;

    public static MusicAccessFilter Unrestricted => new();
}

public sealed record PopularityRefreshTarget(Guid ArtistId, string ArtistName);

public sealed record ContentRatingTarget(Guid AlbumId, string ArtistName, string AlbumTitle);

public sealed record TrackForProfile(Guid TrackId, string Title, string? Artist, string? AlbumTitle, int? Year, string? Genre, Guid? AlbumArtistId);

public sealed record TrackProfileUpdate(Guid TrackId, List<string> Moods, Vora.Domain.Enums.TrackEnergy? Energy, List<string> Themes, List<string> GoodFor, bool IsInstrumental);

public sealed record TrackDescriptor(
    Guid TrackId,
    string Title,
    string? Artist,
    string? AlbumTitle,
    int? Year,
    string? Genre,
    Guid? AlbumArtistId,
    List<string>? Moods,
    Vora.Domain.Enums.TrackEnergy? Energy,
    List<string>? Themes,
    List<string>? GoodFor,
    bool? IsInstrumental,
    string? EmbeddedHash,
    string? EmbeddedModel);

public sealed record TrackEmbeddingUpdate(Guid TrackId, float[] Vector, string SourceHash, string Model);

public sealed record RecentPlay(Guid TrackId, DateTime PlayedAt, MusicPlaySource Source, Guid? SourceId);

// A song with the profile's marks on it.
public sealed record ViewerTrack(Track Track, bool IsLiked, decimal? MyRating);

public sealed record TrackMarks(bool IsLiked, decimal? MyRating);

// An album with the profile's rating of it.
public sealed record ViewerAlbum(Album Album, decimal? MyRating);

// The top of an artist's page: the artist, the profile's rating and the
// artist's tags, heaviest first.
public sealed record ArtistPage(Artist Artist, decimal? MyRating, List<string> Tags);

// The top of an album's page: the album with its artist and the profile's
// rating. ArtistBackgroundUrl is the artist's backdrop when the profile may see
// the artist, for an album with none of its own; MusicManager decides whether
// to use it.
public sealed record AlbumPage(Album Album, decimal? MyRating, string? ArtistBackgroundUrl);
