Every movie and TV scan starts by doing the same for the whole library (`RemoveExtrasWhoseFilesAreGoneAsync`, from `CleanupLegacyExtrasAsync`), so an extra the watcher missed goes too, including one left behind when its title's folder was renamed (`Fargo Season 1 to 5` → `Fargo (2014)`, or `It` → `IT`, since Linux paths are case-sensitive while the scan's known-path set is not, so the renamed file was never added again). Nothing is removed under a library folder that is missing or empty, so an offline or unmounted share doesn't wipe a library's extras.# Trailers and extras

A movie, show or season has two kinds of trailer and extra:

- **Linked videos** (`MediaVideo`: `VideoKey`, `Site`, `Type`, `Name`, `IsOfficial`): videos the metadata provider lists, stored as links. Vora keeps YouTube links only, and a client plays them in YouTube's own player.
- **Local extras** (`MediaExtra` with its `MediaPart`): video files in the library, found by the scanner and streamed like any other video.

`GET /api/media/{id}` returns an item's own `videos` and `extras`. A season's page also lists its show's after its own, each marked `fromShow`, and every page carries a `trailerPick`: which trailer plays behind the hero and from Play trailer (see Which trailer plays).

## Vora never downloads trailers

Vora does not fetch video files from YouTube or any other site. Saving a YouTube video breaks YouTube's terms of service, and the trailer belongs to its studio. A linked video stays a link, and a file in the library is one the server's owner put there.

Don't add a downloader (yt-dlp or the like), a "save this trailer to the library" action, or a plugin that does either. The only legal way to get trailer files would be a licensed trailer feed, and Vora has none. To have trailers that play on every client, Roku included, the owner puts the files in the library themselves (see Local extras).

## Linked videos

### Movies and shows

These come with the title's own metadata answer (`MetadataResult.Videos`). TMDb asks with `append_to_response=videos`, and `TmdbMetadataProvider.MapVideos` keeps YouTube results only. `MetadataMappingService.ApplyTextMetadataAsync` hands them to `ApplyVideosAsync`.

### Seasons

TMDb lists a season's own trailers on `tv/{id}/season/{n}`. That is the same request the episode batch already makes for the season's episodes, so asking for its videos costs nothing extra:

- `TmdbMetadataProvider.SeasonAsync` fetches the season with `append_to_response=credits,videos` and caches it by show and season number (`TmdbSeason`: poster, overview, episodes, videos). The provider is transient, so the cache lasts for one scope, which is one show's refresh.
- `FetchSeasonEpisodesAsync`, `FetchEpisodeMetadataAsync`, `FetchSeasonMetadataAsync` and `FetchSeasonVideosAsync` all read that one document. `FetchSeasonMetadataAsync` carries the videos too, so refreshing a season on its own keeps them.
- `IMetadataProvider.FetchSeasonVideosAsync` defaults to null. TVDB doesn't implement it, so a TVDB library's seasons get no linked trailers. TMDb is not used as a fallback there, because TVDB and TMDb can number seasons differently (anime most of all) and a fallback would attach the wrong season's trailer.

**When they're fetched.** During a show's metadata refresh (`MetadataManager.RefreshItemMetadataAsync`), after the show's text is saved, `RefreshSeasonVideosAsync` asks for:

- every season never refreshed before (`LastMetadataRefresh == null`, so a new season on a routine scan), and
- every season on a forced refresh.

Seasons in Media Trash (`MissingSince`) are skipped. The list is taken **before** `ProcessTvSeasonsAsync` stamps the seasons, or no season would ever count as new. A season that fails is logged and the others go on.

Existing servers fill their seasons with **Refresh Metadata (replace all)** on a TV library, or **Refresh** from a show's title menu.

`MetadataFetchService.GetSeasonVideosAsync` picks the library's metadata provider and gives it the show's TVDB id (TVDB libraries) or TMDb id. It returns null for a title kept local (`StaysLocal`: home video libraries, and titles with the `"Unmatched"` lock) and for a show without the id.

### Applying them

`MetadataMappingService.ApplyVideosAsync(item, videos)` is the one place a list of linked videos becomes rows, for titles and seasons alike:

- the library's `FindExtras` off: nothing is stored;
- `OnlyShowTrailers` on: only videos whose `Type` is `Trailer`;
- trailers first, then official ones;
- matched by `VideoKey`: new keys are added, known ones updated, and keys the provider no longer lists are removed. A taken-down trailer disappears on the next refresh that asks.

It doesn't save. The caller does (`RefreshSeasonVideosAsync` saves after each season).

`GET /api/media/{id}` lists them in the same order: trailers first, official ones first within each group, then by name (`MediaDetailsQuery`).

### Changing a library's extras settings

A refresh skips a title it has already refreshed, so the library's settings take effect on save rather than waiting for one:

- **Fewer videos wanted** (`Only show trailers` on, or `Find extras` off): `LibraryManager.UpdateLibraryAsync` clears the linked videos the library's settings now leave out, in one delete (`ILibraryRepository.RemoveUnwantedLinkedVideosAsync`: every one with `Find extras` off, only those whose `Type` isn't `Trailer` with `Only show trailers` on), and tells the clients the library changed. It runs on every save that leaves anything out, so saving the library again clears what an older version left. Local extras are files the owner put in the library: they are never touched, by either setting.
- **More videos wanted** (`Only show trailers` off, or `Find extras` on): it queues **Fetch Trailers and Extras** for a movie or TV library (`ITaskQueueManager.QueueRefreshLibraryVideos`). The task asks again about each of the library's movies, shows and seasons outside Media Trash (`IMetadataManager.TriggerLibraryVideosRefreshAsync`), one request each: TMDb's `movie/{id}/videos` or `tv/{id}/videos` (`IMetadataProvider.FetchVideosAsync`, null by default, so a TVDB library's titles keep what they have), and the season document for a season. It sends the answers through `ApplyVideosAsync` as a refresh would. `MetadataFetchService.GetVideosAsync` asks nothing for a title kept local, a title without a TMDb id, or while the metadata plugin is switched off on the Plugins page; nothing asked, nothing changes. In a library that prefers local metadata, the title's NFO trailers stay first, as in a refresh (`LocalMetadataMerge.Videos`).

At every start, `RemoveUnwantedLinkedVideosAsync` runs over all the libraries in one delete, so a server that kept the videos its settings leave out (from before this was done on save) is cleared on its first start. After that it finds nothing to remove.

## Local extras

### Which files are extras

`VoraLocalMediaScannerProvider.IsExtraFile` marks a video as an extra when:

- its name ends in a suffix from `ExtraFileSuffixes` (`-trailer`, `-featurette`, `-behindthescenes`, `-deleted`, `-interview`, `-scene`, `-short`, `-clip`, `-other`, `-extra`, …), or is `sample`; or
- its folder is one of `ExtraFolderNames`: `Trailers`, `Extras`, `Featurettes`, `Behind The Scenes`, `Deleted Scenes`, `Interviews`, `Scenes`, `Shorts`, `Clips`, `Samples`, `Other`.

`DetectExtraType` gives the type from the same suffix or folder (`Trailer`, `Featurette`, `BehindTheScenes`, …). The display name comes from `ExtraNames` when the details are read (`docs/movie-file-names.md`, Naming an extra).

### Where an extra attaches

- **Movie**: to the movie that holds the film in its folder, else by the folder's title and year (see A movie extra).
- **TV**: `IngestTvExtraAsync` finds the show folder (`GetTvShowFolder`), then `SeasonOfExtra` walks up from the extra to the show folder and takes the first folder `EpisodeFileNames.SeasonOfFolder` reads as a season. `AttachTvShowLocalExtraAsync` puts the extra on that season when the library has it, and otherwise on the show.

| File | Attaches to |
|---|---|
| `Show (2008)/Show-trailer.mkv` | the show |
| `Show (2008)/Extras/Making Of.mkv` | the show |
| `Show (2008)/Season 02/Show S02-trailer.mkv` | season 2 |
| `Show (2008)/Season 02/Trailers/Season Two.mkv` | season 2 |
| `Show (2008)/Season 3/Featurettes/Cast.mkv` | season 3 |
| `Show (2008)/Specials/Trailers/Teaser.mkv` | season 0 (Specials) |
| `Show (2008)/Season 09/Teaser-trailer.mkv`, no season 9 in the library | the show |

A scan ingests a folder's episodes before its extras, so a season that is new in the same scan already exists by the time its extras attach.

### A movie extra

`IngestMovieExtraAsync` takes the extra's movie folder (`GetMovieRootFolder`: its own folder, or the one above a `Trailers`, `Extras`, … folder) and that folder's film (`FeatureIn`: its non-extra video, and only when the folder holds one film, `LocalMediaAssets.HoldsOneFilm`). `AttachLocalExtraAsync` then puts the extra on:

1. **The movie that holds that film.** `MediaRepository.GetMovieOwningFileAsync` finds the movie in the same library whose part is that file, never an episode or a show. The movie's stored year doesn't count: `Would You Rather (2012)/Would You Rather (2012)-trailer.mp4` joins the film beside it although TMDb dates the movie 2013. This works whether or not the library reads NFO files.
2. **Otherwise the folder's title and year** (`GetMovieIdByTitleAndYearAsync`; the NFO's title and year when the library reads them). A folder of several films always takes this path, so an extra there is never handed to one of them by guess.

An extra no movie takes is left out and logged at Information (`Left the extra … out of the library`). Before this, a movie whose stored year differed from its folder's never got its local extras, and the folder watcher, finding the file never ingested, queued it again on every start.

| File | Attaches to |
|---|---|
| `Heat (1995)/Heat (1995)-trailer.mkv` | the movie holding `Heat (1995)/Heat (1995).mkv`, whatever its year |
| `Heat (1995)/Trailers/Teaser.mkv` | the same |
| `Heat (1995)/Trailers/Teaser.mkv`, the film not in the library | the movie Heat from 1995, if there is one |
| `Michael Mann/Heat (1995)-trailer.mkv` beside `Heat (1995).mkv` and `Collateral (2004).mkv` | a movie called Michael Mann, so in practice none |

Films go before extras on every movie scan: `ProcessMovieDirectoriesAsync` ingests them first, a library scan's unit (`DiscoverMovieScanUnitsAsync`) keeps a movie folder and its extras folders together, and `ScanMovieUnitAsync` adds a unit's films before its extras. A film new in the same scan already holds its file when its extras look for it.

### Moving extras an older scan put on the show

Before this, every TV extra went on the show, season folders included. At the start of every TV scan (the folder scan `ProcessTvDirectoriesAsync` and the library workflow's `DiscoverTvScanUnitsAsync`, after the episode-range repair), `MoveSeasonFolderExtrasToTheirSeasonsAsync` moves them:

- `GetTvShowExtraFilePathsAsync` lists the files of every extra attached to a show in the library;
- `SeasonOfExtra` finds the ones that sit inside a season folder;
- `MediaRepository.MoveTvShowExtrasToSeasonsAsync` points each one at that season of the same show. A season in Media Trash is used only when the show has no present season with that number, and an extra whose season isn't in the library stays on the show.

A file is moved once: after the move it is no longer a show extra, and a scan with nothing to move makes no database write.

### An extra whose file is gone

Deleting or renaming an extra's file removes the extra. The folder watcher's delete (and a media server webhook's) goes through `MarkMediaMissingByFilePathAsync`, which drops an extra's part with that path and the extra once it has no part left; extras are never kept in Media Trash. Every movie and TV scan starts by doing the same for the whole library (`RemoveExtrasWhoseFilesAreGoneAsync`, from `CleanupLegacyExtrasAsync`), so an extra the watcher missed goes too. A part whose folder can't be listed is left alone, so an offline share doesn't wipe a library's extras.

Before this, a renamed trailer or title folder stayed in the database beside the extra for its new name. The page then listed it twice and the backdrop and Play trailer picked the old row first, whose file no longer exists, so `/api/streaming/play` answered 404 ("file path null" in the log) and no trailer played.

## Order: local files first

A file in the library always comes before a link. Every client follows the same rules:

- **The server's order.** `GET /api/media/{id}` sends local extras in the enum's order: `Trailer`, `Featurette`, `BehindTheScenes`, `DeletedScene`, `Interview`, `Scene`, `Short`, `Clip`, `Sample`, `Other`, then by title. The order comes from `MediaExtraType` (`MediaDetailsQuery.ExtraTypeOrder`, `array_position`), never from the stored text. `ExtraType` is stored as a string, so sorting the column itself put `Trailer` last. Linked videos come trailers first.
- **The Extras row.** Local extras, then linked videos.
- **The Play trailer button** beside Play. On a movie or a show it plays the first local `Trailer` extra, and only without one opens a linked video: the first trailer, else the first video. A season page follows `trailerPick.button` (below). It is hidden when there is nothing to play, and it shows for a local trailer alone.

| Client | Extras row | Play trailer |
|---|---|---|
| Web and Desktop | `MediaExtrasRow` | `MediaDetailsPage` (`usePlayLocalExtra`, shared with the row) |
| Android (TV and phone) | `buildExtraRow` | `localTrailerExtra()` before `linkedYouTubeTrailer()` |
| Apple TV | `extraEntries` | `trailerAction` |
| iPhone and iPad | `MediaExtraEntry.entries` | `trailerAction` |
| Roku | local extras only | local trailer only |

## Which trailer plays

A season's own trailer can give away the seasons before it, so what a season page plays depends on how far the viewer has got into the show. **The server decides** (`TrailerPicks.For`, filled by `MediaDetailsQuery`); the apps only show it.

**Reached.** A viewer has reached season N when they watched or started an episode of season N or a later season, or watched the last episode of the season before it (the highest-numbered season below N, above 0; its last episode by number, a double episode by its end). Specials (season 0) are reached by any episode of season 0 or later. Without a profile nothing is reached. Episodes and seasons in Media Trash don't count. The query reads it as `reachedSeason`.

| | Reached | Not reached |
|---|---|---|
| **Behind the hero** (`trailerPick.backdropExtraId`, files only) | the season's file, else the show's | the show's file; with none, season 1's own (it can spoil nothing); otherwise the image |
| **Play trailer** (`trailerPick.button`, in order) | season file, show file, season link, show link | show file, show link, season file, season link |

A movie's or show's pick is its own file, then its own link. A scope's file is its first `Trailer` extra in the row's order; its link is its first linked video of type `Trailer`, else its first video. Each option is an `extraId` or a `videoKey` into the same page's lists, and a client plays the first one it can: Roku skips links.

**The Extras row** on a season page: the season's files, its links, then the show's files and links, each of the show's with a quiet second line under its name, **From the show**. A video the season lists too appears once, as the season's. A show extra's name is read against the show's title (`ExtraNames.Apply`).

**Home** follows the same rule. A row's season or episode tile names the trailer its hover plays through `TitleTrailer.For(profileId, states)` in `LibraryItemVM.ProjectionFor`; Continue Watching (`ContinueWatchingQuery`) keeps the season's trailer, else the show's, since its tiles are where the viewer is.

**Older apps** never read `trailerPick` or `fromShow`: they see the show's items appended and keep their own rules. **Older servers** send neither, so the apps keep theirs (`backdropTrailerId` and `buttonTrailer` in the web's `utils/trailerPick.ts`).

**Playing on.** The backdrop trailer plays once per trailer, not per page: once it has played it isn't started again while the page is open. Going from a show to its season (or back, or between seasons) with the same picked trailer keeps it playing where it was (`docs/frontend-client-ui.md`).

## Clients

- **Web and Desktop**: the details page shows the item's linked videos and local extras in one row (`MediaExtrasRow`, `VideoCard`). A local trailer can play once in place of the hero's backdrop (`useBackdropTrailer`, `docs/frontend-client-ui.md`); a linked video never does.
- **Every client's season page** shows the season's own trailer and extras, and on the TV apps they follow the season picked on the page.
- **A season page lists its show's trailers and extras after its own** on every client, from the server's answer (see Which trailer plays). A one-season show opens straight on its season, so without this a trailer at the top of its show folder was only on the show page behind the Show pill.
- **Roku** can't play YouTube, so on Roku only local trailers and extras play. Local files are the way to give a Roku viewer a trailer.
- **A linked video from YouTube carries YouTube's mark** (its red play button) in the top-right corner of its tile on every client that lists linked videos (web and Desktop `YouTubeMark` in `VideoCard`, Android, Apple TV, iPhone and iPad), so it can be told from a file in the library at a glance. Local extras and other sites get no mark.

## Tests

| What | Where |
|---|---|
| Season videos from the episode batch's one request, YouTube only | `tests/Vora.Application.Tests/Metadata/SeasonEpisodeProviderTests.cs` |
| Which seasons are asked, filtering, removal, titles kept local | `tests/Vora.Application.Tests/Metadata/SeasonBatchedEpisodeRefreshTests.cs` |
| Season of an extra, the repair on both scan paths; a movie extra's film, films before extras in a unit | `tests/Vora.Application.Tests/Scanner/VoraLocalMediaScannerProviderTests.cs` |
| Season first, show when the season is missing; the film's movie first, then title and year | `tests/Vora.Application.Tests/Media/MediaIngestionServiceTests.cs` |
| The movie holding a file, never an episode or another library's | `tests/Vora.Infrastructure.Tests/LocalMediaSourceTests.cs` |
| A movie extra from scan to row against Postgres: any stored year, a folder of several films | `tests/Vora.Infrastructure.Tests/Postgres/PostgresMovieExtraOwnerTests.cs` |
| The move against Postgres | `tests/Vora.Infrastructure.Tests/Postgres/PostgresSeasonFolderExtraTests.cs` |
| Local extras trailers first, by the enum's order | `tests/Vora.Infrastructure.Tests/Postgres/PostgresMediaDetailsTests.cs` |
| The web's Play trailer: local file first, then the link; the server's pick on a season page, and an older server's page | `src/Vora.Web/src/pages/Client/Media/MediaDetailsPage.test.tsx` |
| The pick for each case: reached, not reached, season 1, links, a movie | `tests/Vora.Application.Tests/Media/TrailerPicksTests.cs` |
| A season's lists with the show's, `reachedSeason` from the finale, and the pick against Postgres | `tests/Vora.Infrastructure.Tests/Postgres/PostgresMediaDetailsTests.cs` |
| Home tiles by the same rule, with and without a profile | `tests/Vora.Infrastructure.Tests/Postgres/PostgresTitleTrailerTests.cs` |
| The Extras row's order and its From the show line | `src/Vora.Web/src/components/Media/MediaExtrasRow.test.tsx` |
