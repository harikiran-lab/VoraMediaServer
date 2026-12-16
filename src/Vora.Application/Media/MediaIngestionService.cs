using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Libraries;
using Vora.Application.Notifications;
using Vora.Application.Requests;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Media;

public class MediaIngestionService : IMediaIngestionService
{
    private const string MusicArtworkUrlPrefix = "/api/artwork/custom/";

    private readonly IMediaRepository _repository;
    private readonly ILibraryRepository _libraryRepository;
    private readonly IRequestManager _requestManager;
    private readonly IMusicRepository _musicRepository;
    private readonly ITaskQueueManager _taskQueue;
    private readonly IMediaAnalyzerService _analyzerService;
    private readonly Vora.Application.Metadata.ReferenceWriteGate _writeGate;
    private readonly ISystemSettingsRepository _settingsRepo;
    private readonly IAdminNotificationManager _adminNotifications;
    private readonly ILogger<MediaIngestionService> _logger;
    private readonly string _artworkBasePath;

    public MediaIngestionService(
        IMediaRepository repository,
        ILibraryRepository libraryRepository,
        IRequestManager requestManager,
        IMusicRepository musicRepository,
        ITaskQueueManager taskQueue,
        IMediaAnalyzerService analyzerService,
        Vora.Application.Metadata.ReferenceWriteGate writeGate,
        ISystemSettingsRepository settingsRepo,
        IAdminNotificationManager adminNotifications,
        IOptions<StoragePathsOptions> storagePaths,
        ILogger<MediaIngestionService> logger)
    {
        _adminNotifications = adminNotifications;
        _repository = repository;
        _libraryRepository = libraryRepository;
        _requestManager = requestManager;
        _musicRepository = musicRepository;
        _taskQueue = taskQueue;
        _analyzerService = analyzerService;
        _writeGate = writeGate;
        _settingsRepo = settingsRepo;
        _logger = logger;

        _artworkBasePath = StorageRoots.CustomArtwork(storagePaths.Value);

        if (!Directory.Exists(_artworkBasePath))
        {
            Directory.CreateDirectory(_artworkBasePath);
        }
    }

    public async Task<(List<string> FolderPaths, string? ScannerRegex, List<string> ExcludeFilters)> GetLibraryDetailsAsync(LibraryHandle library)
    {
        var libraryId = library.Value;
        var row = await _libraryRepository.GetProjectedByIdAsync(libraryId, l => new { l.FolderPaths, l.ScannerRegex, l.ExcludeFilters });
        if (row == null) throw new InvalidOperationException($"Library {libraryId} not found.");

        var settings = await _settingsRepo.GetSettingsAsync();
        var excludeFilters = LibraryFileFilter.Combine(row.ExcludeFilters, settings.ScanIgnoredFolders);

        return (row.FolderPaths, row.ScannerRegex, excludeFilters);
    }

    public async Task<Vora.Plugins.Dtos.LocalMetadataMode> GetLocalMetadataModeAsync(LibraryHandle library)
    {
        var row = await _libraryRepository.GetProjectedByIdAsync(library.Value, l => new { l.LocalMetadataMode });
        return row == null ? Vora.Plugins.Dtos.LocalMetadataMode.Off : (Vora.Plugins.Dtos.LocalMetadataMode)(int)row.LocalMetadataMode;
    }

    public async Task<MediaItemHandle?> FindHandMatchedOwnerAsync(LibraryHandle library, string knownFilePath)
    {
        var owner = await _repository.GetTitleOwningFileAsync(library.Value, knownFilePath);
        return owner is { MatchedByHand: true } ? new MediaItemHandle(owner.TitleId) : null;
    }

    public async Task<LibraryHandle?> GetLibraryForMediaAsync(MediaItemHandle item)
    {
        var row = await _repository.GetProjectedAsync(item.Value, m => new { m.LibraryId });
        return row == null ? null : new LibraryHandle(row.LibraryId);
    }

    public Task<HashSet<string>> GetExistingLibraryPathsAsync(LibraryHandle library) =>
        _repository.GetExistingLibraryPathsAsync(library.Value);

    public async Task SetEpisodeRangesAsync(LibraryHandle library, IReadOnlyDictionary<string, EpisodeRange> rangeByFile)
    {
        var updated = await _repository.SetEpisodeEndNumbersAsync(library.Value, rangeByFile);
        if (updated > 0)
        {
            _logger.LogInformation("Recorded the episode range of {Count} multi-episode file(s) in library {LibraryId}.", updated, library.Value);
        }
    }

    public async Task ReportUnreadableEpisodeFilesAsync(LibraryHandle library, IReadOnlyList<string> filePaths)
    {
        if (filePaths.Count == 0) return;

        var name = await _libraryRepository.GetProjectedByIdAsync(library.Value, l => l.Name) ?? "a TV library";
        var example = Path.GetFileName(filePaths[0]);
        _logger.LogWarning("Left {Count} file(s) in {Library} out because their names give no episode Vora can read, for example {Example}.", filePaths.Count, name, example);

        var message = filePaths.Count == 1
            ? $"\"{example}\" in {name} wasn't added because Vora couldn't tell which episode it is. Libraries → {name} → Episode file names → Check my files shows how Vora reads each file."
            : $"{filePaths.Count} files in {name} weren't added because Vora couldn't tell which episode each one is, for example \"{example}\". Libraries → {name} → Episode file names → Check my files lists them and how Vora reads the rest.";
        var context = JsonSerializer.Serialize(new { kind = "unreadable-episode-files", libraryId = library.Value });
        await _adminNotifications.RaiseAsync(AdminNotificationSeverity.Warning, "Some episode files weren't added", message, context, deduplicateByContext: true);
    }

    public async Task ForgetAlbumArtAndYearAsync(Guid albumId)
    {
        var album = await _musicRepository.GetAlbumForUpdateAsync(albumId);
        if (album == null) return;

        if (!album.IsLocked(nameof(album.ArtworkUrl))) album.ArtworkUrl = null;
        if (!album.IsLocked(nameof(album.BackgroundUrl))) album.BackgroundUrl = null;
        if (!album.IsLocked(nameof(album.DiscArtUrl))) album.DiscArtUrl = null;
        if (!album.IsLocked(nameof(album.Year))) album.Year = null;
        if (!album.IsLocked(nameof(album.MusicBrainzId))) album.MusicBrainzId = null;
        album.ArtworkCheckedAt = null;
        await _musicRepository.UpdateAlbumAsync(album);
        _taskQueue.QueueRefreshAlbumArtwork(album.Id, album.Title);
    }

    public Task<List<MusicFilePlacement>> GetMusicFilePlacementsAsync(LibraryHandle library) =>
        _musicRepository.GetMusicFilePlacementsAsync(library.Value);

    public Task<List<string>> GetFirstEpisodeFilePathsAsync(LibraryHandle library) =>
        _repository.GetFirstEpisodeFilePathsAsync(library.Value);

    public Task<List<MovieFilePlacement>> GetFilesOfMoviesWithSeveralFilesAsync(LibraryHandle library) =>
        _repository.GetFilesOfMoviesWithSeveralFilesAsync(library.Value);

    public Task<List<string>> GetLibraryItemFilePathsAsync(LibraryHandle library) =>
        _repository.GetLibraryItemFilePathsAsync(library.Value);

    public Task RemoveMediaItemByPathAsync(string filePath) =>
        _repository.DeleteMediaByFilePathAsync(filePath);

    public Task<List<string>> GetMediaFilePathsAsync(MediaItemHandle item) =>
        _repository.GetMediaFilePathsAsync(item.Value);

    public async Task<MediaItemHandle> EnsureMovieAsync(LibraryHandle library, string title, int? year, string? tmdbId, string? imdbId, string? tvdbId = null, string? edition = null)
    {
        var libraryId = library.Value;
        var movieId = await _repository.GetMovieIdByExternalIdAsync(tmdbId, imdbId, libraryId)
            ?? await _repository.GetMovieIdByTitleAndYearAsync(title, year, libraryId, tmdbId, imdbId);
        if (movieId.HasValue) return new MediaItemHandle(movieId.Value);

        var movie = new Movie
        {
            Title = title,
            LibraryId = libraryId,
            AddedAt = DateTime.UtcNow,
            ReleaseDate = year.HasValue ? new DateOnly(year.Value, 1, 1) : null,
            TmdbId = tmdbId,
            ImdbId = imdbId,
            TvdbId = tvdbId,
            Edition = edition
        };
        await _repository.AddMediaItemAsync(movie);

        if (!string.IsNullOrWhiteSpace(tmdbId))
        {
            await _requestManager.ResolveRequestAsync(tmdbId, "Movie", movie.Id);
        }

        return new MediaItemHandle(movie.Id);
    }

    public async Task<MediaItemHandle> AddHomeVideoAsync(LibraryHandle library, string title, DateOnly? date)
    {
        var video = new Movie
        {
            Title = title,
            SortTitle = title,
            LibraryId = library.Value,
            AddedAt = DateTime.UtcNow,
            ReleaseDate = date
        };
        await _repository.AddMediaItemAsync(video);
        return new MediaItemHandle(video.Id);
    }

    public async Task<MediaItemHandle> EnsureTvShowAsync(LibraryHandle library, string title, int? year, string? tmdbId, string? imdbId, string? tvdbId = null)
    {
        var libraryId = library.Value;

        var resultId = Guid.Empty;
        var createdId = (Guid?)null;

        await _writeGate.RunAsync(async () =>
        {
            var showId = await _repository.GetTvShowIdByExternalIdAsync(tmdbId, imdbId, libraryId)
                ?? await _repository.GetTvShowIdByTitleAndYearAsync(title, year, libraryId);
            if (showId.HasValue)
            {
                resultId = showId.Value;
                return;
            }

            var show = new TvShow
            {
                Title = title,
                SortTitle = title,
                OriginalTitle = title,
                LibraryId = libraryId,
                AddedAt = DateTime.UtcNow,
                ReleaseDate = year.HasValue ? new DateOnly(year.Value, 1, 1) : null,
                TmdbId = tmdbId,
                ImdbId = imdbId,
                TvdbId = tvdbId
            };
            await _repository.AddMediaItemAsync(show);
            resultId = show.Id;
            createdId = show.Id;
        });

        if (createdId.HasValue && !string.IsNullOrWhiteSpace(tmdbId))
        {
            await _requestManager.ResolveRequestAsync(tmdbId, "TvShow", createdId.Value);
        }

        return new MediaItemHandle(resultId);
    }

    public async Task<bool> SeasonExistsAsync(MediaItemHandle tvShow, int seasonNumber)
    {
        var seasonId = await _repository.GetSeasonIdByNumberAsync(tvShow.Value, seasonNumber);
        return seasonId.HasValue;
    }

    public async Task<SeasonHandle> EnsureSeasonAsync(LibraryHandle library, MediaItemHandle tvShow, int seasonNumber)
    {
        var libraryId = library.Value;
        var tvShowId = tvShow.Value;

        var resultId = Guid.Empty;

        await _writeGate.RunAsync(async () =>
        {
            var seasonId = await _repository.GetSeasonIdByNumberAsync(tvShowId, seasonNumber);
            if (seasonId.HasValue)
            {
                resultId = seasonId.Value;
                return;
            }

            var season = new Season
            {
                Title = SeasonNames.Default(seasonNumber),
                SortTitle = SeasonNames.Default(seasonNumber),
                OriginalTitle = SeasonNames.Default(seasonNumber),
                SeasonNumber = seasonNumber,
                TvShowId = tvShowId,
                LibraryId = libraryId
            };
            await _repository.AddMediaItemAsync(season);
            resultId = season.Id;
        });

        return new SeasonHandle(resultId);
    }

    public async Task<MediaItemHandle> EnsureEpisodeAsync(LibraryHandle library, SeasonHandle season, int episodeNumber, string title, DateOnly? airDate, string? edition = null, int? endEpisodeNumber = null)
    {
        var libraryId = library.Value;
        var seasonId = season.Value;
        var episodeId = await _repository.GetEpisodeIdByNumberAsync(seasonId, episodeNumber);
        if (episodeId.HasValue)
        {
            if (endEpisodeNumber > episodeNumber)
            {
                await _repository.WidenEpisodeRangeAsync(episodeId.Value, endEpisodeNumber.Value);
            }
            return new MediaItemHandle(episodeId.Value);
        }

        var episode = new Episode
        {
            Title = title,
            SortTitle = title,
            OriginalTitle = title,
            LibraryId = libraryId,
            SeasonId = seasonId,
            EpisodeNumber = episodeNumber,
            EndEpisodeNumber = endEpisodeNumber > episodeNumber ? endEpisodeNumber : null,
            AddedAt = DateTime.UtcNow,
            ReleaseDate = airDate,
            Edition = edition
        };
        await _repository.AddMediaItemAsync(episode);
        return new MediaItemHandle(episode.Id);
    }

    public async Task<ArtistHandle> EnsureArtistAsync(LibraryHandle library, string name, string? sortName, byte[]? artworkBytes, string? artworkMimeType, byte[]? backgroundBytes = null, string? backgroundMimeType = null, byte[]? bannerBytes = null, string? bannerMimeType = null, byte[]? clearLogoBytes = null, string? clearLogoMimeType = null)
    {
        var libraryId = library.Value;
        var existing = await _musicRepository.GetArtistByNameAsync(libraryId, name);
        if (existing != null)
        {
            bool changed = false;
            if (string.IsNullOrEmpty(existing.ArtworkUrl) && artworkBytes != null && !existing.IsLocked(nameof(existing.ArtworkUrl)))
            {
                existing.ArtworkUrl = SaveArtworkBytes("artist", $"{libraryId}_{name}", artworkBytes, artworkMimeType);
                changed = true;
            }
            if (string.IsNullOrEmpty(existing.BackgroundUrl) && backgroundBytes != null && !existing.IsLocked(nameof(existing.BackgroundUrl)))
            {
                existing.BackgroundUrl = SaveArtworkBytes("artist_bg", $"{libraryId}_{name}", backgroundBytes, backgroundMimeType);
                changed = true;
            }
            if (string.IsNullOrEmpty(existing.BannerUrl) && bannerBytes != null && !existing.IsLocked(nameof(existing.BannerUrl)))
            {
                existing.BannerUrl = SaveArtworkBytes("artist_banner", $"{libraryId}_{name}", bannerBytes, bannerMimeType);
                changed = true;
            }
            if (string.IsNullOrEmpty(existing.ClearLogoUrl) && clearLogoBytes != null && !existing.IsLocked(nameof(existing.ClearLogoUrl)))
            {
                existing.ClearLogoUrl = SaveArtworkBytes("artist_logo", $"{libraryId}_{name}", clearLogoBytes, clearLogoMimeType);
                changed = true;
            }
            if (changed)
            {
                await _musicRepository.UpdateArtistAsync(existing);
            }
            return new ArtistHandle(existing.Id);
        }

        var artist = new Artist
        {
            Name = name,
            SortName = sortName,
            LibraryId = libraryId,
            ArtworkUrl = artworkBytes != null ? SaveArtworkBytes("artist", $"{libraryId}_{name}", artworkBytes, artworkMimeType) : null,
            BackgroundUrl = backgroundBytes != null ? SaveArtworkBytes("artist_bg", $"{libraryId}_{name}", backgroundBytes, backgroundMimeType) : null,
            BannerUrl = bannerBytes != null ? SaveArtworkBytes("artist_banner", $"{libraryId}_{name}", bannerBytes, bannerMimeType) : null,
            ClearLogoUrl = clearLogoBytes != null ? SaveArtworkBytes("artist_logo", $"{libraryId}_{name}", clearLogoBytes, clearLogoMimeType) : null
        };
        await _musicRepository.AddArtistAsync(artist);

        if (string.IsNullOrEmpty(artist.ArtworkUrl))
        {
            _taskQueue.QueueRefreshArtistArtwork(artist.Id, artist.Name);
        }

        return new ArtistHandle(artist.Id);
    }

    public async Task<AlbumHandle> EnsureAlbumAsync(LibraryHandle library, ArtistHandle artist, string title, int? year, string? genre, byte[]? artworkBytes, string? artworkMimeType, byte[]? backgroundBytes = null, string? backgroundMimeType = null, byte[]? discArtBytes = null, string? discArtMimeType = null, string? albumArtist = null, bool isCompilation = false, IReadOnlyList<string>? albumFolders = null)
    {
        var libraryId = library.Value;
        var artistId = artist.Value;
        var existing = await FindAlbumAsync(artistId, title, albumFolders);
        if (existing != null)
        {
            bool changed = false;
            if (string.IsNullOrEmpty(existing.ArtworkUrl) && artworkBytes != null && !existing.IsLocked(nameof(existing.ArtworkUrl)))
            {
                existing.ArtworkUrl = SaveArtworkBytes("album", $"{artistId}_{title}", artworkBytes, artworkMimeType);
                changed = true;
            }
            if (string.IsNullOrEmpty(existing.BackgroundUrl) && backgroundBytes != null && !existing.IsLocked(nameof(existing.BackgroundUrl)))
            {
                existing.BackgroundUrl = SaveArtworkBytes("album_bg", $"{artistId}_{title}", backgroundBytes, backgroundMimeType);
                changed = true;
            }
            if (string.IsNullOrEmpty(existing.DiscArtUrl) && discArtBytes != null && !existing.IsLocked(nameof(existing.DiscArtUrl)))
            {
                existing.DiscArtUrl = SaveArtworkBytes("album_disc", $"{artistId}_{title}", discArtBytes, discArtMimeType);
                changed = true;
            }
            if (string.IsNullOrEmpty(existing.AlbumArtist) && !string.IsNullOrWhiteSpace(albumArtist) && !existing.IsLocked(nameof(existing.AlbumArtist)))
            {
                existing.AlbumArtist = albumArtist;
                changed = true;
            }
            if (existing.Year == null && year != null && !existing.IsLocked(nameof(existing.Year)))
            {
                existing.Year = year;
                changed = true;
            }
            if (!existing.IsCompilation && isCompilation && !existing.IsLocked(nameof(existing.IsCompilation)))
            {
                existing.IsCompilation = true;
                changed = true;
            }
            if (changed)
            {
                await _musicRepository.UpdateAlbumAsync(existing);
            }
            return new AlbumHandle(existing.Id);
        }

        var album = new Album
        {
            Title = title,
            SortTitle = title,
            ArtistId = artistId,
            LibraryId = libraryId,
            Year = year,
            Genre = genre,
            AlbumArtist = albumArtist,
            IsCompilation = isCompilation,
            ArtworkUrl = artworkBytes != null ? SaveArtworkBytes("album", $"{artistId}_{title}", artworkBytes, artworkMimeType) : null,
            BackgroundUrl = backgroundBytes != null ? SaveArtworkBytes("album_bg", $"{artistId}_{title}", backgroundBytes, backgroundMimeType) : null,
            DiscArtUrl = discArtBytes != null ? SaveArtworkBytes("album_disc", $"{artistId}_{title}", discArtBytes, discArtMimeType) : null
        };
        await _musicRepository.AddAlbumAsync(album);

        if (string.IsNullOrEmpty(album.ArtworkUrl))
        {
            _taskQueue.QueueRefreshAlbumArtwork(album.Id, album.Title);
        }

        return new AlbumHandle(album.Id);
    }

    private async Task<Album?> FindAlbumAsync(Guid artistId, string title, IReadOnlyList<string>? albumFolders)
    {
        var sameTitle = await _musicRepository.GetAlbumsByTitleAsync(artistId, title);
        if (sameTitle.Count == 0) return null;

        var exact = sameTitle.FirstOrDefault(a => a.Title == title) ?? sameTitle[0];
        if (albumFolders is not { Count: > 0 }) return exact;

        var files = await _musicRepository.GetAlbumFilePathsAsync(sameTitle.Select(a => a.Id).ToList());
        var holder = files.FirstOrDefault(f => albumFolders.Contains(MusicAlbumFolders.AlbumFolder(f.FilePath), StringComparer.Ordinal));
        if (holder.FilePath != null) return sameTitle.First(a => a.Id == holder.AlbumId);

        var stillOnDisk = files.Where(f => File.Exists(f.FilePath)).Select(f => f.AlbumId).ToHashSet();
        return sameTitle.FirstOrDefault(a => !stillOnDisk.Contains(a.Id));
    }

    public async Task<MediaItemHandle> EnsureTrackAsync(LibraryHandle library, AlbumHandle album, string title, int trackNumber, int? discNumber, int? durationSeconds, string? audioCodec, int? sampleRate, int? bitrate, string? contentRating, string? trackArtist = null, string? isrc = null, string? musicBrainzRecordingId = null)
    {
        var libraryId = library.Value;
        var albumId = album.Value;
        var sameNumber = await _musicRepository.GetTracksByAlbumAndNumberAsync(albumId, trackNumber, discNumber);
        var fileIsrc = NormalizeIsrc(isrc);
        var recordingId = NormalizeMusicBrainzId(musicBrainzRecordingId);
        var existing = sameNumber.FirstOrDefault(t => TrackTitles.Same(t.Title, title) || TrackTitles.Same(t.OriginalTitle, title))
            ?? (fileIsrc == null ? null : sameNumber.FirstOrDefault(t => t.Isrc == fileIsrc));
        if (existing != null)
        {
            bool changed = false;
            // The file's own advisory tag describes this file, so it replaces a
            // provider's answer, which only describes a recording it matched.
            if (!existing.IsLocked(nameof(existing.ContentRating))
                && !string.IsNullOrWhiteSpace(contentRating)
                && (existing.ContentRating != contentRating || existing.ContentRatingProvider != null))
            {
                existing.ContentRating = contentRating;
                existing.ContentRatingProvider = null;
                changed = true;
            }
            if (fileIsrc != null && ApplyIsrc(existing, fileIsrc))
            {
                changed = true;
            }
            if (recordingId != null && existing.MusicBrainzRecordingId != recordingId)
            {
                existing.MusicBrainzRecordingId = recordingId;
                changed = true;
            }
            if (string.IsNullOrEmpty(existing.Artist) && !string.IsNullOrWhiteSpace(trackArtist) && !existing.IsLocked(nameof(existing.Artist)))
            {
                existing.Artist = trackArtist;
                changed = true;
            }
            if (changed)
            {
                await _musicRepository.UpdateTrackAsync(existing);
            }
            return new MediaItemHandle(existing.Id);
        }

        var track = new Track
        {
            Title = title,
            SortTitle = title,
            OriginalTitle = title,
            LibraryId = libraryId,
            AlbumId = albumId,
            Artist = trackArtist,
            TrackNumber = trackNumber,
            DiscNumber = discNumber,
            DurationSeconds = durationSeconds,
            AudioCodec = audioCodec,
            SampleRate = sampleRate,
            Bitrate = bitrate,
            ContentRating = contentRating,
            Isrc = NormalizeIsrc(isrc),
            MusicBrainzRecordingId = recordingId
        };
        await _repository.AddMediaItemAsync(track);
        return new MediaItemHandle(track.Id);
    }

    public async Task SetTrackIsrcAsync(Guid trackId, string? isrc)
    {
        var track = await _musicRepository.GetTrackForUpdateAsync(trackId);
        if (track != null && ApplyIsrc(track, NormalizeIsrc(isrc)))
        {
            await _musicRepository.UpdateTrackAsync(track);
        }
    }

    // A different ISRC is a different recording, so whatever a provider said
    // about the old one no longer applies.
    private static bool ApplyIsrc(Track track, string? isrc)
    {
        if (isrc == track.Isrc) return false;

        track.Isrc = isrc;
        track.ContentRatingCheckedAt = null;
        if (track.ContentRatingProvider != null && !track.IsLocked(nameof(track.ContentRating)))
        {
            track.ContentRating = null;
            track.ContentRatingProvider = null;
        }
        return true;
    }

    // Twelve letters and digits. Taggers write it with hyphens or spaces, in
    // either case; anything else in the field is not an ISRC and is dropped
    // rather than stored and sent to a provider.
    internal static string? NormalizeMusicBrainzId(string? id) =>
        Guid.TryParse(id?.Trim(), out var parsed) ? parsed.ToString("D") : null;

    internal static string? NormalizeIsrc(string? isrc)
    {
        if (string.IsNullOrWhiteSpace(isrc)) return null;
        var compact = new string(isrc.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return compact.Length == 12 ? compact : null;
    }

    public Task ReleaseTrackedEntitiesAsync() => _repository.ReleaseTrackedEntitiesAsync();

    // syncEdition is a movie/TV concern: Edition is Director's Cut, IMAX and the
    // like, and the sync loads the item WITH its parts to pick the best one. A
    // track has no edition, so for music that read is pure cost — and it was paid
    // once per track.
    public async Task AddMediaPartAsync(MediaItemHandle item, string filePath, string? resolution, string? edition = null, bool syncEdition = true)
    {
        var fileInfo = new FileInfo(filePath);
        var part = new MediaPart
        {
            FilePath = filePath,
            Resolution = resolution,
            Edition = edition,
            FileSizeBytes = fileInfo.Length,
            MediaItemId = item.Value,
            Container = Path.GetExtension(filePath).TrimStart('.').ToLower()
        };
        await _repository.AddMediaPartAsync(part);
        if (syncEdition) await _repository.SyncItemEditionFromPartsAsync(item.Value);
    }

    public async Task AttachLocalExtraAsync(LibraryHandle library, string? featurePath, string parentTitle, int? parentYear, string filePath, string extraType, string title)
    {
        var movieId = (featurePath == null ? null : await _repository.GetMovieOwningFileAsync(library.Value, featurePath))
            ?? await _repository.GetMovieIdByTitleAndYearAsync(parentTitle, parentYear, library.Value);
        if (movieId == null)
        {
            LogExtraWithoutMovie(filePath, featurePath, parentYear is int year ? $"{parentTitle} ({year})" : parentTitle);
            return;
        }
        await CreateAndAnalyzeExtraAsync(movieId.Value, filePath, extraType, title);
    }

    private void LogExtraWithoutMovie(string filePath, string? featurePath, string film)
    {
        if (featurePath == null)
            _logger.LogInformation("Left the extra {FilePath} out of the library: its folder holds no single film, and no movie is {Film}.", filePath, film);
        else
            _logger.LogInformation("Left the extra {FilePath} out of the library: no movie holds {FeaturePath} beside it, and none is {Film}.", filePath, featurePath, film);
    }

    public async Task AttachTvShowLocalExtraAsync(LibraryHandle library, string showTitle, int? seasonNumber, string filePath, string extraType, string title)
    {
        var showId = await _repository.GetTvShowIdByTitleAndYearAsync(showTitle, null, library.Value);
        if (showId == null) return;
        var seasonId = seasonNumber is int number ? await _repository.GetSeasonIdByNumberAsync(showId.Value, number) : null;
        await CreateAndAnalyzeExtraAsync(seasonId ?? showId.Value, filePath, extraType, title);
    }

    public Task<List<string>> GetTvShowExtraFilePathsAsync(LibraryHandle library) =>
        _repository.GetTvShowExtraFilePathsAsync(library.Value);

    public Task<int> RemoveExtrasWhoseFilesAreGoneAsync(LibraryHandle library) =>
        _repository.RemoveExtrasWhoseFilesAreGoneAsync(library.Value);

    public async Task MoveTvShowExtrasToSeasonsAsync(LibraryHandle library, IReadOnlyDictionary<string, int> seasonByFile)
    {
        if (seasonByFile.Count == 0) return;

        var moved = await _repository.MoveTvShowExtrasToSeasonsAsync(library.Value, seasonByFile);
        if (moved > 0) _logger.LogInformation("Moved {Count} extra(s) from their show to the season whose folder holds them.", moved);
    }

    private async Task CreateAndAnalyzeExtraAsync(Guid parentId, string filePath, string extraType, string title)
    {
        var extra = new MediaExtra
        {
            MediaItemId = parentId,
            Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(filePath) : title,
            ExtraType = Enum.TryParse<MediaExtraType>(extraType, ignoreCase: true, out var parsed) ? parsed : MediaExtraType.Other
        };
        await _repository.AddMediaExtraAsync(extra);

        var analysis = await _analyzerService.AnalyzeFileAsync(filePath);
        var fileInfo = new FileInfo(filePath);

        var part = new MediaPart
        {
            FilePath = filePath,
            MediaExtraId = extra.Id,
            Container = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant(),
            FileSizeBytes = analysis?.FileSizeBytes ?? (fileInfo.Exists ? fileInfo.Length : null),
            OverallBitrate = analysis?.OverallBitrate,
            Duration = analysis?.Duration
        };
        await _repository.AddMediaPartAsync(part);

        if (analysis == null) return;

        var incomingVideo = analysis.VideoTracks.Select(v => new MediaVideoTrack
        { StreamIndex = v.StreamIndex, Codec = v.Codec, Profile = v.Profile, HdrType = v.HdrType, DolbyVisionProfile = v.DolbyVisionProfile, BitDepth = v.BitDepth, Bitrate = v.Bitrate, Width = v.Width, Height = v.Height, FrameRate = v.FrameRate, IsDefault = v.IsDefault }).ToList();

        var incomingAudio = analysis.AudioTracks.Select(a => new MediaAudioTrack
        { StreamIndex = a.StreamIndex, Codec = a.Codec, Language = a.Language, Channels = a.Channels, Title = a.Title, IsDefault = a.IsDefault }).ToList();

        var incomingSubtitles = analysis.SubtitleTracks.Select(s => new MediaSubtitleTrack
        { StreamIndex = s.StreamIndex, Codec = s.Codec, Language = s.Language, Title = s.Title, IsDefault = s.IsDefault, IsForced = s.IsForced, IsHearingImpaired = s.IsHearingImpaired }).ToList();

        await _repository.SyncMediaTracksAsync(part.Id, incomingVideo, incomingAudio, incomingSubtitles);
    }

    private string? SaveArtworkBytes(string kind, string identityKey, byte[] bytes, string? mimeType)
    {
        try
        {
            var ext = ExtensionForMime(mimeType);
            var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(identityKey))).ToLowerInvariant()[..16];
            var fileName = $"music_{kind}_{hash}{ext}";
            var fullPath = Path.Combine(_artworkBasePath, fileName);

            if (!File.Exists(fullPath))
            {
                File.WriteAllBytes(fullPath, bytes);
            }
            return $"{MusicArtworkUrlPrefix}{fileName}";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save embedded artwork for {Key}", identityKey);
            return null;
        }
    }

    private static string ExtensionForMime(string? mime) => mime switch
    {
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        _ => ".jpg"
    };
}
