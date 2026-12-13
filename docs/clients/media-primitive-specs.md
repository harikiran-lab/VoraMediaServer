# Media primitive specs

Specs for the media primitives — `CinematicBackdrop`, `Hero`, `MediaCard`, `DetailHero`, `PersonCard`, `VideoCard`, `MediaRow`. What a primitive is, the full set, the remaining specs, the cross-cutting TV focus rules, and the per-platform notes are in [`docs/clients/primitive-specs.md`](primitive-specs.md).

### CinematicBackdrop

A large background image, masked at the bottom by a gradient to canvas, used behind hero / detail-page header regions.

**Props:**
- `src: string | null` — image URL. When null, the primitive renders a flat canvas-colored region of the same size.
- `intensity: 'hero' | 'detail' | 'ambient'` — controls scrim strength. `hero` is brightest (~70% of artwork visible at top); `detail` is medium (~50%); `ambient` is darkest (~25%, used as a template canvas image).
- `parallax: boolean = false` — on web, scrolls at 0.4× page-scroll until masked off. On native, ignored on TV (no scroll) but honored on phones.
- `transitionKey: string` — when this prop changes, the primitive crossfades from the old `src` to the new one over `motion.durationSlow` (web) / 560ms (native). Use the media item id.

**Behavior:**
- Image renders at full container width, aspect-fill, anchored to top.
- A linear gradient mask fades from `colors.bgCanvas / 0` at the top to `colors.bgCanvas / 1` at the bottom over the lower 40%, regardless of intensity (intensity controls the *upper* scrim).
- On `transitionKey` change: old image fades out as new image fades in; never cuts.
- Respects reduced-motion preferences: crossfade still runs (opacity-only), parallax disabled.

**Motion:** `durationSlow` (560ms) for the crossfade, with the standard `easeOut` curve.

**TV focus:** not focusable — pure decoration.

---

### Hero

Full-bleed featured area used at the top of Home. Composes `CinematicBackdrop` + title + subtitle + primary CTA.

**Props:**
- `mediaItem: MediaItemVM` — the featured item (see `Vora.Application` for the VM shape).
- `onPlay: () => void` — invoked when the play CTA fires.
- `onInfo: () => void | null` — optional secondary CTA ("More Info"). Hidden when null.
- `autoCycleMs: number | null = null` — when set, rotates through a parent-supplied list (see below). When null, static.

**Behavior:**
- Renders `CinematicBackdrop` with `intensity="hero"` and `src` from `mediaItem.heroBackdropUrl`.
- Title typography from `typography.fontSans`, hero scale (48/56 web, scaled equivalents native).
- CTA renders as a primary action button. On TV, this is the **default focus target** when the Home page mounts.
- If `autoCycleMs` is set, the parent re-renders with a different `mediaItem` every N ms; the `CinematicBackdrop`'s `transitionKey` change triggers the crossfade.

**Motion:** Inherits backdrop crossfade. Title text fades in 100ms after the backdrop settles.

**TV focus:** Play CTA is focusable (the default), Info CTA is focusable. D-pad down from the Hero moves focus to the first `MediaRow` below. D-pad up from the first rail returns focus to the Hero's Play CTA.

---

### MediaCard

The single media tile. One primitive covers every aspect ratio rather than a separate card per shape.

**Props:**
- `mediaItem: MediaItemVM` — id, title, type, artwork URL, progress fraction (0–1) for "continue watching", played state, unplayed count.
- `onActivate: () => void` — fire on click (web), tap (phone touch), or D-pad center (TV).
- `onFocusChange: (focused: boolean) => void | null` — optional, fires on focus enter/exit. Web ignores hover-as-focus; native TV uses focus events directly.
- `shape: 'poster' | 'still' | 'square' | 'circle' = 'poster'` — 2:3, 16:9, 1:1, or 1:1 masked to a circle (people, music artists).
- `size: 'sm' | 'md' | 'lg' = 'md'` — width variant. `md` is the default rail size.
- `showCaption: boolean = true` — whether to render the caption block below the artwork.
- `imageFit: 'cover' | 'contain' = 'cover'` — `contain` insets the whole image on the card surface instead of cropping it. Used for channel and station logos.
- `placeholderIcon` — a glyph drawn on the branded placeholder in place of the Vora mark, when the tile has no artwork or it fails to load (the radio glyph on a station without a logo).
- `topLeftBadge` — a status mark inside the artwork's top-left corner (a favourite station's star: an `accent500` disc holding an `accentContrast` star).
- `onMenu: ((at) => void) | null` — a menu of the page's own for a tile that is not a library title (a radio station's favourite / hide), opened by the same gestures as the title menu below.
- `uncachedImage: boolean = false` — load the artwork URL directly instead of through the server's resize cache (`/api/artwork/thumb`), which only fetches from known artwork hosts. Podcast feeds and IPTV playlists point at any host, so their art must load directly.
- `selected: boolean` — the one tile a page has chosen, such as the episode a season page describes: a 2px `accent500` ring and the current state for assistive tech. TV apps show it as focus.
- `onPlay: (() => void) | null` — a round `accent500` play button centred on the artwork, for a tile whose activation selects it. Shown only while that tile is hovered, or while the button itself has keyboard focus (web: `group-hover/card`, `has-[:focus-visible]`); focus on the tile does not show it. Never by a media query about the device: `hover: none`, `any-hover: none` and `not all and (any-hover: hover)` each lit every button on the page on computers with a mouse whose browser reports a touch screen. A tile's keyboard focus ring goes round its picture, not the picture and caption together (`.vora-media-card` / `.vora-media-card-art` in `styles/tokens.css`). On a touch device the tile's tap selects it and the page's own Play plays it; it never also activates the tile.

**Behavior:**
- Artwork renders at the shape's aspect ratio, lazy-loaded, with a low-contrast skeleton placeholder using `misc.skeletonShimmer` while loading, falling back to the branded placeholder if the source is missing or fails.
- The caption block below the artwork is **derived from `mediaItem.type`**, not passed in: a title line plus zero or more muted sub-lines. Movie → year · edition. TV show → year. Season → show / season label / year. Episode → show / episode title / `S1 · E2`; inside its own season's row, episode title / air date. Album → artist / year · album. Collection → item count. Every platform must produce the same lines for the same item; the web implementation lives in `utils/posterCaption.ts` and is the reference. A client that captions TV shows with a season count rather than a year reads `numberOfSeasons`, which is carried by `LibraryItemVM`, `MediaItemVM`, `MediaDetailsVM`, and `CollectionDetailsLibraryItemVM` — so a show reports the same count in a collection as in a library grid. It is the live count of seasons the server holds (non-missing), not `TvShow.NumberOfSeasons`, which is the provider's total for the series. Other list DTOs (`UpNextItemVM`, `PlaylistItemVM`, `WatchlistItemVM`, discovery results) do not carry it.
- If `mediaItem.progress > 0`, a progress bar overlays the bottom of the artwork — height 3px (web/phone) or 4px (TV), color `accent500`, full-width track at `accentSoft`.
- Status affordances render in the artwork's corners: watchlist flag top-left, unplayed count or played check top-right, provider/quality badge bottom-left.
- **Secondary action.** A tile for a movie, show, season or episode opens that title's menu: right-click or the menu key on web, long press (500 ms, cancelled by 10 px of movement) on touch, and the platform's context gesture elsewhere (long press of select on a TV remote). It leads with mark as watched / unwatched and add to / remove from watchlist, which the title page shows as buttons. The rest are the title page's own entries: media info, add to playlist, add to collection, and for admins edit metadata, then one **Manage {movie | show | season | episode}…** row that opens, in the same menu under a Back row, fix match, refresh, scan, analyze, thumbnails, markers and delete. No go to season / show: opening a tile lands on its season, and a season page's first pill, **Show**, opens the show. Marking a show or a season asks first and says how many episodes it covers, and the tile's watched state updates in place afterwards. A long press must not also activate the tile. Tiles for anything else have no menu. Web: `MediaCard`'s `menu` prop, `docs/frontend-client-ui.md` → The title menu.
- **Continue Watching is a row of 16:9 tiles** (`shape: 'still'`, `size: 'lg'` on the web); every other row keeps its own shape. A movie draws its `BackgroundUrl`; an episode draws its own still, `StillUrl` (null for movies), then the show's `BackgroundUrl`. With neither, the poster (`PosterUrl`, the show's for an episode) is fitted inside the tile (`contain`), never cropped. `PosterUrl` and `BackgroundUrl` stay the show's for an episode, as before. An episode's caption is the show, then `S1 E3 · Episode title` on one line (`wideTile` in `utils/posterCaption.ts`). Web: `utils/continueWatchingArt.ts`.
- **One top-right box on every tile**: an episode's box holds its number (`E1`, `E1-E2`) with the accent check to its left once watched; any other watched tile gets the same box holding just the check. Never a circle. A show or season with episodes left shows their count in the same box shape on `accent-500`. A collection an admin sees but viewers do not holds a crossed-out eye and the short reason (`Below minimum`, `Automatic off`, `Out of season`, `Empty`; read aloud as "Hidden · …"). The box is never wider than the tile less its 6-unit margin on each side, so a label too long for one line wraps inside the tile instead of running off it. Web: `WatchedBadge.tsx` (`PosterCorner`, `CornerChip`, `HiddenGlyph`); Android: `MediaPoster.kt`; Roku: `PosterCard.bs`.
- **The box is a share of the tile's width, at every size, on every client.** Its measurements on a tile 128 wide are below; on any other tile, multiply each by *tile width ÷ 128*, smaller tiles included, with no minimum and no maximum (not even for the border or the text). The overlay icons are baked into the artwork and shrink and grow with it, and the overlay editor draws this same box on its canvas by the same rule, so a box held at a fixed size lands somewhere else on every tile it wasn't sized for. The TV apps once kept it at full size on their 104dp posters, which drew it nearly twice as large as the editor showed, over the overlays. It is measured on a 128-wide tile, not the web's 192px card, because a share of 192 put an episode's number at about 5dp on that poster, too small to read from the couch (Vora.Android #69, Vora.Roku #60). So it is 1.5× these on the web's 192px card, and the editor's **Card** (192px) and **Small** (104px) previews show it at 192/128 and 104/128 of them. **A landscape tile (a 16:9 still: an episode) draws it at ¾ of that**, tile width × 0.75 ÷ 128, because a still is barely half as tall as it is wide and the full box stood taller than the badges baked into it; posters and square tiles use the full rule. On the TV apps' 140dp episode thumbnails that puts the number at about the size it has on their 104dp posters. The editor's Episode canvas draws it the same way.

  | On a 128-wide tile | Chip (number, or the check alone) | Count |
  | --- | --- | --- |
  | Inset from top and right | 6 | 6 |
  | Text | 10, bold, line height 1.2 | 10, bold, line height 1.2 |
  | Padding (vertical × horizontal) | 2 × 6 with a number, 2 × 4 for the check alone | 2 × 5 |
  | Check | 10 beside a number, 12 alone, 4 before the number | — |
  | Corner radius | 4 | 4 |
  | Border | 1, `border-subtle`, outside the padding | none |
  | Minimum width | — | 18 |
  | Fill | `bg-overlay`, text `text-primary`, check `accent-500` | `accent-500`, text `accent-contrast` |

  The units are web CSS pixels, Android dp and Roku 1080p UI pixels ÷ 2 (128dp = 256 Roku pixels). Text is sized with the box, never by the system font size. Web: every length is `cornerLength(n)` (`posterCornerLength.ts`) = `calc(100cqw * n / 128)`, measured from `PosterCorner`, which is a container the size of the artwork; a landscape tile's (`landscape`, from `MediaCard`'s `shape="still"`) is its right-hand three quarters (`LANDSCAPE_CORNER_SHARE`), so every length comes out at 0.75.

**Sizing:** widths are relative, not fixed pixels. Web reads the `--vora-card-w-*` tokens (`clamp(rem, vw, rem)`); native clients scale the equivalent values by the platform's dynamic-type / display-size setting.

**Motion:**
- On hover (web/phone with cursor): scale to 1.035, `translateY(-2px)`, accent-soft glow (`box-shadow: 0 0 0 2px accentSoft`). Duration `durationMed`, ease `easeOut`.
- On focus (TV): same scale and glow, but the glow is stronger (`0 0 0 3px accent500`). Title typography brightens from `textSecondary` to `textPrimary`. Duration `durationFast`.

**TV focus:** focusable. Activation = D-pad center. Receives focus from `MediaRow`'s sibling navigation (left/right). On focus enter, optionally calls `onFocusChange(true)` so the parent can update a "currently focused" preview elsewhere.

---

### DetailHero

The top block of a detail page. One primitive serves both an in-library title and an external (discovery) title — the difference is the actions, never the layout.

**Props:**
- `backdropSrc`, `posterSrc`, `title` — the artwork and the name.
- `posterShape: 'poster' | 'still' = 'poster'` — episodes use `still`.
- `eyebrow`, `titleSuffix`, `subtitle` — type/year, `S1 E2`, and the show name for a season or episode.
- `chips`, `ratings`, `credits`, `actions`, `notice`, `overview` — slots. A platform omits a slot it has no data for; it never substitutes a different layout. `credits` is the labelled director / genres / studio block.
- `onBack` — the back affordance always reads "Back". A detail page is reachable from several places (Discover, search, the Home watchlist), so a label naming one destination would be wrong from the others.

**Behavior:**
- The backdrop occupies the right of the header (about 64% of its width on wide layouts, full width when the layout stacks) and fades out at its **left and bottom** edges so it dissolves into the page rather than ending on a seam. It keeps the artwork's **16:9 shape** — never stretched to the content's height and cropped — capped at 60% of the screen height and 40rem / 640 pt (where it narrows instead), and the header is at least as tall as the backdrop, with the content centred against it. Web does this with nested masks; native clients use the equivalent gradient mask.
- The poster sits left of the text column at a fixed relative width.
- The title is drawn as the item's logo when it has one. If the logo fails to load, the text title takes its place; a broken-image placeholder never shows.
- `ratings` draws every score as a mark followed by the number. Vora's own scores (the viewer's rating, and the server admin's for a viewer who isn't the admin) use the Vora V mark, laid out exactly like the third-party ones (IMDb, TMDB, Rotten Tomatoes). Stars appear only where a rating is entered, never where one is displayed.
- `actions` is the only slot that differs by source: an in-library item gets Play / Start over / Add to watchlist / Rate / Play trailer / Mark watched / overflow (Media info lives in the overflow; on the web the version, audio and subtitle picks are menus on the hero's chips, on the TV apps a Quality & tracks panel); a discovery item gets Add to Watchlist alone. Playback controls must never appear for an item that isn't in the library, but **Add to watchlist appears on both** — the watchlist spans owned and unowned titles.

**TV focus:** the first action is the default focus target for the page. D-pad down leaves the hero for the first `MediaRow` below.

---

### PersonCard

Cast/crew tile: 4:5 portrait artwork, name, credited role, character name. Same focus and motion rules as `MediaCard`. `CastRow` composes it inside a `MediaRow`, sorting actors ahead of crew while preserving billing order within each group.

---

### VideoCard

16:9 trailer/extra tile with a centered play affordance and an optional uppercase type label in the top-left. Title below, clamped to two lines. Same focus and motion rules as `MediaCard`.

---

### MediaRow

Horizontal-scroll rail of `MediaCard`s. The primary content unit on Home, Discover and Library.

**Props:**
- `title: string` — section title (e.g. "Continue Watching", "New Releases").
- `items: MediaItemVM[]` — the cards to render.
- `cardShape: 'poster' | 'still' | 'square' | 'circle' = 'poster'` — passed through to the child cards.
- `onItemActivate: (item: MediaItemVM) => void` — fired by the child card.
- `onItemFocus: (item: MediaItemVM | null) => void | null` — fired on TV when focus enters / leaves a card. `null` means rail lost focus entirely.
- `peekIndicator: boolean = true` — on web, fades the right edge so users see there's more.

**Behavior:**
- Title above the row. Row scrolls horizontally with snap.
- A focused card's ring is drawn whole on every card, first and last included: the row keeps room inside its clipped edges for it without moving the cards (web: 0.25rem on the left, right and top, taken back with negative margins, with scroll padding to match so snapping keeps it).
- On web: scroll with momentum, optional arrow buttons on the rail edges that paginate by one viewport. Edge gradient fade (right-fade always when overflow exists, left-fade only when scrolled past start).
- On phone (touch): identical to web; snap behavior is platform default.
- On TV: D-pad left/right traverses cards. **The rail does not scroll free-form** — focus drives scroll. When focused card approaches the right edge, the rail scroll-into-views the next card with a smooth scroll animation (`durationMed`).

**Motion:** Scroll-into-view uses `easeOut`, duration `durationMed`.

**TV focus contract:**
- The rail itself is a "focus group" — D-pad down moves focus out of the rail (to the next rail below). D-pad up moves to the previous rail (or to the Hero if this is the first rail under a Hero).
- D-pad left/right within the rail moves between cards. From the leftmost card, D-pad left moves focus *out* of the rail to the left (typically to the sidebar / nav).
- Focus memory: when the rail loses focus and regains it later, the last-focused card is refocused, not the first card. Use a focus restorer per rail keyed by `title`.
