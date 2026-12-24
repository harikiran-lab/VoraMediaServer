# Client UI patterns (`Vora.Web`)

How the client pages are put together: tab-host pages, the media tile system, the player's shared primitives, remote-control (D-pad) navigation, row hover, and the scroll position kept across Back and Forward. The folder layout, dialogs, and the rules every frontend change follows are in [`docs/frontend-conventions.md`](frontend-conventions.md).

## Tab-host pages and the `embedded` prop

Some client pages are hosted as a tab inside another page rather than living at
their own route. `HomePage` hosts **Home / For You / Collections / Watchlist / Playlists**.

**A discovery result that is already in the library opens the library page.** Discovery, search, calendar and watchlist results carry `mediaItemId` when the server recognised the title as one it holds; `utils/discoveryNavigation.ts` turns that into `/media/{id}` and falls back to the discovery route only when it is absent. Routing to discovery regardless shows a Play-less page for a film the viewer owns, so use the helper rather than building the path at the call site.

**Discover is no longer a tab host.** The Release Calendar was promoted to its own
route and nav destination, which left `DiscoverHubPage` wrapping one tab around one
page, so it is gone and `/discovery` renders `DiscoveryPage` directly. The calendar
lives at `/calendar` with a **`calendar`** nav id — chosen to match what the Android
client already writes, because the nav-prefs blob is shared between them and a
different id would silently fail to round-trip a pin or a reorder.

**For You is recommendations, and they come from your own library**, so it sits
on Home rather than in Discover — Discover is for titles you don't have. The
global endpoint (`/api/recommendations/global`) is the per-library one with a
null library id, so it already spans every library the profile can see; there is
nothing to group or aggregate on top of it. Each library page keeps its own
**For You** tab, which is the same computation narrowed to that library. Both are
gated on `FeatureGate.ForYou`, so the Home tab disappears with the feature rather
than rendering a page whose calls 403.
A row the AI made says so with `isAi: true` rather than in its title (which used
to begin "AI: "). `RecommendationRow` draws a small muted sparkle after the title,
named "Made by AI" for screen readers and never focusable; there is no "AI" text.

A hosted page drops its own `PageHeader` — the tab bar already names it — and
moves any page-level action into a right-aligned row above its content. Sub-tabs,
filters, URL params and data loading are unchanged.

A page that is hosted **and** still has its own route takes an `embedded?: boolean`
prop to switch between the two headers — `PlaylistsPage` and `WatchlistPage` do.
A page that is only ever hosted takes no prop and just renders the hosted form;
`CollectionsPage` has no standalone route, so it has no `embedded` prop and no
unreachable branch. Don't add the prop speculatively.

**An unpinned entry is not in the sidebar at all.** Edit Navigation's pin toggle shows or hides an entry; there is no "More" section holding the hidden ones. `MainLayoutSidebar` draws only the pinned entries, on a phone's drawer as well, and Edit Navigation still lists every entry so a hidden one can be pinned again.

**Collections follows the sidebar.** `MainLayout` hands its sidebar entries to the pages through `SidebarItemsContext` (`layouts/sidebarItems.ts`, `loaded` once the profile's arrangement is in). A library the profile unpinned gets no Collections tab and its collections are never fetched, even from an old `?tab=` link (`isLibraryUnpinned`). The tabs after Global come in the sidebar's order, as the profile arranged it (`inSidebarOrder`); a library the sidebar does not list goes after them, movies before shows, then by name. **Music libraries get no Collections tab**: a collection holds movies and shows (Add to collection is only on their title menu), and music has playlists instead. An old link to a music library's tab opens Global without fetching it. The sidebar's one Music entry, which opens every music library, carries no server name. **Home follows the sidebar too**: Home's smart-list rows and the For You tab leave out the libraries the profile unpinned on this device. Pins are kept per profile and device, so the client names them: both pass `useUnpinnedLibraryIds(serverId)` (the unpinned `library` entries of the server the page reads, sorted, `null` until `loaded`) to their services, which send `?excludeLibraryIds=` (`docs/smart-lists.md`, Libraries a client leaves out). A `SmartListRow` given `null` stays loading (a skeleton for a library row, nothing for the others) and For You shows its skeleton, so no row is fetched twice or flashes a library that is about to go, and the list keeps its identity while the set is the same, so reordering the sidebar asks nothing again. Pinning or unpinning asks again in place, without a reload; each row keeps only the answer to its latest question (the effect's cleanup flag, a `refreshes` count for SignalR and title-menu refreshes). **Continue Watching keeps every library**: what you were watching stays there wherever it lives, so it neither sends the list nor waits for the sidebar. Watchlist, Playlists, Search, Calendar and the library pages are left alone too.

The host owns which tab is active and persists it in `sessionStorage`
(`home_active_tab`, `discover_active_tab`), so returning from a detail page lands
back on the tab you left. Put page-level controls in the `Tabs` `actions` slot
only when they belong to the host itself — Home's Customize button does; a tab's
own actions stay inside that tab.

**The watchlist is not a Discovery feature.** It holds library items as well as
titles that aren't in the library, so it is a Home tab, is shown unconditionally,
and its API lives at `/api/watchlist` rather than under `/api/discovery` — that
group is gated on the Discover feature and would 403 with Discover switched off.
An entry is keyed by its external provider identity whenever one is known, so a
title bookmarked from Discovery and the same title once it lands in the library
are one row; a library item with no external match is keyed by its own id.

**A watchlist or Discover poster says where the title stands against the
libraries, with an icon and nothing else.** The top-right corner box, where an
episode's number goes, holds a play triangle when a Discover title is in a library
(Discover says `inLibrary`) and a clock when it is only requested. The triangle is
not a check: the check is the watched mark, and a title you can play must not look
like one you have already seen. The Watchlist page draws no triangle: its sections
already say "in Library", so an entry with a `mediaItemId` has no icon there, even
when it is also requested, and only a requested title that is in no library gets
the clock. `GET
/api/watchlist` sets `isRequested` for a title that is in no library and has a
request that is pending, approved or processing, looked up by external id and
type like Discovery's `requestStatus`. A denied request doesn't count, a
fulfilled one (`Available`) is in a library, and in a library wins when both are
true (`utils/discoveryLibraryStatus.ts` is the rule for Discover; the Android and
Roku clients apply the same one). Otherwise there is no status icon.

On Discover the same box also holds the watchlist bookmark, to the left of the
status icon, when the title is on the viewer's watchlist; it replaces the pills
("In Library", "Requested") and the bookmark in the tile's top-left corner
(`discoveryBadge`). The Watchlist page never draws the bookmark, since everything
on it is bookmarked. It is `LibraryStatusBadge` on the web (`WatchedBadge.tsx`,
drawn in the same box as the watched check), `MediaPoster.kt` on Android and
`PosterCard.bs` on the Roku. Other screens keep their own bookmark.

**The Watchlist page is grouped, the way a library is by letter.** Up to four
sections, each under a small muted `h2` (the library page's letter header), in
this order: **Movies in Library**, **Shows in Library**, **Movies Not Yet in
Library**, **Shows Not Yet in Library**. A section with nothing in it is not
drawn, and inside one the server's order stays (newest added first). In the
library means the entry has a `mediaItemId`; a show is `type` `TvShow`, in any
case, and anything else counts as a movie. `groupWatchlist`
(`utils/watchlistGroups.ts`) is the one place that decides it, and the Android
and Roku clients use the same order and the same four titles. "Not Yet" rather
than "Upcoming" because a title there may be old and simply in no library; the
clock in its corner marks the ones that are on their way.

**A Watchlist poster reads Title, then Year,** as a movie or a show does on the home
page (`posterCaption`): no "Movie" or "TV Series" line, and no second line when the
year is not known. Each `/api/watchlist` entry carries `releaseDate`. For a title
in a library it is the library item's own date; otherwise it is the date stored
with the entry (`UserWatchlistItems.ReleaseDate`), which Discover sends when it
adds a title, a film's expected date stands in for when none was sent, and what the
Discover provider says fills in an older entry (`WatchlistManager.GetWatchlistAsync`
looks up at most ten such entries per read, for three seconds in all, keeps what it
finds, and does not ask again for fifteen minutes after a miss, so a provider that
is down does not slow every visit). A show's `ExpectedReleaseDate` is its next air
date, so it is never taken for its year. The Android and Roku clients caption the
same way from the same field.

**A finished title leaves the watchlist.** The server takes it off, for that
profile only (`WatchlistManager.RemoveIfFinishedAsync`). A movie goes when its
progress ping crosses 90% (`StreamManager.PingSessionAsync`, the ping that
crosses it and no other) or when someone marks it watched. A show goes when its
last unwatched episode does, by the rule that puts the watched check on the
poster (`TitleWatchState.IsPlayed`: every episode whose file is still there is
watched), so a season or the show marked watched takes it off too, and a show
with episodes left stays. A trailer never finishes the film, and a movie and a
show that share a TMDB id are told apart by type.

**The watchlist holds titles, never their parts.** A season or an episode is not
what someone wants to watch later; its show is. `WatchlistManager` turns a season
or an episode, whichever the client sends as `mediaItemId` to `POST
/api/watchlist/toggle` or `GET /api/watchlist/check`, into its show before it
looks the entry up, so the entry is added, found and removed under the show's
id, TMDB id, title, poster and type (`TvShow`), and the season's or episode's own
title, poster and release date are not kept. The Add to watchlist action stays on
seasons and episodes, and reads as on when the show is on the list. The entries
stored before that were turned into their shows by `ChangesSinceInitial`
(`20261117002611`, `docs/database.md`).

**A watchlist change shows everywhere at once.** Every add or remove sends
`WatchlistUpdated` with the profile id to that profile's devices
(`docs/realtime.md`). `useWatchlistUpdated` drops another profile's event,
and these re-read on it: the Watchlist page and tab, the bookmark on a title's
page and on a Discovery title, and the posters' bookmarks on Discovery and its
View all pages. The device that made the change updates from the toggle's own
answer as well, so it never waits on the hub. Android and the Roku do the same.
A title that finished comes off on every device, since the server sent the event.

## The media tile system

Everything that renders a piece of media as a tile goes through one small set of primitives in `components/Client/Primitives/`. There is exactly one implementation of each — do not hand-roll a card, a rail or a poster grid.

| Primitive | Use |
| --- | --- |
| `MediaCard` | **The** media tile: artwork plus the caption block under it. Home rails, Continue Watching, discover rows, recommendations, library/collection/watchlist/filmography grids, search results, playlists, seasons, collection tiles. |
| `MediaRow` | **The** horizontal rail. `variant="page"` sits on a page canvas and owns its gutter (`--vora-row-gutter`); `variant="section"` sits inside an already-padded block and gets an underlined header. Exports `MediaRowItem` for scroll-snap children. The scroller keeps 0.25rem inside its left, right and top edges (taken back with negative margins, plus `scroll-padding-inline`) so a focused card's outline isn't clipped; a clipping parent with no padding of its own, like the end-of-video column, needs that much room too. |
| `MediaGrid` | The wrapping-grid counterpart to `MediaRow`, on the same card metrics. |
| `PersonCard` | The cast/crew tile. |
| `CastRow` | `MediaRow` + `PersonCard`, with actors sorted ahead of crew. Used by both the media details page and the discovery details page. |
| `VideoCard` | The 16:9 trailer/extra tile. A local extra passes its `thumbnailUrl` as `imageUrl` (`docs/artwork-image-cache.md`). |
| `SectionHeader` | The heading shared by `MediaRow` and `MediaGrid`, so a rail title and a grid title match. |
| `DetailHero` | **The** top block of a detail page — backdrop, poster, title, chips, ratings, credits, actions, overview. Used by the media details page (Movie / TV Show / Season / Episode) and the discovery details page. `HeroChip` renders each hero fact; `HeroCredits` renders the director / genres / studio rows. |

**Captions.** What appears under a tile is decided by `utils/posterCaption.ts`, keyed on the item's `type` — Movie shows year + edition, Episode shows show / episode title / `S1 · E2`, Collection shows an item count, and so on. Pass `item={…}` to `MediaCard` and it captions itself. Only pass `title`/`captionLines` for tiles that aren't library media (a discovery result, a server-scoped search hit). Adding a new media type means adding a case in `posterCaption`, not a bespoke subtitle at the call site.

**Actor pages.** The library actor route and the discovery actor route both
render `ActorProfile`. Credits are split into **On Server** and **Known For** by
whether the title is in the library, *not* by whether a local cast link exists —
a recurring player is often missing from the show-level cast a scan stored, so
splitting on the link stranded owned titles under "Known For" with an "In
library" badge. The library page unions its cast links with any provider credit
the library turns out to hold, so nothing is lost either way.

A person's biography and life dates are filled in by
`TriggerActorMetadataRefreshAsync`, which drains **50 actors per run** (those
with a null `Biography`), so a large library backfills over several scans. Until
a row is filled the page falls back to the provider's copy, which is why the
library actor page fetches discovery details when the Discover feature is on.

**Inherited facts.** A season carries no genres, production companies or cast of
its own — `ProcessTvSeasonsAsync` never writes them — and an episode only has
them when the provider returned episode-level credits. The detail query
(`MediaDetailsQuery`, `docs/database.md`) resolves each of genres, studios,
directors and cast up the tree (own → season → show) so those pages don't render
a blank credits block. `Directors` is a
separate field rather than derived from `Cast`, because an episode often has a
guest cast with no directing credit: deriving would leave the director blank,
and falling the whole cast back would replace the guest actors with the show's.

**Detail pages.** `MediaDetailsPage` serves all four local types — Movie, TV Show, Season, Episode — so they share one hero by construction; `posterShape="still"` and the `S1 E2` title suffix are the only per-type differences. The local media details page and the discovery details page render the same `DetailHero`, so a title looks identical whether it's in the library or not. They differ only in what they pass to `actions`: local items get Play / Watched / more, discovery items get Add to Watchlist and nothing else. Everything a page has data for goes into a slot — `eyebrow`, `chips`, `ratings`, `notice` — and slots a page has no data for are simply omitted. `DetailHero` lays the backdrop *beside* the content and dissolves it at the left and bottom edges via `CinematicBackdrop`'s `mask="edge"`, so the artwork melts into the page instead of ending on a hard line. The backdrop keeps the artwork's 16:9 shape in the top right: 64% of the hero's width from `lg`, narrowing instead of cropping once it would pass 60% of the window height or 40rem (`lg:w-[min(64%,calc(60vh*16/9),calc(40rem*16/9))]`). A spacer in the content's grid cell holds the hero open to exactly that height (`lg:pt-[min(36%,60vh,40rem)]` — percentage padding resolves against the width), and the content centres against it. The 40rem cap keeps a 1440p or ultrawide window from growing the hero to most of the screen; the backdrop is never taller than 640 px. Stretching the box to the text's height instead made it short and wide on big windows, so the image was zoomed and its lower half cropped differently at every size. Poster and text sit side by side only from `lg` (the 16rem sidebar leaves a `md` window too little width for both; stills use a 16rem column until `xl`), and below that they stack under a full-width 16:9 backdrop. When the resolution/audio/subtitle chips sit in the corner (`lg`), the content keeps `lg:pb-16` free under the text so they never land on the overview. On a local title those chips are menus (`HeroChoiceChip`, built by `TrackChoiceChips` from `useTitleTrackChoices`): **Automatic** plus each version or track, a pick remembered for the title on this device. A chip with only one option stays a plain `HeroChip`. The rules are in `docs/track-selection.md`.

**A local trailer plays in place of the backdrop, once.** When the server picks a trailer file for the page (`trailerPick.backdropExtraId`, read by `backdropTrailerId` in `utils/trailerPick.ts`; an older server sends no pick and the title's own first trailer file plays), `MediaDetailsPage` calls `useBackdropTrailer` and hands its `video` to `DetailHero`'s `backdropVideo` and its `controls` to `backdropControls`, outside the phone layout (`useIsPhone`) and never with reduced motion. `CinematicBackdrop` draws the video inside the artwork layer, so the edge masks and parallax are the image's own; the controls, a **Mute trailer** button (`HeroIconButton`, `aria-pressed` while muted), sit at the hero's top right outside the backdrop, which is hidden from screen readers and takes no clicks, and are there only while the trailer shows. Once the hero has been at least half on screen for two seconds (`BACKDROP_TRAILER_START_DELAY_MS`, `BACKDROP_TRAILER_VISIBLE_SHARE`, an `IntersectionObserver`) it asks for a **preview** (`startExtraPreview`: `start-extra` with `preview: true`, the scanned browser capabilities even in Vora Desktop, whose own player is mpv). The server answers 204 when the trailer would need a transcode and the image stays; a preview never ends another stream on the device and is never kept as a play (`docs/streaming.md`). It plays without a loop and starts **with sound** at volume 0; a browser that refuses a video starting by itself with sound (`NotAllowedError`) gets it muted, with the button pressed, and Vora Desktop's Electron allows it. A mute the viewer chooses holds: every later trailer on that browser starts muted, on any page and after a reload, until they unmute one (`trailer_muted` in localStorage, written only by the button, never by a refusal). Once it is actually playing it fades in over `BACKDROP_TRAILER_FADE_IN_MS` (3 s) with the volume rising to full, and `BACKDROP_TRAILER_FADE_OUT_MS` (4 s) before its end it fades back out with the volume falling to 0 by the last frame, then ends its session. It **pauses** while the hero is less than half on screen or the tab is hidden, and carries on when it is back. Once it has played it never plays again on that visit: not after it ends, and not after the player (anything in it, paused or not: `currentMedia`), Play starting (`playStarting`) or the trailer overlay took over (`active`); a later visit plays it again, and Play pressed before it started leaves it to start later. When it ends with focus on the mute button, focus moves to the hero's first button. A failure, or a title with no trailer file, leaves the image. Whether it plays is the profile's per-device setting `autoPlayTrailers` (`docs/client-settings.md`): **Auto-play trailers** in Settings → Playback (`TrailerSection`, not shown in the phone layout) saves it with the rest of that tab, an admin sets it per device or as the server's device default, and the page reads the copy `usePlaybackPrefsSync` keeps (`useAutoPlayTrailers`), following a change at once.

**A season page offers its show's trailers and extras after its own**, as the server sends them (`fromShow`). Its Extras row (`MediaExtrasRow`) lists the season's files and links, then the show's, each of the show's with **From the show** under its name (`VideoCard`'s `caption`). Its backdrop trailer and Play trailer are the server's `trailerPick`, chosen by how far the viewer has got into the show: the show's trailer until they reach the season, then the season's (`buttonTrailer` plays the first option the page has; `docs/trailers-and-extras.md`, Which trailer plays).

**The backdrop trailer plays on between a show and its seasons.** The show page and its season pages are one `MediaDetailsPage` (a new address keeps the page and its hero, and the last page stays up until the next is in). When the next page's trailer is the same file, `useBackdropTrailer`'s effect keeps running and the video goes on where it was, mute choice included; a season with a trailer of its own starts that one instead. `CinematicBackdrop` cross-fades only its image layer (`backdrop-art`) between titles and draws the trailer beside it rather than inside it, so the change of artwork under a playing trailer doesn't show. Playing once holds across them and is kept per trailer (a set of the ones that played, not just the last): a trailer that ended on the show page doesn't start again on a season, nor after another season's trailer played in between.

**The Next episode card** on a show, season or episode page reads `upcomingEpisodesJson`: the provider's upcoming episodes as of the show's last metadata refresh. The server leaves out every episode the library holds before it sends the list (`UpcomingEpisodes.WithoutHeld` in `MediaManager`, ranges included), so a stale entry the library already has never shows, and the card names the first one still to come. It picks the soonest yet to air, else one that aired but isn't in the library ("Aired …"), and is hidden when nothing is left. The TV apps read the same filtered list.

**Season pages follow one episode, as the TV apps do.** The episodes are a row of stills (`EpisodeRail`, built from `MediaRow` + `MediaCard`) above Cast & Crew, and the hero is the **selected** episode's page: its title and `S1 E3`, facts, ratings, overview (clamped to three lines with `overviewLines`, falling back to the season's and then the show's, `TvShowOverview`), its file chips and track picks, and Play / Resume, Start over, Watched and Rate act on it. The hero centres its content, so it is `steady`: the room for the file chips (`lg:pb-16`), the facts row (its age-rating chip) and a ratings row is held while the episode's details load, and the credits stay the season's, or every pick made the page jump. **Everything the hero draws arrives together:** a show or season page is drawn once the title, the episode it plays (its up-next, from `getUpNext`) and a season's pills (the show's seasons) are all in (`ShownPage`). Switching season keeps the old one on screen until then, with the picked pill lit at once from the address. Drawn as each arrived, the season's name stood where the episode's would be, and the lines, buttons and poster moved twice. The page reloads when the player closes, not half a second after every visit. **Cast & Crew** below the episodes is the selected episode's (its own credits, else the season's and the show's, as the detail query resolves them), and the season's until the episode's details load, as on the TV apps. `MediaCard`'s artwork box is `isolate`, so its badges and play button stack inside the card and never above a menu opened from the hero. The selection is `?episode=<id>` in the address (`useSeasonEpisodeSelection`), else the season's up-next episode (the server's pick in the profile's up-next order, below: `FirstEpisodeToPlayAsync`), else the first; its full details load 150 ms after it is picked. A click on a tile selects it, and so do focus and Left / Right, so a keyboard steps along the row like a remote; the round play button on the tile (`MediaCard`'s `onPlay`, shown only while that tile is hovered or the button itself has keyboard focus, never by a media query about the device, which lit every tile's button on computers whose browser reports a touch screen) plays it from where it was left, tracks left to the server as for Up Next. **Not hover:** reaching Play would pass over other tiles and change the hero under the pointer, and touch has none. The hero's menu holds the episode's entries, then the season's under a heading (`menuHeading`): Mark the season watched, Rate the season, its own menu. **Season pills** at the top (`SeasonPills`, in `DetailHero`'s `topContent`) switch season, replacing the address, after a **Show** pill that opens the show; the row is there on every season page once its seasons load, a one-season show's too, as the way back to the show. **The show's own page has the same row** (as on every client), its Show pill lit (`showIsCurrent`) and each season pill opening that season as its tile in the Seasons row does, adding to the history so Back returns to the show. **An episode has no page:** `/media/<episode>` moves to its season with the episode selected, and links go there directly through `mediaPath` (Continue Watching carries `SeasonId`). Search returns no episodes, on the web or Android. Play resolves a season id to the same episode on the server (`ResolvePlayableMediaIdAsync`), and the button says what it will do (`playButtonFor`): **Resume S1 E2 20:50** or **Play S1 E3**, **Play next** on a show. **A one-season show opens on its season:** `/media/<show>` moves to its only season the way an episode's address does (`openOnSeason`, replacing the address so Back skips it), wherever the show was opened from. Its Show pill opens the show's own page with `ShowPageState` (router state, from `utils/mediaPath.ts`), which keeps it there. **Every show page is the same page:** the show's hero over a **Seasons** row, a one-season show's too (a row of one). Episodes are listed only on a season page; a one-season show once listed its season's episodes under the show's hero instead, which looked like a second, season-like show page.

**A profile can pick a list instead of the row** (`UserProfile.EpisodeLayout`, Settings → Account → Playback preferences; the row is the default). `EpisodeList` lays the episodes down the page as they were before the row: a `MediaCard` still, then the number and title, date, length, the profile's rating, the admin's, and three lines of plot. The still's round button plays the episode from where it was left. The title and plot pick it, as a click on a tile does, and scroll back up to the hero; the picked one is highlighted (`aria-current`, the accent fill). `useEpisodeLayout` reads the setting and the page draws neither until it answers, so a list profile never sees the row first; a server too old to know the setting gets the row.

**Where Play starts on a show or season** is the profile's `UpNextOrder`, in the same card. **Where I left off** (the default for a new profile) is the episode played most recently: resumed if part way, or the one after it if it was finished; with nothing played it falls back to in order. **In order** is the first episode not watched to the end, resumed if it is part way; profiles made before 2026-11-08 start on it (the column's `DEFAULT 0`), since the server can't tell a kept default from a choice, and keep it until the viewer changes it. `EpisodeToPlay.PickAsync` decides for the season page's starting selection and the show and season Play (`GetUpNextAsync`, `ResolvePlayableMediaIdAsync`). Continue Watching applies the same rules to every show in one SQL statement (`ContinueWatchingQuery`, `docs/database.md`), and a Postgres test holds it to a pick per show, so they agree. When several episodes share the time they were last played (a season marked watched at once), the latest of them counts as where the show was left. Nothing counts as part way before **30 seconds** (`WatchStateTransition.MinimumResumeSeconds`): an earlier progress ping saves no resume point, so a peek at an episode gives it no Resume button, no Continue Watching tile and not the "left off" spot. The re-watch grace (`RestartGraceSeconds`) is the same 30 s, so a finished episode restarted and stopped before then stays finished.

**Sizing.** Card metrics are tokens in `styles/tokens.css`: `--vora-card-w-sm|md|lg`, `--vora-card-min-w`, `--vora-card-gap`, `--vora-card-title-size`, `--vora-card-caption-size`, `--vora-card-badge-size`, `--vora-person-w`, `--vora-video-w`, `--vora-row-title-size`, `--vora-row-gutter`. The widths are `clamp(rem, vw, rem)` so a tile follows both the root font size and the viewport instead of snapping at breakpoints. Change a token and every rail, grid and detail page moves together. Never size a tile in `px`.

## Library sort

A movie, TV or home video library opens on, in order:

1. **A sort picked on that library's page**, remembered on this device for this profile (`vora_library_sort_<profileId>_<libraryId>`), but only while the profile's default is the one it was picked under. Changing the default in Settings moves every library to it.
2. **The profile's library sort**, from Settings → Account → Library sort order (`UserProfile.LibrarySort` / `LibrarySortDescending`, `GET`/`PUT /api/users/profiles/me/library-sort`). It follows the profile to every device.
3. **The server default**: titles A to Z, home videos newest first (`serverDefaultSort`).

The keys, labels and these rules live in `utils/librarySort.ts`, shared by `LibraryPage` and `LibrarySortSection`. The page shows its skeleton until the profile's sort has loaded, so it never reorders after the posters appear; if the request fails it opens on the server default. The old per-device keys (`vora_library_sort_<libraryId>`, `vora_library_sortdir_<libraryId>`) are still read while the profile is on the server default, and are removed the next time a sort is picked.

## The title menu

Right-clicking a movie, show, season or episode, or holding it on a touch screen, opens the same menu as the title page's "more" button. One set of actions feeds both, so they cannot drift.

- **`useMediaItemActions(media, options)`** (`components/Media/ItemMenu/`) returns the menu's `entries` and the `dialogs` they open (media info, edit metadata, add to playlist / collection, fix match, marker editor), and owns their state. What it offers depends on the title's type and on whether the viewer is an admin. **An admin's maintenance actions sit behind one row**, "Manage movie / show / season / episode…" (`menuSubmenu`): fix match, clear or redo a match, remove metadata, refresh, scan, analyze, thumbnails, markers, delete. `ActionMenuList` swaps that row's entries in under a Back row without closing the menu (Right goes in, Left and Back come out), a list in place rather than a fly-out so a remote moves through it the same way. There is **no Go to season / Go to show**: a tile opens its season, and a season page's Show pill opens the show. A menu holding two titles' entries (a season page's episode, then the season) keeps their keys apart with `withKeyPrefix`, or the season's Manage row opened the episode's. `MediaDetailsPage` draws the rows with `ActionMenuList`; its version, audio and subtitle picks are menus on the hero chips instead.
- **`MediaItemMenuProvider`** wraps `MainLayout`. It is the one host for the menu on posters: it loads the title with `mediaService.getMediaItem`, shows `ActionMenu`, and keeps the dialogs alive after the menu closes.
- **A poster only says which title it is.** `MediaCard` takes `menu={mediaMenuTarget(item, serverId, { onChanged })}`. `mediaMenuTarget` returns nothing for anything that is not a Movie, TvShow, Season or Episode, so tracks, albums, channels and discovery results keep the browser's own menu. Pass `onChanged` (and `onDeleted` if it differs) when the page has a reload to run.
- **The poster menu leads with Mark as watched / unwatched and Add to / Remove from watchlist** (`withWatchActions`, set by the provider). The title page shows those two as buttons beside its menu, so its menu leaves them out. Both places run the same code, `toggleWatched` and `toggleWatchlist` in `ItemMenu/watchActions.ts`: marking a show or a season asks first and says how many episodes it changes, only the ones left to watch (`changedEpisodeCount` in `utils/watchState.ts`: a season by each episode's state, a show by its `unplayedItemCount`, else every episode), as Android and the Roku do. The watchlist is asked about every time the menu loads the title, because it can change on the title page between two openings.
- **`onChanged` matters more now that the menu changes what a tile shows.** Without it, a title marked watched keeps its old tick until the page is left. A page whose list is costly to load again (recommendation rows can cost a model call) takes the title `onChanged` is given and patches that one tile: see `RecommendationRow`.
- **A row that is not a `MediaCard`** (the episode list, playlist rows) uses `<MediaMenuArea target={...}>` in place of its outer `div`, or spreads `useMediaMenuTrigger(target)` itself.
- **Every new place a title is drawn passes a target.** That is the whole cost of supporting the menu there.
- **No delete button on a title's poster.** The menu already has **Delete item** for admins, so library posters don't pass `MediaCard`'s `onDelete`. It stays for tiles with no title menu: playlists and music mixes.
- **`ActionMenu`** (`Primitives/`) opens beside the pointer on a desktop, kept inside the window, and as a sheet from the bottom edge below 48rem. It sits at `z-[150]`: over the header, under modals.
- **A tile with a menu of its own** (a radio station's favourite / hide) passes `MediaCard`'s `onMenu={at => …}` instead, and draws its own menu at that point. Both go through `useMenuTrigger` (`hooks/`), which `useMediaMenuTrigger` wraps, so the gestures below are the same.
- **A collection tile** (`LibraryCollectionGrid`: the Collections tabs, Global included, and a library's Collections tab) is one of those. An admin gets one entry: **Hide from viewers**, or **Show to viewers** for a collection an admin hid (`hiddenReason === 'Hidden'`; one hidden for another reason, such as out of season, still offers Hide). It calls `collectionAdminService.setHidden` (`PUT /collections/{id}/hidden`), marks the tile at once (`withHiddenByAdmin`: a hidden one leaves the grid unless **Show hidden** is on) and fetches the list again for the server's own reason; a refusal is shown with `dialog.alert`. A viewer gets no menu and keeps the browser's own. See `docs/collections.md`, Hidden by an admin.
- **Long press:** 500 ms without moving more than 10 px (`useMenuTrigger`), so scrolling a row never opens it. Lifting that finger still produces a click, so the trigger swallows the next click on the poster, and `ActionMenu` ignores any click that did not start with a press on the menu itself. Without the second, the lift landed on the sheet that had just appeared and closed it, or picked a row.
- Actions go to the server the title is on (`target.serverId`), not the one in the address bar: a search result can belong to another server.

## Video playback: one controller, two engines

`components/Player/usePlaybackController.ts` holds everything the video player decides: markers and per-profile auto-skip (once per marker), commercial skip, the details and Up Next fetches, the Up Next hand-off, version, audio and subtitle picks (remembered per title), subtitle sideloading, scrub thumbnails and what the quality chips say. It drives an engine (`engine/PlaybackEngine.ts`) that only plays:

- `WebVideoEngine` is the `<video>` + `loadHls` code. It never switches tracks inside the file (`selectLocalTracks` is false), so an audio or version change restarts the session as before. It emits one `error` per stream, `beforeFirstFrame` until the `<video>` fired `playing`: from the element's `error` event for a file or Safari's native HLS it plays itself, and from hls.js for a fatal network error with a status (a 410 still means the end), for no answer after one `startLoad()` retry, and for anything hls.js gives up on after its one `recoverMediaError()`.
- `DesktopMpvEngine` forwards to `window.voraDesktop.player` inside Vora Desktop (`docs/clients/desktop/`). In a Direct Play session it switches audio and embedded subtitles, image ones too, inside the file by their `embeddedPosition`; a sidecar subtitle goes to mpv as VTT text.

`PlayerContext` keeps the session: the 10 s pings, close, `changeStreams`, play, pause and seek. In a browser it drives the `<video>` itself, as it always has (music shares that element). An engine that isn't the `<video>` attaches itself as a `PlaybackTransport` (`usePlaybackTransportHost`); from then on those calls go to it and its time and pause events drive the clock.

`GlobalVideoPlayer` is the web chrome over `usePlaybackController(webEngine)`. Its `useStreamRecovery` asks for a stream again when it dies after playing, as the Android and Roku players do: the play and HLS URLs are signed for 4 h (`StreamManager.PlayTokenTtl`), so after a long pause the next request is a 404. A stream that played restarts (`restartStream(position)`, a new session) at the last position seen while it was healthy, at once if it was playing and on the `<video>`'s next `play` if it was paused; at most once a minute (`recoversStream`). Anything else shows "This video couldn't play" or "This video stopped playing" and closes the player. `MainLayout` mounts `DesktopPlaybackHost` in its place when `playsVideoInMpv` (the app, mpv found, **Use the Vora player** on), decided once per session so a setting changed mid-video never swaps players. The host shows a small bar, sends mpv a `PlayerChromeState` (`desktopChromeState.ts`) at most ten times a second and only when it changed, turns the chrome's `ChromeIntent`s into the controller calls the web buttons make (`dismiss-up-next` is the Currently playing tile's `dismissUpNext`, `docs/analysis-and-markers.md` → Player UX), and starts the next episode through `useUpNextAutoPlay`, the hook `UpNextOverlay` uses, so both wait the same 10 seconds after Up next appears (`playerPromptTiming.ts`, `docs/analysis-and-markers.md` → Player UX). When mpv fails it asks whether to carry on in the built-in player, and restarts the session there with the browser profile (`forceBuiltInPlayer`, until the player closes).

## Player shared primitives

`components/Player/Controls/PlayerButtons.tsx` exports `PlayPauseButton`, `SkipButton`, `SkipPromptButton` (Skip Intro / Credits / commercial, which takes focus when it appears: `docs/analysis-and-markers.md` → Player UX), `VolumeControl`, `FullscreenButton`, `MaximizeButton`, `CloseButton`. Both `GlobalVideoPlayer` and `LiveTvPlayer` use these.

The volume lives in `PlayerContext`, not in the media element: `setVolume` keeps the level even when no element exists, and every new element gets it when it appears (a new item, or a new session re-keying the video player's `<video>`). Closing a player unmounts its element, and the next one used to start at the browser's full volume under a slider still showing the old level (issue #141).

`VideoSeekBar` (`Controls/`) is the video seek bar, in the full player and the mini player. It works with a mouse, a pen or a finger (pointer events, `touch-action: none`): press, drag and release, with the fill and the scrub preview (`onPointAt` → `ScrubPreview`) following the pointer and **one seek on release**, because a seek outside what is transcoded restarts the transcode. A cancelled touch keeps the old position. It is a focusable `role="slider"`, and `usePlayerKeyboard` still gives it the arrow keys. The bars were click-only `div`s, so a drag did nothing (issue #160). The music and podcast bar (`NowPlayingSeekBar`) and Live TV's timeshift bar are native range inputs held the same way by `useHeldSeek` (`Controls/`): the bar shows the held place and seeks **once, when the pointer or key is let go** (a change with no pointer or key down, as a screen reader makes, seeks at once). They used to seek on every `input` event, ten times a second in a drag, and their `step` (0.1, and 1 on Live TV) made the browser round the position React gave them; React then saw the value differ on the release's `change` and fired `onChange` again, jumping back to the last reported position (up to 0.3 s in Edge and 1.3 s in Firefox on music, 0.7 s on Live TV). So the step is `any`, and Left/Right on `NowPlayingSeekBar` move by the profile's Skip back / Skip forward (Settings → Playback, `currentPlayerKeySteps`) rather than the browser's 1% of the length; Live TV leaves the arrows to `usePlayerKeyboard`. A press belongs to what was playing when it began (the `mediaKey` both bars take, the item's id): if the next track or episode starts before the release, the press is dropped and nothing seeks, rather than moving the new one to the old place. Firefox sets a range input to the value under the pointer on release and fires `input` and `change` for it, so `useHeldSeek` ignores changes until that release has been handled.

`useAutoHideControls({ isMinimized, isPlaying, keepVisibleWhen })` and `useFullscreen(containerRef)` factor out the auto-hide effect (a mouse move, a click or tap, or a key press shows the controls and starts the wait again, so clicking Skip back / Skip forward over and over keeps them up) and fullscreen toggle. Use them in any future player surface.

`usePlayerKeyboard` (`Controls/`) gives a full-size player its keys: **Space** plays and pauses through the same `togglePlayPause` the button calls, Left and Right skip back and forward through `skipBackward` / `skipForward` by the device's Skip back / Skip forward (10 s and 30 s unless changed, the steps every skip button shows, `usePlayerKeySteps`), and Up and Down change the volume. `GlobalVideoPlayer` and `LiveTvPlayer` use it with plain arrows (Shift with an arrow does the same); Live TV passes `canSeek` only when it can timeshift, so there the arrows only change the volume. The audio screens get it through `NowPlayingShell`'s `playerKeys` with `plainArrows: false`: their plain arrows move focus for a TV remote (below), so only **Shift with an arrow** seeks or changes the volume there, and live radio, which passes no skips, only gets the volume (issue #162). Rules it keeps (pure parts in `utils/playerKeys.ts`, tested on their own): A mouse click on the picture also plays and pauses, with the same indicator (`usePictureClick`, on the video player's controls layer): it counts only when the press starts and ends on the picture itself, not on a control and not at the end of a seek-bar drag, and a tap on a touch screen is left to show and hide the controls.

- It takes the key from the page (`preventDefault`), so the page behind does not scroll. A key with Alt, Ctrl or Meta is left to the browser, and so is Shift+Space (scroll up).
- A focused button, link, checkbox, menu item or text field keeps Space (`spaceBelongsToTarget`): after clicking the play button, Space presses it again rather than toggling twice. A control marked `data-player-space` (the skip prompt, which focuses itself) leaves Space to the player and stops its own Space press. A focused slider, the picture and the page give it to the player. Holding Space toggles once (`event.repeat`).
- A text field, a `<select>` or an editable region keeps its arrows (`isTypingTarget`). A focused slider does not: the volume slider would otherwise move by its own step.
- It stands down while the player is minimised or one of its panels is open, and whenever any `[aria-modal="true"]` element is on the page. A hand-built overlay therefore has to carry `aria-modal`, as `LiveTvRecordModal` does.
- The steps are the viewer's Settings → Playback → Keyboard picks, read from `playback_prefs` on every press (default 10 s and 5%).
- It returns what `PlayerKeyIndicator` shows in the middle of the picture for 0.9 s ("Paused" / "Playing" for Space). Presses in one direction add up while it shows (+30s after three Rights). Its `role="status"` region stays mounted so a screen reader hears each change.

## Remote-control (D-pad) navigation

Browsers move focus on **Tab only** — there is no arrow-key spatial navigation to inherit. A TV remote's D-pad sends `ArrowUp/Down/Left/Right`, so on a screen with no handling the focus ring never moves: it stays on whatever it landed on and every OK press re-activates that one control. That is what made the music player's D-pad appear to "keep pressing play/pause".

`useSpatialNavigation(containerRef, enabled)` (`hooks/useSpatialNavigation.ts`) fixes that for a screen. The geometry lives apart from the DOM wiring in `utils/spatialNavigation.ts` so the interesting cases are testable.

Three rules worth knowing before reusing it:

- **Cross-axis distance is the gap between rects, not between centres.** A full-width seek bar overlaps every transport button below it, so from any of them it reads as directly above rather than far off to one side.
- **Movement is coned: a candidate further off the axis than along it is rejected.** Pressing Right at the end of a row therefore stops rather than leaping diagonally up to a header button. Stopping is the predictable behaviour on a remote.
- **Shift with an arrow is not a D-pad press.** It is left to the player's keys (`usePlayerKeyboard` on the now-playing screens), so it seeks or changes the volume instead of moving focus.
- **Sliders keep the axis they scrub on.** `ownsDirection` lets a focused `input[type=range]` handle Left/Right itself while Up/Down still moves focus off it; text fields keep both axes so caret movement is not stolen.

A screen that opts in must also **give focus somewhere on open** — a D-pad can only move focus that already exists, and a remote cannot click to create it. `NowPlayingFullscreen` focuses play/pause.

The focus ring itself is global: `[data-vora-client] *:focus-visible` in `tokens.css`. A screen rendered outside that scope gets no visible ring, which makes the navigation invisible even when it works.

## Row hover

Clickable list rows (tracks, episodes, table rows) take `vora-row-interactive` from `tokens.css` rather than a Tailwind hover background. It fills the row with the template's accent — `--vora-accent-soft` with an `--vora-accent-soft-hover` border, the same pair the sidebar's selected item and the now-playing queue's current track use — and applies the same fill on `:focus-visible` for D-pad focus. Because both are template tokens, a template change recolours every row hover at once.

Buttons follow the same rule. `vora-icon-button` fills with `--vora-accent-soft` on hover and `:focus-visible`; `vora-pill` is a bordered pill that takes the accent fill and `--vora-accent-soft-hover` border when hovered, focused or `data-active="true"`. The now-playing screens use both, replacing the fixed `rgba(255,255,255,0.06)` pills and `hover:bg-white/5` buttons they had. `vora-button-secondary` takes the same fill and border on hover and `:focus-visible` (it used to only darken its border, so dialogs such as Edit markers looked dead under the pointer), and `vora-button-primary` turns `--vora-accent-hover` on both; neither changes while disabled.

A switch row fills on focus instead of taking the ring. Edit Collection's **Hide from viewers** is one `role="switch"` button holding the label, the help text and the switch, so clicking anywhere on the row flips it; keyboard focus fills the row with `--vora-accent-500`, turns its text `--vora-accent-contrast` and inverts an on switch so its state still reads. It drops the global ring with `focus-visible:outline-none!`: `tokens.css` is imported outside Tailwind's layers, so its `*:focus-visible` outline outranks a plain `outline-none` utility. Nothing is sent until **Save Collection**.

Hover fills in the client are the accent, not a neutral tint. Don't hover a row to `--vora-bg-sunken` (near-black in every dark template, so the row darkens into the page), to `hover:bg-white/5` (invisible on the light theme), or to any fixed colour that a template can't change.

## Scroll position and the card you came from

The client scrolls inside `MainLayout`'s `<main>`, not the window, so the browser never restored a position: Back from a title to a long library landed at the top. `useScrollRestoration` (its callback ref is on `<main>`) remembers where each history entry was left, keyed on `location.key`: the page's scroll, every row's sideways scroll and the tile last focused or clicked. Back from the 3rd title in the 4th row of Home lands on that title, in that row, with the row and the page scrolled as they were, and the same all the way back to Home.

- **What it reads:** every focusable `MediaCard` carries `data-nav-id` (its `navId` prop, else the id its title menu acts on, else its title and first caption line), `PersonCard` and `EpisodeRail` tiles carry one too, and every `MediaRow` scroller carries `data-nav-row` (its `rowKey` prop, else its title when that is plain text). A hand-built tile or row that should be returned to needs the same attributes.
- **Back and Forward** put the page's scroll back once the page is tall enough to reach it, each row's once it is wide enough, and then focus the tile once it is drawn, so a page that reloads behind a skeleton still returns to the same card. The tile is looked for in its own row first (a title can sit in Continue Watching and Recently Added at once); when it has left that row (finished, so no longer in Continue Watching), the card now at its place in the row is focused instead. A wheel, touch, click or key press first leaves the page where the viewer put it; after 8 seconds it goes as far as the page reaches.
- **A new page** starts at the top. The one `<main>` outlives every page, so a title opened from far down a library used to open part-way down. Music's artist, album and other views push history state on the one `/music` path; a push that carries state counts as a new page too.
- **Only the query string changing** (a tab or filter in the URL) keeps the position.

Positions live in memory, so a reload forgets them. Sort and filter come back on their own: the sort as described under Library sort, the filter per library (`vora_library_filter_*`).

## Back in an installed app

A browser tab has a Back button; an installed web app and Vora Desktop's window have none, so the client top bar draws one (`HistoryBackButton`, first in `MainLayoutUserMenu`, before the phone's navigation button). Issue #302.

- **Where it shows:** only where there is no browser around the page (`useIsInstalledApp`): `display-mode: standalone` (the manifest asks for it), iOS's `navigator.standalone`, or `window.voraDesktop` (Vora Desktop). Never in a browser tab, where it would be a second Back button beside the browser's.
- **Where it doesn't:** Home, for the default server (`/`) and a chosen one (`/server/<id>`), which is what `MainLayout` passes as `homePath`. Every other client page has it. The Home tabs (For You, Collections and the rest) are not routes, so they share Home's rule.
- **What it does:** a step back in the history (`navigate(-1)`), so `useScrollRestoration` puts the page back where it was left, the same as the browser's Back (Scroll position, above). A page opened straight from a link has no entry behind it (`location.key === 'default'`), so Back replaces it with Home.
- **Focus:** it fills with `--vora-accent-500` and turns its icon `--vora-accent-contrast`, with no ring, like the other buttons (A switch row fills on focus, above). The `!` modifiers are needed because `tokens.css` sits outside Tailwind's layers.
- **Not covered:** the admin shell (`TopAppBar`) has no Back button; it has the breadcrumb and its own sidebar.
