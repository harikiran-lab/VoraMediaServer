import { useCallback, useEffect, useState } from 'react';
import { musicService, type MusicQueueSource } from '../api/Music/musicService';
import { usePlayer } from '../contexts/usePlayer';
import { useSignalREvent } from './useSignalREvent';

export type ResumableSource = Exclude<MusicQueueSource, 'Album' | 'Mix'>;

export interface MusicResumePoint {
    trackId: string;
    trackTitle: string;
    positionSeconds: number;
}

// Where the profile stopped listening to one playlist, smart playlist, artist
// or mood (a mood by its name), so its page can offer to continue it and mark
// that song. None while the player is playing from it right now: the song
// playing is the place, and it moves on. Paused, it is still offered.
export function useMusicResumePoint(source: ResumableSource, id: string | undefined, serverId?: string): MusicResumePoint | null {
    const [loaded, setLoaded] = useState<{ id: string; point: MusicResumePoint | null } | null>(null);
    const { currentMedia, isPlaying } = usePlayer();

    const reload = useCallback(() => {
        if (!id) return;
        const request = source === 'Mood'
            ? musicService.getResumeQueue(source, undefined, serverId, id)
            : musicService.getResumeQueue(source, id, serverId);
        request
            .then(queue => {
                const track = queue?.tracks[queue.index];
                setLoaded({ id, point: track ? { trackId: track.id, trackTitle: track.title, positionSeconds: queue?.positionSeconds ?? 0 } : null });
            })
            .catch(() => setLoaded({ id, point: null }));
    }, [source, id, serverId]);

    useEffect(() => { reload(); }, [reload]);
    useSignalREvent<string>('MusicResumeUpdated', reload);

    const playingFromHere = isPlaying && currentMedia?.musicSource?.type === source && currentMedia.musicSource.id === id;
    if (!id || playingFromHere || loaded?.id !== id) return null;
    return loaded.point;
}
