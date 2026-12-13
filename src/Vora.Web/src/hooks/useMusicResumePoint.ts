import { useCallback, useEffect, useState } from 'react';
import { musicService } from '../api/Music/musicService';
import { usePlayer } from '../contexts/usePlayer';
import { useSignalREvent } from './useSignalREvent';

export interface MusicResumePoint {
    trackId: string;
    positionSeconds: number;
}

// Where the profile stopped listening to one playlist or smart playlist, so its
// page can mark that song and continue it. None while the player is playing
// from that list now: the song playing is the place, and it moves on.
export function useMusicResumePoint(source: 'Playlist' | 'SmartPlaylist', id: string | undefined, serverId?: string): MusicResumePoint | null {
    const [loaded, setLoaded] = useState<{ id: string; point: MusicResumePoint | null } | null>(null);
    const { currentMedia } = usePlayer();

    const reload = useCallback(() => {
        if (!id) return;
        musicService.getResumeQueue(source, id, serverId)
            .then(queue => {
                const track = queue?.tracks[queue.index];
                setLoaded({ id, point: track ? { trackId: track.id, positionSeconds: queue?.positionSeconds ?? 0 } : null });
            })
            .catch(() => setLoaded({ id, point: null }));
    }, [source, id, serverId]);

    useEffect(() => { reload(); }, [reload]);
    useSignalREvent<string>('MusicResumeUpdated', reload);

    const playingFromHere = currentMedia?.musicSource?.type === source && currentMedia.musicSource.id === id;
    if (!id || playingFromHere || loaded?.id !== id) return null;
    return loaded.point;
}
