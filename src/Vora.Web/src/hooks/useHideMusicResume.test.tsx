import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderHook } from '@testing-library/react';
import type { MusicResumeItemVM } from '../api/Music/musicService';

const mocks = vi.hoisted(() => ({ hideResume: vi.fn(), hideEpisode: vi.fn(), confirm: vi.fn(), alert: vi.fn() }));
vi.mock('../api/Music/musicService', () => ({ musicService: { hideResume: mocks.hideResume } }));
vi.mock('../api/Podcasts/podcastService', () => ({ podcastService: { hideFromContinueListening: mocks.hideEpisode } }));
vi.mock('../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: mocks.alert }) }));

import { useHideMusicResume } from './useHideMusicResume';

const item = (overrides: Partial<MusicResumeItemVM> = {}): MusicResumeItemVM => ({
    kind: 'Playlist', id: 'p1', title: 'Road trip', artworkUrls: [], trackCount: 3, playedAt: '2026-11-19T20:00:00Z',
    source: 'Playlist', sourceId: 'p1', trackIndex: 1, ...overrides,
});

describe('hiding a Continue Listening tile', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(m => m.mockReset());
        mocks.confirm.mockResolvedValue(true);
        mocks.hideResume.mockResolvedValue(undefined);
        mocks.hideEpisode.mockResolvedValue(undefined);
    });

    it('clears a queue point by its source', async () => {
        const { result } = renderHook(() => useHideMusicResume('s1'));

        await expect(result.current(item())).resolves.toBe(true);

        expect(mocks.hideResume).toHaveBeenCalledWith('Playlist', 'p1', 's1');
        expect(mocks.hideEpisode).not.toHaveBeenCalled();
    });

    it('takes a podcast episode off on its own server, and leaves its place alone', async () => {
        const { result } = renderHook(() => useHideMusicResume('s1'));
        const episode = {
            id: 'e1', showId: 'sh1', subscriptionId: 'sub1', showTitle: 'Hard Fork', title: 'Episode 1',
            audioUrl: 'https://cdn.test/1.mp3', positionSeconds: 640, isPlayed: false,
        };

        await expect(result.current(item({ kind: 'PodcastEpisode', id: 'e1', title: 'Episode 1', source: 'None', sourceId: null, podcastEpisode: episode }))).resolves.toBe(true);

        expect(mocks.hideEpisode).toHaveBeenCalledWith('e1', 's1');
        expect(mocks.hideResume).not.toHaveBeenCalled();
        expect(mocks.confirm).toHaveBeenCalledWith(expect.objectContaining({ message: expect.stringContaining('until you play it again') }));
    });

    it('does nothing when the person changes their mind', async () => {
        mocks.confirm.mockResolvedValue(false);
        const { result } = renderHook(() => useHideMusicResume('s1'));

        await expect(result.current(item())).resolves.toBe(false);

        expect(mocks.hideResume).not.toHaveBeenCalled();
    });
});
