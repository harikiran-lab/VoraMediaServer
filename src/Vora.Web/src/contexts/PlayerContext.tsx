import { useState, useRef, useEffect, useCallback, useMemo, type ReactNode } from 'react';
import { streamingService } from '../api/Streaming/streamingService';
import { useSignalREvent } from '../hooks/useSignalREvent';
import { musicService, type AudioQualityVM, type MusicSource, type RadioSeed } from '../api/Music/musicService';
import { serverVault } from '../utils/serverVault';
import { audioQualityStore, crossfadeStore, eqPresetStore, EQ_PRESETS } from '../utils/audioQuality';
import { StorageKeys } from '../utils/storageKeys';
import { usesNowPlayingScreen } from '../utils/nowPlayingScreen';
import { songCredits, songCreditsOf, trackSubtitle } from '../utils/trackSubtitle';
import { safeMediaUrl } from '../utils/safeUrl';
import { playQualifies } from '../utils/playQualification';
import { useDialog } from '../dialogs';
import {
    PlayerContext,
    PlayerTimeContext,
    type PlayableMedia,
    type RepeatMode,
    type PlayerContextType,
    type PlayerTimeContextType,
} from './usePlayer';
import { playerPreferences } from '../utils/playerPreferences';
import { PlaybackTransportContext, type PlaybackTransportHost } from './usePlaybackTransport';
import { useMusicResumeSaver } from './useMusicResumeSaver';
import { useMediaSession } from './useMediaSession';
import type { EngineSnapshot, PlaybackTransport } from '../components/Player/engine/PlaybackEngine';

interface PendingPlay {
    trackId: string;
    serverId?: string;
    furthestSeconds: number;
    trackDuration: number;
    completed: boolean;
    source?: MusicSource;
}

export function PlayerProvider({ children }: { children: ReactNode }) {
    const dialog = useDialog();
    const [currentMedia, setCurrentMedia] = useState<PlayableMedia | null>(null);
    const [isPlaying, setIsPlaying] = useState(false);
    const [isMinimized, setIsMinimized] = useState(false);
    const [currentTime, setCurrentTime] = useState(0);
    const [duration, setDuration] = useState(0);
    const [volume, setVolumeState] = useState(playerPreferences.volume);
    const volumeRef = useRef(volume);
    const [sessionId, setSessionId] = useState<string | null>(null);

    const [adminMessage, setAdminMessage] = useState<string | null>(null);
    const videoRef = useRef<HTMLVideoElement>(null);
    const transportRef = useRef<PlaybackTransport | null>(null);

    const readPlayback = useCallback((): EngineSnapshot => {
        const transport = transportRef.current;
        if (transport) return transport.snapshot();
        return {
            position: videoRef.current?.currentTime || 0,
            duration: videoRef.current?.duration || 0,
            paused: videoRef.current?.paused ?? true,
        };
    }, []);

    const attachTransport = useCallback((transport: PlaybackTransport) => {
        transportRef.current = transport;
        const detach = transport.on(event => {
            if (event.type === 'time') {
                setCurrentTime(event.position);
                setDuration(event.duration);
            } else if (event.type === 'paused') {
                setIsPlaying(!event.paused);
            } else if (event.type === 'ended') {
                setIsPlaying(false);
            }
        });
        return () => {
            detach();
            if (transportRef.current === transport) transportRef.current = null;
        };
    }, []);

    const currentMediaRef = useRef<PlayableMedia | null>(null);
    useEffect(() => { currentMediaRef.current = currentMedia; }, [currentMedia]);

    const isPlayingRef = useRef(false);
    useEffect(() => { isPlayingRef.current = isPlaying; }, [isPlaying]);

    const [queue, setQueue] = useState<PlayableMedia[]>([]);
    const [queueIndex, setQueueIndex] = useState(0);
    const queueRef = useRef<PlayableMedia[]>([]);
    const queueIndexRef = useRef(0);
    useEffect(() => { queueRef.current = queue; }, [queue]);
    useEffect(() => { queueIndexRef.current = queueIndex; }, [queueIndex]);

    const [isFullscreen, setIsFullscreen] = useState(false);

    const [isShuffled, setIsShuffled] = useState(playerPreferences.shuffle);
    const isShuffledRef = useRef(isShuffled);
    const [repeatMode, setRepeatMode] = useState<RepeatMode>(playerPreferences.repeatMode);
    const repeatModeRef = useRef<RepeatMode>(repeatMode);
    const linearQueueRef = useRef<PlayableMedia[]>([]);

    // The listen in progress. It is posted when the track ENDS rather than the
    // moment it qualifies, because the old code recorded at the thirty-second
    // mark and then blocked itself from recording again — so every row stored
    // "30 seconds, not completed" no matter how much was really heard, and the
    // depth of a listen was never captured even though the column existed.
    const pendingPlayRef = useRef<PendingPlay | null>(null);

    const flushPendingPlay = useCallback(() => {
        const pending = pendingPlayRef.current;
        pendingPlayRef.current = null;
        if (!pending) return;
        if (!playQualifies(pending.furthestSeconds, pending.trackDuration)) return;

        musicService
            .recordPlay(pending.trackId, Math.floor(pending.furthestSeconds), pending.completed, pending.serverId, pending.source)
            .catch(() => { /* ignore */ });
    }, []);

    const currentServerIdRef = useRef<string | undefined>(undefined);
    useEffect(() => {
        currentServerIdRef.current = currentMedia?.serverId;
    }, [currentMedia?.serverId]);
    // Plain values rather than the object, so the same track queued again from
    // the same place is not a new listen.
    const musicSourceType = currentMedia?.musicSource?.type;
    const musicSourceId = currentMedia?.musicSource?.id;
    useEffect(() => {
        // Runs after currentMedia has already changed, so the pending listen still
        // belongs to the track being left.
        flushPendingPlay();
        if (currentMedia?.playbackContextType === 'Music' && currentMedia.id) {
            pendingPlayRef.current = {
                trackId: currentMedia.id,
                serverId: currentMedia.serverId,
                furthestSeconds: 0,
                trackDuration: 0,
                completed: false,
                source: musicSourceType && musicSourceId ? { type: musicSourceType, id: musicSourceId } : undefined,
            };
            musicService.updateNowPlaying(currentMedia.id, currentMedia.serverId).catch(() => { /* ignore */ });
        }
    }, [currentMedia?.id, currentMedia?.serverId, currentMedia?.playbackContextType, musicSourceType, musicSourceId, flushPendingPlay]);

    // Closing the tab mid-track would otherwise throw the listen away, and a
    // track someone played out and then closed is the strongest signal there is.
    useEffect(() => {
        const onPageHide = () => flushPendingPlay();
        window.addEventListener('pagehide', onPageHide);
        return () => window.removeEventListener('pagehide', onPageHide);
    }, [flushPendingPlay]);

    useEffect(() => {
        if (currentMedia?.playbackContextType !== 'Music' || !currentMedia.id) return;
        if (!isPlaying) return;

        const credits = songCreditsOf({ subtitle: currentMedia.subtitle, artist: currentMedia.artist, album: currentMedia.album });
        const sendBeat = () => {
            const video = videoRef.current;
            musicService.playbackHeartbeat({
                trackId: currentMedia.id,
                trackTitle: currentMedia.title,
                artist: credits.artist || undefined,
                albumTitle: credits.album || undefined,
                albumArtworkUrl: currentMedia.posterUrl,
                durationSeconds: video?.duration && isFinite(video.duration) ? Math.floor(video.duration) : undefined,
                currentTimeSeconds: video?.currentTime
            }, currentMedia.serverId);
        };

        sendBeat();
        const interval = setInterval(sendBeat, 10000);
        return () => clearInterval(interval);
    }, [currentMedia?.id, currentMedia?.serverId, currentMedia?.playbackContextType, currentMedia?.title, currentMedia?.subtitle, currentMedia?.artist, currentMedia?.album, currentMedia?.posterUrl, isPlaying]);

    useEffect(() => {
        return () => {
            if (!localStorage.getItem(StorageKeys.profileToken) && !localStorage.getItem(StorageKeys.accountToken)) return;
            musicService.playbackStop(currentServerIdRef.current).catch(() => { /* ignore */ });
        };
    }, []);

    const [radioSeed, setRadioSeed] = useState<RadioSeed | null>(null);
    const [radioLabel, setRadioLabel] = useState<string | null>(null);
    const radioExtendingRef = useRef(false);

    const readPosition = useCallback(() => readPlayback().position, [readPlayback]);
    const resumeSaver = useMusicResumeSaver({ queue, queueIndex, isPlaying, isRadio: radioSeed !== null, readPosition });
    const flushResume = resumeSaver.flush;
    const clearResumeRef = useRef(resumeSaver.clear);
    useEffect(() => { clearResumeRef.current = resumeSaver.clear; }, [resumeSaver.clear]);

    const preloadAudioRef = useRef<HTMLAudioElement | null>(null);
    const preloadedUrlRef = useRef<string | null>(null);
    const preloadedTrackUrlRef = useRef<{ id: string; url: string; quality: AudioQualityVM | null } | null>(null);

    const audioContextRef = useRef<AudioContext | null>(null);
    const audioSourceRef = useRef<MediaElementAudioSourceNode | null>(null);
    const audioGainRef = useRef<GainNode | null>(null);
    const audioEqNodesRef = useRef<BiquadFilterNode[]>([]);
    const audioAnalyserRef = useRef<AnalyserNode | null>(null);
    const fadingOutRef = useRef(false);

    const applyEqPreset = useCallback((preset: ReturnType<typeof eqPresetStore.get>) => {
        const ctx = audioContextRef.current;
        const source = audioSourceRef.current;
        const gain = audioGainRef.current;
        if (!ctx || !source || !gain) return;
        try { source.disconnect(); } catch { /* ignore */ }
        for (const n of audioEqNodesRef.current) { try { n.disconnect(); } catch { /* ignore */ } }
        audioEqNodesRef.current = [];

        const bands = EQ_PRESETS[preset] ?? [];
        if (bands.length === 0) {
            source.connect(gain);
            return;
        }
        const filters = bands.map(b => {
            const f = ctx.createBiquadFilter();
            f.type = b.type;
            f.frequency.value = b.freq;
            f.gain.value = b.gain;
            f.Q.value = b.q;
            return f;
        });
        let prev: AudioNode = source;
        for (const f of filters) {
            prev.connect(f);
            prev = f;
        }
        prev.connect(gain);
        audioEqNodesRef.current = filters;
    }, []);

    const ensureAudioGraph = useCallback(() => {
        const video = videoRef.current;
        if (!video) return;
        if (audioContextRef.current && audioSourceRef.current?.mediaElement === video) return;
        try {
            let ctx = audioContextRef.current;
            if (!ctx) {
                const Ctx = window.AudioContext ?? (window as Window & { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
                if (!Ctx) return;
                ctx = new Ctx();
                const gain = ctx.createGain();
                gain.gain.value = 1;
                const analyser = ctx.createAnalyser();
                analyser.fftSize = 2048;
                analyser.smoothingTimeConstant = 0.8;
                gain.connect(analyser);
                analyser.connect(ctx.destination);
                audioContextRef.current = ctx;
                audioGainRef.current = gain;
                audioAnalyserRef.current = analyser;
            }
            try { audioSourceRef.current?.disconnect(); } catch { /* ignore */ }
            audioSourceRef.current = ctx.createMediaElementSource(video);
            applyEqPreset(eqPresetStore.get());
        } catch (err) {
            console.warn('AudioContext setup failed', err);
        }
    }, [applyEqPreset]);

    useEffect(() => {
        if (currentMedia?.playbackContextType !== 'Music') return;
        let cancelled = false;
        const attempt = (retry: number) => {
            if (cancelled) return;
            if (!videoRef.current && retry < 20) {
                setTimeout(() => attempt(retry + 1), 100);
                return;
            }
            ensureAudioGraph();
            const ctx = audioContextRef.current;
            if (ctx && ctx.state === 'suspended') {
                ctx.resume().catch(() => { /* ignore */ });
            }
        };
        attempt(0);
        return () => { cancelled = true; };
    }, [currentMedia?.id, currentMedia?.playbackContextType, ensureAudioGraph]);

    useEffect(() => {
        const gain = audioGainRef.current;
        if (!gain || !audioContextRef.current) return;
        if (currentMedia?.playbackContextType !== 'Music') {
            fadingOutRef.current = false;
            try { gain.gain.cancelScheduledValues(audioContextRef.current.currentTime); gain.gain.value = 1; } catch { /* ignore */ }
            return;
        }
        const crossfade = crossfadeStore.get();
        if (crossfade <= 0 || duration <= 0) return;
        const remaining = duration - currentTime;
        const nextItem = queue[queueIndex + 1];
        if (remaining > crossfade || remaining <= 0 || !nextItem) {
            if (!fadingOutRef.current) {
                try { gain.gain.cancelScheduledValues(audioContextRef.current.currentTime); gain.gain.value = 1; } catch { /* ignore */ }
            }
            return;
        }
        if (fadingOutRef.current) return;
        fadingOutRef.current = true;
        try {
            const now = audioContextRef.current.currentTime;
            gain.gain.cancelScheduledValues(now);
            gain.gain.setValueAtTime(gain.gain.value, now);
            gain.gain.linearRampToValueAtTime(0.01, now + remaining);
        } catch { /* ignore */ }
    }, [currentTime, duration, queue, queueIndex, currentMedia?.playbackContextType]);

    useEffect(() => {
        fadingOutRef.current = false;
        const gain = audioGainRef.current;
        const ctx = audioContextRef.current;
        if (!gain || !ctx) return;
        try {
            const crossfade = crossfadeStore.get();
            const now = ctx.currentTime;
            gain.gain.cancelScheduledValues(now);
            if (crossfade > 0 && currentMedia?.playbackContextType === 'Music') {
                gain.gain.setValueAtTime(0.01, now);
                gain.gain.linearRampToValueAtTime(1, now + Math.min(crossfade, 3));
            } else {
                gain.gain.value = 1;
            }
        } catch { /* ignore */ }
    }, [currentMedia?.id, currentMedia?.playbackContextType]);

    useEffect(() => {
        const onEqChange = () => applyEqPreset(eqPresetStore.get());
        window.addEventListener('audio-eq-changed', onEqChange);
        return () => window.removeEventListener('audio-eq-changed', onEqChange);
    }, [applyEqPreset]);

    useEffect(() => {
        const onQualityChange = () => {
            const media = currentMediaRef.current;
            if (!media || media.playbackContextType !== 'Music' || !media.id) return;
            const idx = queueIndexRef.current;
            const q = queueRef.current;
            const item = q[idx];
            if (!item) return;
            const trackId = media.id;
            const server = media.serverId ? serverVault.getServer(media.serverId) : serverVault.getActiveServer();
            const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
            const resumeAt = videoRef.current?.currentTime ?? 0;
            preloadedUrlRef.current = null;
            preloadedTrackUrlRef.current = null;
            musicService.resolveTrackStream(trackId, baseUrl, audioQualityStore.get(), media.serverId)
                .then((stream) => {
                    if (currentMediaRef.current?.id !== trackId) return;
                    const newItem = { ...item, streamUrl: stream.url, streamQuality: stream.quality };
                    const updatedQueue = [...queueRef.current];
                    updatedQueue[idx] = newItem;
                    setQueue(updatedQueue);
                    queueRef.current = updatedQueue;
                    setCurrentMedia(resumeAt > 0 ? { ...newItem, startPosition: resumeAt } : newItem);
                })
                .catch(() => { /* ignore */ });
        };
        window.addEventListener('audio-quality-changed', onQualityChange);
        return () => window.removeEventListener('audio-quality-changed', onQualityChange);
    }, []);

    useEffect(() => {
        preloadedUrlRef.current = null;
        preloadedTrackUrlRef.current = null;
        if (preloadAudioRef.current) {
            preloadAudioRef.current.removeAttribute('src');
            preloadAudioRef.current.load();
        }
    }, [currentMedia?.id]);

    useEffect(() => {
        if (currentMedia?.playbackContextType !== 'Music') return;
        if (duration <= 0) return;
        const remaining = duration - currentTime;
        if (remaining > 8 || remaining <= 0) return;
        const nextIndex = queueIndex + 1;
        const nextItem = queue[nextIndex];
        if (!nextItem || !nextItem.id) return;
        if (preloadedUrlRef.current === nextItem.id) return;
        const el = preloadAudioRef.current;
        if (!el) return;
        preloadedUrlRef.current = nextItem.id;
        const server = nextItem.serverId ? serverVault.getServer(nextItem.serverId) : serverVault.getActiveServer();
        const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
        musicService.resolveTrackStream(nextItem.id, baseUrl, audioQualityStore.get(), nextItem.serverId)
            .then((stream) => {
                const safeUrl = safeMediaUrl(stream.url);
                if (preloadedUrlRef.current !== nextItem.id || !safeUrl) return;
                preloadedTrackUrlRef.current = { id: nextItem.id, url: safeUrl, quality: stream.quality };
                try {
                    el.src = safeUrl;
                    el.load();
                } catch {
                    /* ignore */
                }
            })
            .catch(() => { /* ignore */ });
    }, [currentTime, duration, queue, queueIndex, currentMedia?.playbackContextType]);

    const playMedia = useCallback((media: PlayableMedia) => {
        if (media.sessionId) setSessionId(media.sessionId);
        const nowPlaying = usesNowPlayingScreen(media);
        setIsMinimized(nowPlaying);
        if (!nowPlaying) setIsFullscreen(false);
        setIsPlaying(true);

        if (media.playbackContextType === 'Music' && media.id) {
            const preloaded = preloadedTrackUrlRef.current;
            if (preloaded && preloaded.id === media.id) {
                preloadedTrackUrlRef.current = null;
                setCurrentMedia({ ...media, streamUrl: preloaded.url, streamQuality: preloaded.quality });
                return;
            }
            setCurrentMedia({ ...media, streamUrl: '' });
            const server = media.serverId ? serverVault.getServer(media.serverId) : serverVault.getActiveServer();
            const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
            musicService.resolveTrackStream(media.id, baseUrl, audioQualityStore.get(), media.serverId)
                .then((stream) => {
                    setCurrentMedia((cur) => (cur && cur.id === media.id ? { ...cur, streamUrl: stream.url, streamQuality: stream.quality } : cur));
                })
                .catch(() => { /* ignore */ });
            return;
        }

        setCurrentMedia(media);
    }, []);

    const playMediaRef = useRef(playMedia);
    useEffect(() => { playMediaRef.current = playMedia; }, [playMedia]);

    const currentMediaId = currentMedia?.id;

    // Closing the player unmounts its <video>, and a new session re-keys the
    // video player's, so the next one starts at the browser's full volume
    // while the slider still shows the level picked before. Each new element
    // is given that level as soon as it is there.
    useEffect(() => {
        if (videoRef.current) videoRef.current.volume = volumeRef.current;
    }, [currentMediaId, currentMedia?.sessionId]);

    useEffect(() => {
        const video = videoRef.current;
        if (!video) return;

        const updateTime = () => {
            setCurrentTime(video.currentTime);
            const media = currentMediaRef.current;
            const pending = pendingPlayRef.current;
            if (media?.playbackContextType === 'Music' && media.id && pending?.trackId === media.id) {
                // Furthest reached, not latest: seeking backwards to replay a
                // passage should not reduce how much of the track was heard.
                pending.furthestSeconds = Math.max(pending.furthestSeconds, video.currentTime);
                if (video.duration > 0) pending.trackDuration = video.duration;
            }
        };

        const onLoadedMetadata = () => {
            setDuration(video.duration);
            const media = currentMediaRef.current;
            if (media?.startPosition && media.startPosition > 0) {
                video.currentTime = media.startPosition;
            }
        };

        const onDurationChange = () => setDuration(video.duration);
        const onPlay = () => setIsPlaying(true);
        const onPause = () => setIsPlaying(false);
        const onEnded = () => {
            setIsPlaying(false);
            const media = currentMediaRef.current;
            if (media?.playbackContextType !== 'Music') return;

            const pending = pendingPlayRef.current;
            if (pending?.trackId === media.id) {
                pending.furthestSeconds = Math.max(pending.furthestSeconds, video.currentTime);
                pending.completed = true;
                flushPendingPlay();
            }
            const q = queueRef.current;
            const idx = queueIndexRef.current;
            const mode = repeatModeRef.current;
            const play = playMediaRef.current;

            if (mode === 'one' && q.length > 0) {
                play(q[idx]);
                return;
            }
            if (idx < q.length - 1) {
                const newIndex = idx + 1;
                setQueueIndex(newIndex);
                queueIndexRef.current = newIndex;
                play(q[newIndex]);
                return;
            }
            if (mode === 'all' && q.length > 0) {
                setQueueIndex(0);
                queueIndexRef.current = 0;
                play(q[0]);
                return;
            }
            clearResumeRef.current(media);
        };

        video.addEventListener('timeupdate', updateTime);
        video.addEventListener('loadedmetadata', onLoadedMetadata);
        video.addEventListener('durationchange', onDurationChange);
        video.addEventListener('play', onPlay);
        video.addEventListener('pause', onPause);
        video.addEventListener('ended', onEnded);

        return () => {
            video.removeEventListener('timeupdate', updateTime);
            video.removeEventListener('loadedmetadata', onLoadedMetadata);
            video.removeEventListener('durationchange', onDurationChange);
            video.removeEventListener('play', onPlay);
            video.removeEventListener('pause', onPause);
            video.removeEventListener('ended', onEnded);
        };
        // currentMedia.sessionId is the <video> element's React key, so the
        // element re-mounts when it changes (e.g. a quality switch starts a new
        // session). Re-run so these listeners bind to the new element — otherwise
        // timeupdate/duration stop updating and the scrubber freezes at 0:00.
    }, [currentMediaId, currentMedia?.sessionId, flushPendingPlay]);

    useEffect(() => {
        if (!sessionId) return;

        const ping = async () => {
            const playback = readPlayback();
            try {
                await streamingService.pingSession(sessionId, playback.position, playback.duration, playback.paused, currentServerIdRef.current);
            } catch (error) {
                console.error("Failed to ping stream session", error);
            }
        };

        const interval = setInterval(ping, 10000);
        return () => clearInterval(interval);
    }, [sessionId, readPlayback]);

    // The player goes away first and the server hears about it after, so a
    // slow or stuck server cannot leave Close looking as if it did nothing.
    const closePlayer = useCallback(async () => {
        const media = currentMediaRef.current;
        const closingSessionId = sessionId;
        const { position: finalPos, duration: finalDur } = readPlayback();
        if (media?.playbackContextType === 'Music') flushResume(finalPos);
        const transport = transportRef.current;
        if (transport) {
            void transport.stop();
        } else if (videoRef.current) {
            videoRef.current.pause();
            videoRef.current.src = "";
        }
        if (media?.playbackContextType === 'Music') {
            musicService.playbackStop(media.serverId).catch(() => { /* ignore */ });
        }
        setCurrentMedia(null);
        setIsFullscreen(false);
        setSessionId(null);
        setIsPlaying(false);
        setQueue([]);
        setQueueIndex(0);
        queueRef.current = [];
        queueIndexRef.current = 0;
        linearQueueRef.current = [];
        if (closingSessionId) {
            try {
                await streamingService.pingSession(closingSessionId, finalPos, finalDur, true, media?.serverId);
                await streamingService.stopSession(closingSessionId, media?.serverId);
            } catch (error) {
                console.error("Failed to stop session remotely", error);
            }
        }
    }, [sessionId, readPlayback, flushResume]);

    useSignalREvent<{ sessionId: string, command: string, message?: string }>(
        "StreamCommandReceived",
        useCallback((payload) => {
            if (!sessionId || payload.sessionId !== sessionId) return;

            const transport = transportRef.current;
            if (payload.command === 'play') {
                if (transport) transport.play();
                else videoRef.current?.play();
            } else if (payload.command === 'pause') {
                if (transport) transport.pause();
                else videoRef.current?.pause();
            } else if (payload.command === 'stop') {
                closePlayer();
                setAdminMessage(payload.message || "The administrator has terminated your stream.");
            }
        }, [sessionId, closePlayer])
    );

    const playQueue = useCallback((items: PlayableMedia[], startIndex = 0, startPosition?: number) => {
        if (items.length === 0) return;
        setRadioSeed(null);
        setRadioLabel(null);
        const safeIndex = Math.max(0, Math.min(startIndex, items.length - 1));
        linearQueueRef.current = [...items];

        let finalItems = items;
        let finalIndex = safeIndex;
        const isContinuing = startPosition !== undefined;
        if (isShuffledRef.current && !isContinuing) {
            const head = items[safeIndex];
            const rest = items.filter((_, i) => i !== safeIndex);
            for (let i = rest.length - 1; i > 0; i--) {
                const j = Math.floor(Math.random() * (i + 1));
                [rest[i], rest[j]] = [rest[j], rest[i]];
            }
            finalItems = [head, ...rest];
            finalIndex = 0;
        }

        setQueue(finalItems);
        setQueueIndex(finalIndex);
        queueRef.current = finalItems;
        queueIndexRef.current = finalIndex;
        if (usesNowPlayingScreen(finalItems[finalIndex])) setIsFullscreen(true);
        const first = finalItems[finalIndex];
        playMediaRef.current(startPosition && startPosition > 0 ? { ...first, startPosition } : first);
    }, []);

    const startRadio = useCallback((seed: RadioSeed, label: string, items: PlayableMedia[]) => {
        if (items.length === 0) return;
        linearQueueRef.current = [...items];
        setQueue(items);
        setQueueIndex(0);
        queueRef.current = items;
        queueIndexRef.current = 0;
        setRadioSeed(seed);
        setRadioLabel(label);
        if (usesNowPlayingScreen(items[0])) setIsFullscreen(true);
        playMediaRef.current(items[0]);
    }, []);

    useEffect(() => {
        if (!radioSeed) return;
        if (queue.length === 0) return;
        if (radioExtendingRef.current) return;
        const remaining = queue.length - 1 - queueIndex;
        if (remaining > 3) return;

        radioExtendingRef.current = true;
        const excludeIds = queue.map(q => q.id);
        const sourceServerId = queue[queueIndex]?.serverId;
        const server = sourceServerId ? serverVault.getServer(sourceServerId) : serverVault.getActiveServer();
        const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
        const serverId = server?.id;

        musicService.extendRadio(radioSeed, excludeIds, 25, serverId)
            .then(result => {
                if (result.tracks.length === 0) return;
                const newItems: PlayableMedia[] = result.tracks.map(t => ({
                    id: t.id,
                    title: t.title,
                    subtitle: trackSubtitle(t.artist, t.albumTitle),
                    ...songCredits(t.artist, t.albumTitle),
                    posterUrl: t.albumArtworkUrl ?? undefined,
                    streamUrl: musicService.getTrackStreamUrl(t.id, baseUrl, audioQualityStore.get()),
                    serverId,
                    container: 'audio',
                    playbackContextType: 'Music'
                }));
                setQueue(prev => {
                    const merged = [...prev, ...newItems];
                    queueRef.current = merged;
                    linearQueueRef.current = merged;
                    return merged;
                });
            })
            .catch(err => {
                console.error('Radio extend failed', err);
            })
            .finally(() => {
                radioExtendingRef.current = false;
            });
    }, [queueIndex, queue, radioSeed]);

    const toggleShuffle = useCallback(() => {
        const next = !isShuffledRef.current;
        isShuffledRef.current = next;
        setIsShuffled(next);
        playerPreferences.saveShuffle(next);

        const q = queueRef.current;
        const idx = queueIndexRef.current;
        if (q.length === 0) return;

        const current = q[idx];
        if (next) {
            if (linearQueueRef.current.length === 0) {
                linearQueueRef.current = [...q];
            }
            const rest = q.filter((_, i) => i !== idx);
            for (let i = rest.length - 1; i > 0; i--) {
                const j = Math.floor(Math.random() * (i + 1));
                [rest[i], rest[j]] = [rest[j], rest[i]];
            }
            const shuffled = [current, ...rest];
            setQueue(shuffled);
            setQueueIndex(0);
            queueRef.current = shuffled;
            queueIndexRef.current = 0;
        } else {
            const linear = linearQueueRef.current.length > 0 ? linearQueueRef.current : q;
            const newIdx = Math.max(0, linear.findIndex(i => i.id === current.id));
            setQueue(linear);
            setQueueIndex(newIdx);
            queueRef.current = linear;
            queueIndexRef.current = newIdx;
        }
    }, []);

    const cycleRepeatMode = useCallback(() => {
        const current = repeatModeRef.current;
        const next = current === 'off' ? 'all' : current === 'all' ? 'one' : 'off';
        repeatModeRef.current = next;
        setRepeatMode(next);
        playerPreferences.saveRepeatMode(next);
    }, []);

    const addToQueue = useCallback((items: PlayableMedia[]) => {
        if (items.length === 0) return;
        const q = queueRef.current;
        if (q.length === 0) {
            const newQueue = [...items];
            setQueue(newQueue);
            setQueueIndex(0);
            queueRef.current = newQueue;
            queueIndexRef.current = 0;
            linearQueueRef.current = [...newQueue];
            playMediaRef.current(newQueue[0]);
            return;
        }
        const newQueue = [...q, ...items];
        setQueue(newQueue);
        queueRef.current = newQueue;
        if (linearQueueRef.current.length > 0) {
            linearQueueRef.current = [...linearQueueRef.current, ...items];
        }
    }, []);

    const playNext = useCallback((items: PlayableMedia[]) => {
        if (items.length === 0) return;
        const q = queueRef.current;
        const idx = queueIndexRef.current;
        if (q.length === 0) {
            const newQueue = [...items];
            setQueue(newQueue);
            setQueueIndex(0);
            queueRef.current = newQueue;
            queueIndexRef.current = 0;
            linearQueueRef.current = [...newQueue];
            playMediaRef.current(newQueue[0]);
            return;
        }
        const newQueue = [...q.slice(0, idx + 1), ...items, ...q.slice(idx + 1)];
        setQueue(newQueue);
        queueRef.current = newQueue;
        if (linearQueueRef.current.length > 0) {
            const linearIdx = Math.max(0, linearQueueRef.current.findIndex(i => i.id === q[idx].id));
            linearQueueRef.current = [
                ...linearQueueRef.current.slice(0, linearIdx + 1),
                ...items,
                ...linearQueueRef.current.slice(linearIdx + 1)
            ];
        }
    }, []);

    const jumpToQueueIndex = useCallback((idx: number) => {
        const q = queueRef.current;
        if (idx < 0 || idx >= q.length) return;
        setQueueIndex(idx);
        queueIndexRef.current = idx;
        playMediaRef.current(q[idx]);
    }, []);

    const nextTrack = useCallback(() => {
        const q = queueRef.current;
        const idx = queueIndexRef.current;
        if (q.length === 0) return;
        if (idx < q.length - 1) {
            const newIndex = idx + 1;
            setQueueIndex(newIndex);
            queueIndexRef.current = newIndex;
            playMediaRef.current(q[newIndex]);
        } else if (repeatModeRef.current === 'all' && q.length > 0) {
            setQueueIndex(0);
            queueIndexRef.current = 0;
            playMediaRef.current(q[0]);
        } else {
            setQueue([]);
            setQueueIndex(0);
            queueRef.current = [];
            queueIndexRef.current = 0;
            if (videoRef.current) {
                videoRef.current.pause();
            }
            setIsPlaying(false);
        }
    }, []);

    const previousTrack = useCallback(() => {
        const q = queueRef.current;
        const idx = queueIndexRef.current;
        const video = videoRef.current;
        if (video && video.currentTime > 3) {
            video.currentTime = 0;
            setCurrentTime(0);
            return;
        }
        if (idx > 0) {
            const newIndex = idx - 1;
            setQueueIndex(newIndex);
            queueIndexRef.current = newIndex;
            playMediaRef.current(q[newIndex]);
        } else if (video) {
            video.currentTime = 0;
            setCurrentTime(0);
        }
    }, []);

    const hasNext = queue.length > 0 && queueIndex < queue.length - 1;
    const hasPrevious = queue.length > 0 && queueIndex > 0;

    const changeStreams = useCallback(async (videoTrackId: string, audioTrackId: string, subtitleTrackId: string, startAt?: number) => {
        const media = currentMediaRef.current;
        if (!media) return;
        const currentPos = startAt ?? readPlayback().position;
        const sourceServerId = media.serverId;

        if (sessionId) {
            try {
                const currentDur = readPlayback().duration;
                await streamingService.pingSession(sessionId, currentPos, currentDur, true, sourceServerId);
                await streamingService.stopSession(sessionId, sourceServerId);
            } catch (e) { console.error(e); }
        }

        try {
            const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';
            const res = await streamingService.startSession(
                media.id,
                deviceId,
                currentPos,
                videoTrackId,
                audioTrackId,
                subtitleTrackId === 'none' ? undefined : subtitleTrackId,
                sourceServerId
            );

            const newMedia = {
                ...media,
                ...res,
                startPosition: currentPos
            };

            setSessionId(res.sessionId);
            setCurrentMedia(newMedia);
            setIsPlaying(true);
        } catch (e) {
            console.error("Failed to change streams", e);
            await dialog.alert("Failed to change streams.");
        }
    }, [sessionId, dialog, readPlayback]);

    const togglePlayPause = useCallback(() => {
        const transport = transportRef.current;
        if (transport) {
            if (isPlayingRef.current) transport.pause();
            else transport.play();
            return;
        }
        if (!videoRef.current) return;
        if (isPlayingRef.current) videoRef.current.pause();
        else videoRef.current.play();
    }, []);

    const seek = useCallback((time: number) => {
        const transport = transportRef.current;
        if (transport) {
            transport.seek(time);
            setCurrentTime(time);
            return;
        }
        if (videoRef.current) {
            videoRef.current.currentTime = time;
            setCurrentTime(time);
        }
    }, []);

    const skipForward = useCallback((seconds: number = 30) => {
        const transport = transportRef.current;
        if (transport) {
            const target = transport.snapshot().position + seconds;
            transport.seek(target);
            setCurrentTime(target);
            return;
        }
        const video = videoRef.current;
        if (!video) return;
        const target = video.currentTime + seconds;
        video.currentTime = target;
        setCurrentTime(target);
    }, []);

    const skipBackward = useCallback((seconds: number = 10) => {
        const transport = transportRef.current;
        if (transport) {
            const target = Math.max(0, transport.snapshot().position - seconds);
            transport.seek(target);
            setCurrentTime(target);
            return;
        }
        const video = videoRef.current;
        if (!video) return;
        const target = Math.max(0, video.currentTime - seconds);
        video.currentTime = target;
        setCurrentTime(target);
    }, []);

    const setVolume = useCallback((vol: number) => {
        volumeRef.current = vol;
        setVolumeState(vol);
        playerPreferences.saveVolume(vol);
        if (videoRef.current) videoRef.current.volume = vol;
    }, []);

    const toggleFullscreen = useCallback(() => {
        setIsFullscreen(v => !v);
    }, []);

    const getAudioAnalyser = useCallback(() => audioAnalyserRef.current, []);

    useMediaSession({
        currentMedia,
        isPlaying,
        currentTime,
        duration,
        canGoNext: hasNext || (repeatMode === 'all' && queue.length > 0),
        togglePlayPause,
        seek,
        skipForward,
        skipBackward,
        nextTrack,
        previousTrack,
    });

    const contextValue = useMemo<PlayerContextType>(() => ({
        currentMedia,
        isPlaying,
        isMinimized,
        volume,
        sessionId,
        playMedia,
        playQueue,
        addToQueue,
        playNext,
        nextTrack,
        previousTrack,
        jumpToQueueIndex,
        hasNext,
        hasPrevious,
        queue,
        queueIndex,
        isShuffled,
        toggleShuffle,
        repeatMode,
        cycleRepeatMode,
        togglePlayPause,
        seek,
        skipForward,
        skipBackward,
        setMinimized: setIsMinimized,
        isFullscreen,
        toggleFullscreen,
        setFullscreen: setIsFullscreen,
        closePlayer,
        setVolume,
        changeStreams,
        videoRef,
        radioSeed,
        radioLabel,
        startRadio,
        getAudioAnalyser,
    }), [
        currentMedia,
        isPlaying,
        isMinimized,
        volume,
        sessionId,
        playMedia,
        playQueue,
        addToQueue,
        playNext,
        nextTrack,
        previousTrack,
        jumpToQueueIndex,
        hasNext,
        hasPrevious,
        queue,
        queueIndex,
        isShuffled,
        toggleShuffle,
        repeatMode,
        cycleRepeatMode,
        togglePlayPause,
        seek,
        skipForward,
        skipBackward,
        isFullscreen,
        toggleFullscreen,
        closePlayer,
        setVolume,
        changeStreams,
        radioSeed,
        radioLabel,
        startRadio,
        getAudioAnalyser,
    ]);

    const transportHost = useMemo<PlaybackTransportHost>(() => ({ attachTransport }), [attachTransport]);

    const timeValue = useMemo<PlayerTimeContextType>(() => ({
        currentTime,
        duration,
    }), [currentTime, duration]);

    return (
        <PlayerContext.Provider value={contextValue}>
            <PlayerTimeContext.Provider value={timeValue}>
                <PlaybackTransportContext.Provider value={transportHost}>
                    {children}
                </PlaybackTransportContext.Provider>
                <audio ref={preloadAudioRef} preload="auto" style={{ display: 'none' }} muted />


                {adminMessage && (
                    <div className="fixed inset-0 z-[210] flex items-center justify-center bg-[var(--vora-bg-overlay)] backdrop-blur-sm p-4 transition-opacity">
                        <div role="dialog" aria-modal="true" className="bg-[var(--vora-bg-raised)] border border-[var(--vora-border-subtle)] rounded-xl shadow-[var(--vora-shadow-overlay)] max-w-sm w-full p-6 text-center transform transition-all scale-100">
                            <div className="w-16 h-16 bg-[var(--vora-danger-soft)] text-[var(--vora-danger-500)] rounded-full flex items-center justify-center mx-auto mb-4 border border-[var(--vora-danger-text)]/50 shadow-[inset_0_2px_4px_color-mix(in_srgb,var(--vora-bg-canvas)_35%,transparent)]">
                                <svg className="w-8 h-8" fill="currentColor" viewBox="0 0 20 20">
                                    <path fillRule="evenodd" d="M10 18a8 8 0 100-16 8 8 0 000 16zM8.707 7.293a1 1 0 00-1.414 1.414L8.586 10l-1.293 1.293a1 1 0 101.414 1.414L10 11.414l1.293 1.293a1 1 0 001.414-1.414L11.414 10l1.293-1.293a1 1 0 00-1.414-1.414L10 8.586 8.707 7.293z" clipRule="evenodd" />
                                </svg>
                            </div>
                            <h2 className="text-2xl font-bold text-[var(--vora-text-primary)] mb-2 tracking-tight">Stream Terminated</h2>
                            <p className="text-[var(--vora-text-muted)] mb-8 text-sm leading-relaxed px-2">
                                {adminMessage}
                            </p>
                            <button
                                onClick={() => setAdminMessage(null)}
                                className="w-full py-3 bg-[var(--vora-bg-sunken)] hover:bg-[var(--vora-bg-raised)] text-[var(--vora-text-primary)] font-bold rounded-lg transition-colors border border-[var(--vora-border-subtle)] hover:border-[var(--vora-border-strong)] shadow-[var(--vora-shadow-md)] cursor-pointer"
                            >
                                Dismiss
                            </button>
                        </div>
                    </div>
                )}
            </PlayerTimeContext.Provider>
        </PlayerContext.Provider>
    );
}
