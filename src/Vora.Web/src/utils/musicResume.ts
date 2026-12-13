import type { MusicResumeItemVM, MusicResumeSave } from '../api/Music/musicService';
import type { PlayableMedia } from '../contexts/usePlayer';
import { secureImageUrl } from './secureImageUrl';

export const RESUME_MAX_QUEUE = 300;
export const RESUME_LOOK_BEHIND = 50;

export function resumeWindow(ids: string[], index: number): { ids: string[]; index: number } {
    if (ids.length <= RESUME_MAX_QUEUE) return { ids, index };

    const start = Math.min(Math.max(0, index - RESUME_LOOK_BEHIND), ids.length - RESUME_MAX_QUEUE);
    return { ids: ids.slice(start, start + RESUME_MAX_QUEUE), index: index - start };
}

const isSong = (item: PlayableMedia | undefined): item is PlayableMedia => item?.playbackContextType === 'Music' && !!item.id;

export function musicResumeSnapshot(queue: PlayableMedia[], index: number): MusicResumeSave | null {
    const current = queue[index];
    if (!isSong(current)) return null;

    const songs = queue.filter(isSong);
    const position = songs.indexOf(current);
    if (position < 0) return null;

    const window = resumeWindow(songs.map(song => song.id), position);
    const source = current.musicSource;
    if (source?.type === 'Mood') return { source: 'Mood', sourceName: source.id, trackIds: window.ids, index: window.index };
    return { source: source?.type ?? 'None', sourceId: source?.id, trackIds: window.ids, index: window.index };
}

export function musicResumeKey(save: MusicResumeSave): string {
    const { trackIds } = save;
    return [save.source, save.sourceId ?? save.sourceName ?? '', save.index, Math.round(save.positionSeconds ?? 0), trackIds.length, trackIds[0] ?? '', trackIds[trackIds.length - 1] ?? ''].join('|');
}

// Where in a song a save puts it, to a tenth of a second. A time the element
// could not give (NaN before it loads) is the start of the song.
export function resumePosition(seconds: number): number {
    return Number.isFinite(seconds) && seconds > 0 ? Math.round(seconds * 10) / 10 : 0;
}

// Below this a resumed song simply starts again: a second or two in is not a
// place anyone means to come back to.
export const RESUME_MIN_SECONDS = 3;

export function resumeStart(positionSeconds: number | null | undefined): number | undefined {
    return positionSeconds && positionSeconds >= RESUME_MIN_SECONDS ? positionSeconds : undefined;
}

export type ResumeList = 'Playlist' | 'SmartPlaylist' | 'Artist' | 'Mood';

// A Continue Listening point that came from a playlist, smart playlist, artist
// or mood the profile can open, which its tile opens rather than plays. A
// mood is opened by its name.
export function resumeListOf(item: { source: MusicResumeSave['source']; sourceId?: string | null; sourceName?: string | null }): { kind: ResumeList; id: string } | null {
    if (item.source === 'Mood') return item.sourceName ? { kind: 'Mood', id: item.sourceName } : null;
    if ((item.source === 'Playlist' || item.source === 'SmartPlaylist' || item.source === 'Artist') && item.sourceId) return { kind: item.source, id: item.sourceId };
    return null;
}

const clock = (seconds: number) => `${Math.floor(seconds / 60)}:${Math.floor(seconds % 60).toString().padStart(2, '0')}`;

export function resumeHereText(positionSeconds: number): string {
    const start = resumeStart(positionSeconds);
    return start ? `Resume from ${clock(start)}` : 'You stopped here';
}

export function resumeButtonText(point: { trackTitle: string; positionSeconds: number }): string {
    const start = resumeStart(point.positionSeconds);
    return start ? `Resume ${point.trackTitle} · ${clock(start)}` : `Resume ${point.trackTitle}`;
}

export type ListPlayState = 'pause' | 'unpause' | 'resume' | 'play';

export function listPlayState(fromSource: boolean, isPlaying: boolean, hasResumePoint: boolean): ListPlayState {
    if (fromSource) return isPlaying ? 'pause' : 'unpause';
    return hasResumePoint ? 'resume' : 'play';
}

export interface ResumeTileArt {
    imageUrl?: string;
    uncachedImage: boolean;
    progressPercent?: number;
}

// What a Continue Listening tile draws: a podcast episode its own art (often
// another site's plain-HTTP address, so through the server) with how far in it
// is; anything else its cover.
export function resumeTileArt(item: Pick<MusicResumeItemVM, 'artworkUrl' | 'podcastEpisode'>): ResumeTileArt {
    const episode = item.podcastEpisode;
    if (!episode) return { imageUrl: item.artworkUrl ?? undefined, uncachedImage: false };
    const progressPercent = episode.durationSeconds && episode.durationSeconds > 0
        ? Math.min(100, (episode.positionSeconds / episode.durationSeconds) * 100)
        : undefined;
    return {
        imageUrl: secureImageUrl(episode.artworkUrl || episode.showArtworkUrl, 'poster'),
        uncachedImage: true,
        progressPercent,
    };
}

export function resumeTileKey(item: Pick<MusicResumeItemVM, 'kind' | 'id' | 'source' | 'sourceId'>): string {
    return item.kind === 'PodcastEpisode' ? `podcast-${item.id}` : `${item.source}-${item.sourceId ?? item.id}`;
}
