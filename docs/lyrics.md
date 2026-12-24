# Lyrics

How the server finds a song's lyrics for `GET /api/music/tracks/{id}/lyrics`, which every client's now-playing screen asks for. The domain model is in [`music-and-audio.md`](music-and-audio.md).

## Where lyrics come from

`LyricsManager.GetTrackLyricsAsync` (`Vora.Application/Media`) looks in this order and stops at the first source that has words:

1. **A `.lrc` file beside the song** with the same name in any case (`05 - Song.lrc` or `05 - Song.LRC`). It is read by `LocalLyricsReader` (`Vora.Plugins/Providers/Local`).
2. **Lyrics in the song's own tags**: ID3 `USLT`, Vorbis `LYRICS` or MP4 `©lyr`, through TagLib's `Tag.Lyrics`.
3. **The `ILyricsProvider` plugins**: `LrcLibLyricsProvider` first (free, synced), then `GeniusLyricsProvider` (plain, needs a token).

The track is loaded with the caller's `MusicAccessFilter`, so a song the profile can't open has no lyrics.

## Synced or plain

`LyricsText.From` reads both local sources. Text with a `[mm:ss.xx]` line is synced, wherever it was stored, because taggers often put LRC text in the lyrics tag.

- `SyncedLyrics` is the whole text as it was written.
- `PlainLyrics` is the same lines without timestamps (word timings like `<00:01.20>` too) and without header lines such as `[ar:…]` or `[ti:…]`.
- Plain text keeps every line, including section headers like `[Chorus]`.
- Text with no words (empty, or only timestamps and headers) counts as no lyrics.

Local lyrics are credited as "Lyrics via the .lrc file" or "Lyrics via the song's tags" (`LocalLyricsReader.SidecarSource` / `EmbeddedSource`, sent as `providerName`).

## Which artist the providers are asked about

`LyricsArtists.For(trackArtist, albumArtist, isCompilation)` gives the names to try, each once (ignoring case):

- **A compilation** (`Album.IsCompilation`: the compilation tag, or tracks by more than one artist): the song's own artist, then the album artist. LRCLIB and Genius know a song by its performer, never by "Various Artists", so a compilation used to get no lyrics.
- **Any other album**: the album artist, then the song's own artist, which is often the same name or carries a "feat." credit.

Each name is tried against every provider before the next name.

## Nothing is cached

Every request reads the files and asks the providers again. A `.lrc` file added beside a song is used the next time it plays, without a scan. `Track.HasEmbeddedLyrics` and `Track.ExternalLyricsPath` are columns nothing writes or reads.

## Where to look

| Want to change | Start here |
| --- | --- |
| Order of sources, artist names | `Vora.Application/Media/LyricsManager.cs` |
| Reading `.lrc` files and tags, synced detection | `Vora.Plugins/Providers/Local/LocalLyricsReader.cs` |
| LRCLIB request | `Vora.Plugins/Providers/LrcLib/LrcLibLyricsProvider.cs` |
| Tests | `TrackLyricsTests` (real tagged WAV files and `.lrc` files) |
