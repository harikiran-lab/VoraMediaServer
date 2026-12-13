import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderHook, waitFor } from '@testing-library/react';
import type { PlayableMedia } from '../contexts/usePlayer';

const mocks = vi.hoisted(() => ({ getResumeQueue: vi.fn(), player: { currentMedia: null as PlayableMedia | null, isPlaying: false } }));
vi.mock('../api/Music/musicService', () => ({ musicService: { getResumeQueue: mocks.getResumeQueue } }));
vi.mock('../contexts/usePlayer', () => ({ usePlayer: () => mocks.player }));
vi.mock('./useSignalREvent', () => ({ useSignalREvent: () => { } }));

import { useMusicResumePoint } from './useMusicResumePoint';

const queue = { source: 'Playlist', sourceId: 'p1', index: 1, positionSeconds: 61, tracks: [{ id: 'a', title: 'One' }, { id: 'b', title: 'Two' }] };
const fromHere = (isPlaying: boolean) => {
    mocks.player = { isPlaying, currentMedia: { id: 'b', title: 'Two', streamUrl: '', playbackContextType: 'Music', musicSource: { type: 'Playlist', id: 'p1' } } };
};

describe('where a list was left', () => {
    beforeEach(() => {
        mocks.getResumeQueue.mockReset().mockResolvedValue(queue);
        mocks.player = { currentMedia: null, isPlaying: false };
    });

    it('is the saved song and place', async () => {
        const { result } = renderHook(() => useMusicResumePoint('Playlist', 'p1', 's1'));

        await waitFor(() => expect(result.current).toEqual({ trackId: 'b', trackTitle: 'Two', positionSeconds: 61 }));
        expect(mocks.getResumeQueue).toHaveBeenCalledWith('Playlist', 'p1', 's1');
    });

    it('is still offered while the player is paused on that list', async () => {
        fromHere(false);
        const { result } = renderHook(() => useMusicResumePoint('Playlist', 'p1', 's1'));

        await waitFor(() => expect(result.current?.trackId).toBe('b'));
    });

    it('is not offered while that list is playing', async () => {
        fromHere(true);
        const { result } = renderHook(() => useMusicResumePoint('Playlist', 'p1', 's1'));

        await waitFor(() => expect(mocks.getResumeQueue).toHaveBeenCalled());
        expect(result.current).toBeNull();
    });

    it('asks for a mood by its name', async () => {
        renderHook(() => useMusicResumePoint('Mood', 'Chill', 's1'));

        await waitFor(() => expect(mocks.getResumeQueue).toHaveBeenCalledWith('Mood', undefined, 's1', 'Chill'));
    });
});
