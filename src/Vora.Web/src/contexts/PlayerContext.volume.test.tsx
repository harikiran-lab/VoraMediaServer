import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest';
import { act, renderHook, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { PlayerProvider } from './PlayerContext';
import { usePlayer, type PlayableMedia } from './usePlayer';

const resolved = () => Promise.resolve(undefined);

vi.mock('../api/Music/musicService', () => ({
    musicService: new Proxy({}, {
        get: (_target, prop) => prop === 'resolveTrackStream'
            ? () => Promise.resolve({ url: 'https://example.test/track.mp3', quality: null })
            : resolved,
    }),
}));

vi.mock('../api/Streaming/streamingService', () => ({
    streamingService: new Proxy({}, { get: () => resolved }),
}));

vi.mock('../hooks/useSignalREvent', () => ({ useSignalREvent: () => { } }));

vi.mock('../dialogs', () => ({
    useDialog: () => ({ alert: resolved, confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));

const wrapper = ({ children }: { children: ReactNode }) => <PlayerProvider>{children}</PlayerProvider>;

const track = (id: string): PlayableMedia => ({ id, title: `Track ${id}`, streamUrl: '', playbackContextType: 'Music' });
const episode = (sessionId: string): PlayableMedia => ({ id: 'episode', title: 'Episode', streamUrl: 'https://example.test/e.m3u8', sessionId });

beforeEach(() => {
    localStorage.clear();
    vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => { });
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(() => Promise.resolve());
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => { });
});

afterEach(() => {
    vi.restoreAllMocks();
});

describe('the player volume', () => {
    it('stays where it was set after the player is closed and something else is played', async () => {
        const { result } = renderHook(() => usePlayer(), { wrapper });
        const first = document.createElement('video');
        result.current.videoRef.current = first;
        act(() => result.current.playQueue([track('1')], 0));
        await waitFor(() => expect(result.current.currentMedia?.id).toBe('1'));

        act(() => result.current.setVolume(0.1));
        expect(first.volume).toBe(0.1);

        await act(() => result.current.closePlayer());
        const next = document.createElement('video');
        result.current.videoRef.current = next;
        act(() => result.current.playQueue([track('2')], 0));

        await waitFor(() => expect(result.current.currentMedia?.id).toBe('2'));
        expect(next.volume).toBe(0.1);
        expect(result.current.volume).toBe(0.1);
    });

    it('carries over to the element a new video session mounts', async () => {
        const { result } = renderHook(() => usePlayer(), { wrapper });
        result.current.videoRef.current = document.createElement('video');
        act(() => result.current.playMedia(episode('a')));
        act(() => result.current.setVolume(0.4));

        const remounted = document.createElement('video');
        result.current.videoRef.current = remounted;
        act(() => result.current.playMedia(episode('b')));

        await waitFor(() => expect(remounted.volume).toBe(0.4));
    });

    it('keeps a level picked while nothing is playing and applies it to the next element', async () => {
        const { result } = renderHook(() => usePlayer(), { wrapper });

        act(() => result.current.setVolume(0.3));
        expect(result.current.volume).toBe(0.3);

        const element = document.createElement('video');
        result.current.videoRef.current = element;
        act(() => result.current.playQueue([track('1')], 0));

        await waitFor(() => expect(element.volume).toBe(0.3));
    });
});

describe('after the page is refreshed', () => {
    it('plays at the volume set before, with shuffle and repeat as they were', async () => {
        const before = renderHook(() => usePlayer(), { wrapper });
        act(() => before.result.current.setVolume(0.2));
        act(() => before.result.current.toggleShuffle());
        act(() => before.result.current.cycleRepeatMode());
        before.unmount();

        const { result } = renderHook(() => usePlayer(), { wrapper });
        expect(result.current.volume).toBe(0.2);
        expect(result.current.isShuffled).toBe(true);
        expect(result.current.repeatMode).toBe('all');

        const element = document.createElement('video');
        result.current.videoRef.current = element;
        act(() => result.current.playQueue([track('1')], 0));
        await waitFor(() => expect(element.volume).toBe(0.2));
    });

    it('starts at full volume with shuffle and repeat off when nothing usable is saved', () => {
        localStorage.setItem('player_volume', 'loud');
        localStorage.setItem('player_repeat', 'twice');
        const { result } = renderHook(() => usePlayer(), { wrapper });

        expect(result.current.volume).toBe(1);
        expect(result.current.isShuffled).toBe(false);
        expect(result.current.repeatMode).toBe('off');
    });
});

describe('shuffle and the queue', () => {
    const songs = Array.from({ length: 30 }, (_, i) => track(String(i)));
    const ids = (queue: PlayableMedia[]) => queue.map(item => item.id);

    it('plays in order when shuffle is turned off in the same click', () => {
        localStorage.setItem('player_shuffle', 'true');
        const { result } = renderHook(() => usePlayer(), { wrapper });

        act(() => {
            result.current.toggleShuffle();
            result.current.playQueue(songs, 0);
        });

        expect(result.current.isShuffled).toBe(false);
        expect(ids(result.current.queue)).toEqual(ids(songs));
    });

    it('shuffles a new queue but keeps the order of one continued from its saved place', () => {
        localStorage.setItem('player_shuffle', 'true');
        const { result } = renderHook(() => usePlayer(), { wrapper });

        act(() => result.current.playQueue(songs, 4));
        expect(result.current.queue[0].id).toBe('4');
        expect(ids(result.current.queue)).not.toEqual(ids(songs));

        act(() => result.current.playQueue(songs, 4, 0));
        expect(ids(result.current.queue)).toEqual(ids(songs));
        expect(result.current.queueIndex).toBe(4);
    });
});
