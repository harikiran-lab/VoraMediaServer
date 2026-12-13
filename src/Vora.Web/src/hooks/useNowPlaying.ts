import { useCallback, useRef } from 'react';
import type { MusicSource } from '../api/Music/musicService';
import { usePlayer } from '../contexts/usePlayer';

export interface NowPlaying {
    trackId: string | null;
    isPlaying: boolean;
    fromSource: boolean;
}

export function sameMusicSource(a: MusicSource | undefined, b: MusicSource | undefined): boolean {
    return !!a && !!b && a.type === b.type && a.id === b.id;
}

// The song the player holds, whether it is playing, and whether it came from
// the list this page shows (its playlist, smart playlist, artist or mood).
export function useNowPlaying(source: MusicSource | undefined): NowPlaying {
    const { currentMedia, isPlaying } = usePlayer();
    const trackId = currentMedia?.playbackContextType === 'Music' ? currentMedia.id : null;
    return {
        trackId,
        isPlaying: trackId !== null && isPlaying,
        fromSource: trackId !== null && sameMusicSource(currentMedia?.musicSource, source),
    };
}

const PLAYER_BAR_ALLOWANCE = 0.85;

function isComfortablyVisible(element: HTMLElement): boolean {
    const row = element.getBoundingClientRect();
    const header = element.closest('[data-music-list]')?.querySelector('[data-music-list-header]');
    const top = header ? header.getBoundingClientRect().bottom : 0;
    return row.top >= top && row.bottom <= window.innerHeight * PLAYER_BAR_ALLOWANCE;
}

function prefersReducedMotion(): boolean {
    return typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}

// A ref for the row of the song playing from this list: each time a new song
// starts, its row is brought into view below the page's fixed header, unless
// it is already in view.
export function useScrollToPlaying(nowPlaying: NowPlaying) {
    const scrolledTo = useRef<string | null>(null);
    const { trackId, fromSource } = nowPlaying;
    return useCallback((element: HTMLElement | null) => {
        if (!element || !fromSource || !trackId || scrolledTo.current === trackId) return;
        scrolledTo.current = trackId;
        if (isComfortablyVisible(element)) return;
        element.scrollIntoView({ block: 'center', behavior: prefersReducedMotion() ? 'auto' : 'smooth' });
    }, [trackId, fromSource]);
}
