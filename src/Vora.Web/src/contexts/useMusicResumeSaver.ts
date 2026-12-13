import { useCallback, useEffect, useRef } from 'react';
import { musicService, type MusicResumeSave } from '../api/Music/musicService';
import { musicResumeKey, musicResumeSnapshot, resumePosition } from '../utils/musicResume';
import type { PlayableMedia } from './usePlayer';

export const RESUME_SAVE_DELAY_MS = 1000;

interface Args {
    queue: PlayableMedia[];
    queueIndex: number;
    isPlaying: boolean;
    isRadio: boolean;
    readPosition: () => number;
}

interface Pending {
    save: MusicResumeSave;
    serverId?: string;
}

// Saves where a music queue stopped so Continue Listening can pick it up again:
// when the song changes, when playback pauses and when the player is closed,
// not on a timer. A burst of skips is one save a second after the last one,
// and a queue that finishes by itself clears its point instead. A save made on
// the song it was already on carries how far into the song it got; a new song
// starts at 0, because the element may still report the last song's time.
export function useMusicResumeSaver({ queue, queueIndex, isPlaying, isRadio, readPosition }: Args) {
    const pending = useRef<Pending | null>(null);
    const timer = useRef<number | undefined>(undefined);
    const lastSent = useRef<string | null>(null);
    const lastSave = useRef<Pending | null>(null);
    const clearedSong = useRef<string | null>(null);
    const previousSong = useRef<string | null>(null);
    const readPositionRef = useRef(readPosition);
    useEffect(() => { readPositionRef.current = readPosition; }, [readPosition]);

    const sendPending = useCallback((leaving = false) => {
        window.clearTimeout(timer.current);
        timer.current = undefined;
        const next = pending.current;
        pending.current = null;
        if (!next) return;
        lastSave.current = next;

        const key = `${next.serverId ?? ''}|${musicResumeKey(next.save)}`;
        if (key === lastSent.current) return;
        lastSent.current = key;
        if (leaving) musicService.saveResumeWhileLeaving(next.save, next.serverId);
        else void musicService.saveResume(next.save, next.serverId);
    }, []);

    const current = queue[queueIndex];
    const currentSong = current?.playbackContextType === 'Music' ? current.id : null;
    const serverId = current?.serverId;

    useEffect(() => {
        if (isPlaying) clearedSong.current = null;
        const sameSong = currentSong !== null && currentSong === previousSong.current;
        previousSong.current = currentSong;

        const snapshot = isRadio || (clearedSong.current !== null && clearedSong.current === currentSong)
            ? null
            : musicResumeSnapshot(queue, queueIndex);
        if (!snapshot) {
            sendPending();
            lastSave.current = null;
            return;
        }

        const positionSeconds = sameSong ? resumePosition(readPositionRef.current()) : 0;
        pending.current = { save: { ...snapshot, positionSeconds }, serverId };
        window.clearTimeout(timer.current);
        timer.current = window.setTimeout(() => sendPending(), RESUME_SAVE_DELAY_MS);
    }, [queue, queueIndex, isPlaying, isRadio, currentSong, serverId, sendPending]);

    // Sends the last point at the given place in its song straight away: the
    // player is closing, or the page is going, and the element is about to be
    // gone. Nothing is left to send after it, so a later close cannot
    // overwrite the place with 0. As the page goes the save is sent so that it
    // outlives the page, or a reload mid-song would lose the place.
    const flush = useCallback((positionSeconds: number, leaving = false) => {
        const base = pending.current ?? lastSave.current;
        if (!base) return;
        pending.current = { save: { ...base.save, positionSeconds: resumePosition(positionSeconds) }, serverId: base.serverId };
        sendPending(leaving);
        lastSave.current = null;
    }, [sendPending]);

    useEffect(() => {
        const onPageHide = () => flush(readPositionRef.current(), true);
        window.addEventListener('pagehide', onPageHide);
        return () => {
            window.removeEventListener('pagehide', onPageHide);
            sendPending();
        };
    }, [flush, sendPending]);

    const clear = useCallback((media: PlayableMedia) => {
        window.clearTimeout(timer.current);
        timer.current = undefined;
        pending.current = null;
        lastSent.current = null;
        lastSave.current = null;
        clearedSong.current = media.id;
        const source = media.musicSource;
        const save: MusicResumeSave = source?.type === 'Mood'
            ? { source: 'Mood', sourceName: source.id, trackIds: [], index: 0 }
            : { source: source?.type ?? 'None', sourceId: source?.id, trackIds: [], index: 0 };
        void musicService.saveResume(save, media.serverId);
    }, []);

    return { clear, flush };
}
