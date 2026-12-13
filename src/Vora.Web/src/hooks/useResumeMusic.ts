import { useCallback } from 'react';
import { musicService, type MusicResumeTarget, type MusicSource } from '../api/Music/musicService';
import { usePlayer } from '../contexts/usePlayer';
import { artistTrackPlayable, podcastPlayable } from '../utils/playables';
import { resumeStart } from '../utils/musicResume';

// The source a continued queue's songs carry, so what plays next saves to the
// same point: a mood by its name, anything else by its id.
export function resumeMusicSource(target: MusicResumeTarget): MusicSource | undefined {
    if (target.source === 'None') return undefined;
    if (target.source === 'Mood') return target.sourceName ? { type: 'Mood', id: target.sourceName } : undefined;
    return target.sourceId ? { type: target.source, id: target.sourceId } : undefined;
}

// Starts a Continue Listening point: the saved queue, from the saved song and
// the place in it where it stopped, tagged with its source so what plays next
// records it. An unfinished podcast episode plays on from its place. False
// when there was nothing left to play, so the caller can refresh the row.
export function useResumeMusic(serverId?: string) {
    const { playQueue, playMedia } = usePlayer();

    return useCallback(async (target: MusicResumeTarget): Promise<boolean> => {
        if (target.podcastEpisode) {
            playMedia(podcastPlayable(target.podcastEpisode, serverId));
            return true;
        }
        const queue = await musicService.getResumeQueue(target.source, target.sourceId ?? undefined, serverId, target.sourceName ?? undefined);
        if (!queue || queue.tracks.length === 0) return false;

        const source = resumeMusicSource(target);
        playQueue(queue.tracks.map(track => artistTrackPlayable(track, serverId, source)), queue.index, resumeStart(queue.positionSeconds));
        return true;
    }, [serverId, playQueue, playMedia]);
}
