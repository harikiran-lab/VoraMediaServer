import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderHook } from '@testing-library/react';
import type { ArtistTrackVM, MusicResumeItemVM } from '../api/Music/musicService';

const mocks = vi.hoisted(() => ({ getResumeQueue: vi.fn(), playQueue: vi.fn(), playMedia: vi.fn() }));
vi.mock('../api/Music/musicService', () => ({
    musicService: { getResumeQueue: mocks.getResumeQueue, getTrackStreamUrl: (id: string) => `/stream/${id}` },
}));
vi.mock('../contexts/usePlayer', () => ({ usePlayer: () => ({ playQueue: mocks.playQueue, playMedia: mocks.playMedia }) }));
vi.mock('../utils/serverVault', () => ({ serverVault: { getServer: () => ({ id: 's1', url: 'https://vora.test' }), getActiveServer: () => ({ id: 's1', url: 'https://vora.test' }) } }));

import { useResumeMusic } from './useResumeMusic';

const track = (id: string, title: string): ArtistTrackVM => ({ id, title, artist: 'Artist', trackNumber: 1, albumTitle: 'Album', isLiked: false });

const item = (overrides: Partial<MusicResumeItemVM> = {}): MusicResumeItemVM => ({
    kind: 'Playlist', id: 'p1', title: 'Road trip', artworkUrls: [], trackCount: 3, playedAt: '2026-11-19T20:00:00Z',
    source: 'Playlist', sourceId: 'p1', trackIndex: 1, ...overrides,
});

describe('continuing a queue', () => {
    beforeEach(() => {
        mocks.getResumeQueue.mockReset();
        mocks.playQueue.mockReset();
        mocks.playMedia.mockReset();
    });

    it('plays an unfinished podcast episode on from its place, without asking for a queue', async () => {
        const { result } = renderHook(() => useResumeMusic('s1'));
        const episode = {
            id: 'e1', showId: 'sh1', subscriptionId: 'sub1', showTitle: 'Hard Fork', title: 'Episode 1',
            audioUrl: 'https://cdn.test/1.mp3', durationSeconds: 3600, positionSeconds: 640, isPlayed: false,
        };

        await expect(result.current(item({ kind: 'PodcastEpisode', id: 'e1', source: 'None', sourceId: null, podcastEpisode: episode }))).resolves.toBe(true);

        expect(mocks.getResumeQueue).not.toHaveBeenCalled();
        expect(mocks.playMedia).toHaveBeenCalledWith(expect.objectContaining({ id: 'e1', playbackContextType: 'Podcast', startPosition: 640, streamUrl: 'https://cdn.test/1.mp3' }));
    });

    it('plays the saved queue from the saved song, tagged with where it came from', async () => {
        mocks.getResumeQueue.mockResolvedValue({ source: 'Playlist', sourceId: 'p1', index: 2, tracks: [track('a', 'One'), track('b', 'Two'), track('c', 'Three')] });
        const { result } = renderHook(() => useResumeMusic('s1'));

        await expect(result.current(item())).resolves.toBe(true);

        expect(mocks.getResumeQueue).toHaveBeenCalledWith('Playlist', 'p1', 's1', undefined);
        const [items, index, startPosition] = mocks.playQueue.mock.calls[0];
        expect(index).toBe(2);
        expect(startPosition).toBeUndefined();
        expect(items.map((i: { id: string }) => i.id)).toEqual(['a', 'b', 'c']);
        expect(items[0]).toMatchObject({ playbackContextType: 'Music', musicSource: { type: 'Playlist', id: 'p1' }, streamUrl: '/stream/a', serverId: 's1' });
    });

    it('plays a queue that came from nowhere in particular without a source', async () => {
        mocks.getResumeQueue.mockResolvedValue({ source: 'None', sourceId: null, index: 0, tracks: [track('a', 'One')] });
        const { result } = renderHook(() => useResumeMusic('s1'));

        await result.current(item({ source: 'None', sourceId: null, kind: 'Track', id: 'a' }));

        expect(mocks.getResumeQueue).toHaveBeenCalledWith('None', undefined, 's1', undefined);
        expect(mocks.playQueue.mock.calls[0][0][0].musicSource).toBeUndefined();
    });

    it('keeps an album as the source of the songs it plays', async () => {
        mocks.getResumeQueue.mockResolvedValue({ source: 'Album', sourceId: 'al1', index: 0, tracks: [track('a', 'One')] });
        const { result } = renderHook(() => useResumeMusic('s1'));

        await result.current(item({ source: 'Album', sourceId: 'al1', kind: 'Track', id: 'a' }));

        expect(mocks.playQueue.mock.calls[0][0][0].musicSource).toEqual({ type: 'Album', id: 'al1' });
    });

    it('plays nothing and says so when there is nothing left to play', async () => {
        const { result } = renderHook(() => useResumeMusic('s1'));

        mocks.getResumeQueue.mockResolvedValueOnce(null);
        await expect(result.current(item())).resolves.toBe(false);
        mocks.getResumeQueue.mockResolvedValueOnce({ source: 'Playlist', sourceId: 'p1', index: 0, tracks: [] });
        await expect(result.current(item())).resolves.toBe(false);

        expect(mocks.playQueue).not.toHaveBeenCalled();
    });

    it('starts the saved song where it stopped', async () => {
        mocks.getResumeQueue.mockResolvedValue({ source: 'Playlist', sourceId: 'p1', index: 1, positionSeconds: 128.4, tracks: [track('a', 'One'), track('b', 'Two')] });
        const { result } = renderHook(() => useResumeMusic('s1'));

        await result.current(item());

        expect(mocks.playQueue).toHaveBeenCalledWith(expect.any(Array), 1, 128.4);
    });

    it('starts a song left in its first seconds from the top', async () => {
        mocks.getResumeQueue.mockResolvedValue({ source: 'Playlist', sourceId: 'p1', index: 0, positionSeconds: 2, tracks: [track('a', 'One')] });
        const { result } = renderHook(() => useResumeMusic('s1'));

        await result.current(item());

        expect(mocks.playQueue).toHaveBeenCalledWith(expect.any(Array), 0, undefined);
    });

    it('finds a mood by its name and tags its songs with it', async () => {
        mocks.getResumeQueue.mockResolvedValue({ source: 'Mood', sourceId: 'k1', index: 0, tracks: [track('a', 'One')] });
        const { result } = renderHook(() => useResumeMusic('s1'));

        await result.current({ source: 'Mood', sourceId: 'k1', sourceName: 'Chill' });

        expect(mocks.getResumeQueue).toHaveBeenCalledWith('Mood', 'k1', 's1', 'Chill');
        expect(mocks.playQueue.mock.calls[0][0][0]).toMatchObject({ musicSource: { type: 'Mood', id: 'Chill' } });
    });

    it('tags an artist queue with the artist', async () => {
        mocks.getResumeQueue.mockResolvedValue({ source: 'Artist', sourceId: 'ar1', index: 0, tracks: [track('a', 'One')] });
        const { result } = renderHook(() => useResumeMusic('s1'));

        await result.current({ source: 'Artist', sourceId: 'ar1' });

        expect(mocks.playQueue.mock.calls[0][0][0]).toMatchObject({ musicSource: { type: 'Artist', id: 'ar1' } });
    });
});
