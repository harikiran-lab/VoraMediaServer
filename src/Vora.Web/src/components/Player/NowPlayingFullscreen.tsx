import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useParams } from 'react-router-dom';
import { usePlayer, usePlayerTime } from '../../contexts/usePlayer';
import { musicService, type LyricsVM, type TrackInfoVM } from '../../api/Music/musicService';
import AudioQualityChip from '../Media/AudioQualityChip';
import SongFeel from '../Media/SongFeel';
import { parseLrc, findActiveLineIndex, type LrcLine } from '../../utils/lrcParser';
import { audioQualityStore, crossfadeStore, eqPresetStore, type AudioQuality, type EqPreset } from '../../utils/audioQuality';
import { Modal } from '../Common/Modal';
import { NowPlayingShell } from './NowPlaying/NowPlayingShell';
import { NowPlayingArtwork } from './NowPlaying/NowPlayingArtwork';
import { NowPlayingControlRow, NowPlayingIconButton, NowPlayingPill, NowPlayingPlayButton, NowPlayingSeekBar, NowPlayingSplitPill, NowPlayingVolume } from './NowPlaying/NowPlayingControls';
import { lyricsScrollTop } from '../../utils/lyricsScroll';
import AddToPlaylistModal from '../Collections/AddToPlaylistModal';
import { useDialog } from '../../dialogs';
import { playlistService } from '../../api/Collections/playlistService';
import { nowPlayingViewStore, type SynthColors, type SynthStyle } from '../../utils/nowPlayingView';
import SynthVisualizer from './NowPlaying/SynthVisualizer';
import SynthStyleMenu from './NowPlaying/SynthStyleMenu';
import { NowPlayingSongBar } from './NowPlaying/NowPlayingSongBar';
import { useCoverArt } from './NowPlaying/useCoverArt';
import PlayingBars from '../Music/PlayingBars';

const SYNTH_MENU_ID = 'now-playing-synth-style';
const LYRICS_FADE = 'linear-gradient(180deg, transparent 0%, black 14%, black 82%, transparent 100%)';

export default function NowPlayingFullscreen() {
    const { serverId } = useParams<{ serverId?: string }>();
    const {
        currentMedia, isPlaying, isFullscreen, setFullscreen,
        togglePlayPause, nextTrack, previousTrack, hasNext, hasPrevious, seek, skipForward, skipBackward,
        queue, queueIndex, jumpToQueueIndex,
        isShuffled, toggleShuffle, repeatMode, cycleRepeatMode, closePlayer,
        radioSeed, radioLabel, volume, setVolume, getAudioAnalyser,
    } = usePlayer();
    const { currentTime, duration } = usePlayerTime();

    const playButtonRef = useRef<HTMLButtonElement>(null);
    const minimize = useCallback(() => setFullscreen(false), [setFullscreen]);

    const [lyricsWanted, setLyricsWantedState] = useState(nowPlayingViewStore.lyrics);
    const [synthOn, setSynthOnState] = useState(nowPlayingViewStore.synth);
    const setLyricsWanted = (on: boolean) => { nowPlayingViewStore.setLyrics(on); setLyricsWantedState(on); };
    const setSynthOn = (on: boolean) => { nowPlayingViewStore.setSynth(on); setSynthOnState(on); };
    const [synthStyle, setSynthStyleState] = useState<SynthStyle>(nowPlayingViewStore.synthStyle);
    const [synthColors, setSynthColorsState] = useState<SynthColors>(nowPlayingViewStore.synthColors);
    const [synthMenuOpen, setSynthMenuOpen] = useState(false);
    const synthMenuButtonRef = useRef<HTMLButtonElement>(null);
    const chooseSynthStyle = (style: SynthStyle) => { nowPlayingViewStore.setSynthStyle(style); setSynthStyleState(style); setSynthOn(true); };
    const chooseSynthColors = (colors: SynthColors) => { nowPlayingViewStore.setSynthColors(colors); setSynthColorsState(colors); setSynthOn(true); };
    const closeSynthMenu = useCallback(() => {
        setSynthMenuOpen(false);
        synthMenuButtonRef.current?.focus();
    }, []);
    const coverArt = useCoverArt(currentMedia?.posterUrl, isFullscreen && synthOn && currentMedia?.playbackContextType === 'Music');
    const [queueOpen, setQueueOpen] = useState(false);
    const queuePanelRef = useRef<HTMLElement | null>(null);
    const showPlayingSongInQueue = useCallback((panel: HTMLElement | null) => {
        queuePanelRef.current = panel;
        const playing = panel?.querySelector<HTMLElement>('[aria-current="true"]');
        if (!playing) return;
        playing.scrollIntoView({ block: 'center' });
        playing.focus({ preventScroll: true });
    }, []);
    const followedQueueIndex = useRef(queueIndex);
    useEffect(() => {
        if (followedQueueIndex.current === queueIndex) return;
        followedQueueIndex.current = queueIndex;
        const panel = queuePanelRef.current;
        const playing = panel?.querySelector<HTMLElement>('[aria-current="true"]');
        if (!panel || !playing) return;
        const focusWasInQueue = panel.contains(document.activeElement);
        const reduceMotion = typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        playing.scrollIntoView({ block: 'center', behavior: reduceMotion ? 'auto' : 'smooth' });
        if (focusWasInQueue) playing.focus({ preventScroll: true });
    }, [queueIndex]);
    const dialog = useDialog();
    const queuedSongIds = useMemo(() => queue.filter(item => item.playbackContextType === 'Music').map(item => item.id), [queue]);

    const saveQueue = async () => {
        const name = await dialog.prompt({
            title: 'Save queue as playlist',
            message: 'The songs are saved in the order they are queued.',
            defaultValue: `Queue ${new Date().toLocaleDateString()}`,
            confirmText: 'Save',
        });
        if (!name?.trim()) return;
        try {
            await playlistService.createPlaylistFromQueue(name.trim(), queuedSongIds, queue[0]?.serverId ?? serverId);
            await dialog.alert({ title: 'Saved', message: `"${name.trim()}" is in your playlists.`, tone: 'success' });
        } catch {
            await dialog.alert({ title: 'Could not save the queue', message: 'Try again in a moment.', tone: 'danger' });
        }
    };
    const [audioSettingsOpen, setAudioSettingsOpen] = useState(false);
    const [audioQuality, setAudioQualityState] = useState<AudioQuality>(audioQualityStore.get());
    const [crossfadeSec, setCrossfadeSec] = useState<number>(crossfadeStore.get());
    const [eqPreset, setEqPresetState] = useState<EqPreset>(eqPresetStore.get());

    const updateAudioQuality = (v: AudioQuality) => {
        audioQualityStore.set(v);
        setAudioQualityState(v);
        window.dispatchEvent(new CustomEvent('audio-quality-changed'));
    };
    const updateCrossfade = (v: number) => { crossfadeStore.set(v); setCrossfadeSec(v); };
    const updateEqPreset = (v: EqPreset) => { eqPresetStore.set(v); setEqPresetState(v); window.dispatchEvent(new CustomEvent('audio-eq-changed')); };

    const [lyrics, setLyrics] = useState<LyricsVM | null>(null);
    const [trackInfo, setTrackInfo] = useState<TrackInfoVM | null>(null);
    const [lyricsLoading, setLyricsLoading] = useState(false);
    const [isLiked, setIsLiked] = useState(false);
    const [savingStation, setSavingStation] = useState(false);
    const [stationSaved, setStationSaved] = useState(false);
    const [stationName, setStationName] = useState<string>('');
    const [stationDialogOpen, setStationDialogOpen] = useState(false);
    const [addToPlaylistOpen, setAddToPlaylistOpen] = useState(false);
    const lyricsScrollRef = useRef<HTMLDivElement>(null);
    const lastLyricsScrollRef = useRef<string | null>(null);

    useEffect(() => {
        setStationSaved(false);
        setStationName(radioLabel ?? '');
    }, [radioSeed, radioLabel]);

    useEffect(() => {
        if (!synthMenuOpen) return;
        const closeOnOutside = (e: PointerEvent) => {
            const target = e.target instanceof Node ? e.target : null;
            if (!target) return;
            if (document.getElementById(SYNTH_MENU_ID)?.contains(target) || synthMenuButtonRef.current?.contains(target)) return;
            setSynthMenuOpen(false);
        };
        document.addEventListener('pointerdown', closeOnOutside);
        return () => document.removeEventListener('pointerdown', closeOnOutside);
    }, [synthMenuOpen]);

    const handleSaveStation = async () => {
        if (!radioSeed) return;
        const name = stationName.trim() || radioLabel || 'Radio Station';
        setSavingStation(true);
        try {
            await musicService.saveStation(name, radioSeed, serverId);
            setStationSaved(true);
            setStationDialogOpen(false);
            window.dispatchEvent(new CustomEvent('music-stations-changed'));
        } catch (err) {
            console.error('Failed to save station', err);
        } finally {
            setSavingStation(false);
        }
    };

    const parsedLrc = useMemo<LrcLine[]>(() => parseLrc(lyrics?.syncedLyrics), [lyrics?.syncedLyrics]);
    const activeLineIdx = lyrics?.isSynced ? findActiveLineIndex(parsedLrc, currentTime) : -1;

    const hasLyrics = parsedLrc.length > 0 || !!lyrics?.plainLyrics?.trim();

    // Turning lyrics on is a preference that carries from track to track. While
    // the next track's lyrics load the panel stays open on its loading state
    // rather than collapsing and springing back; a track with none closes it
    // without clearing the preference for the one after.
    const lyricsOpen = lyricsWanted && (hasLyrics || lyricsLoading);
    const showLyricsToggle = hasLyrics || lyricsOpen;
    // Plain lyrics carry no timings, so they are shown as what they are: a block
    // of text the listener scrolls themselves. The panel used to scroll them in
    // proportion to the song's progress and lock manual scrolling, which read as
    // broken sync — a proportional position lands mid-verse whenever the text
    // has repeated choruses or section headers, and the listener could not
    // scroll back to where the singer actually was.
    const plainLyricsOpen = lyricsOpen && !!lyrics && !(lyrics.isSynced && parsedLrc.length > 0);

    useEffect(() => {
        if (!isFullscreen || !currentMedia) return;
        let cancelled = false;
        musicService.getLikedTracks(serverId).then(data => {
            if (cancelled) return;
            setIsLiked(data.tracks.some(t => t.id === currentMedia.id));
        }).catch(() => { /* ignore */ });
        return () => { cancelled = true; };
    }, [isFullscreen, currentMedia, serverId]);

    useEffect(() => {
        if (!isFullscreen || !currentMedia) {
            return;
        }
        let cancelled = false;
        setLyricsLoading(true);
        setLyrics(null);
        musicService.getTrackLyrics(currentMedia.id, serverId)
            .then(data => { if (!cancelled) setLyrics(data); })
            .catch(() => { /* ignore */ })
            .finally(() => { if (!cancelled) setLyricsLoading(false); });
        return () => { cancelled = true; };
    }, [isFullscreen, currentMedia, serverId]);

    useEffect(() => {
        if (!isFullscreen || !currentMedia || currentMedia.playbackContextType !== 'Music') {
            return;
        }
        let cancelled = false;
        setTrackInfo(null);
        musicService.getTrackInfo(currentMedia.id, serverId)
            .then(info => { if (!cancelled) setTrackInfo(info); })
            .catch(() => { /* the screen works without it */ });
        return () => { cancelled = true; };
    }, [isFullscreen, currentMedia, serverId]);

    const currentTrackId = currentMedia?.id;

    // A new track starts at the top of its own text rather than wherever the
    // listener had scrolled the previous one to.
    useEffect(() => {
        if (!plainLyricsOpen) return;
        const container = lyricsScrollRef.current;
        if (container) container.scrollTop = 0;
    }, [plainLyricsOpen, currentTrackId]);

    useEffect(() => {
        if (!lyricsOpen) {
            lastLyricsScrollRef.current = null;
            return;
        }
        const container = lyricsScrollRef.current;
        if (!container) return;
        const index = Math.max(activeLineIdx, 0);
        const target = container.querySelector<HTMLDivElement>(`[data-line="${index}"]`);
        if (!target) return;

        const key = `${currentTrackId}:${index}`;
        const previous = lastLyricsScrollRef.current;
        if (key === previous) return;
        lastLyricsScrollRef.current = key;

        const lineTop = target.getBoundingClientRect().top - container.getBoundingClientRect().top + container.scrollTop;
        const top = lyricsScrollTop(lineTop, target.clientHeight, container.clientHeight);
        const followingAlong = previous?.startsWith(`${currentTrackId}:`) ?? false;
        container.scrollTo({ top, behavior: followingAlong ? 'smooth' : 'auto' });
    }, [activeLineIdx, lyricsOpen, parsedLrc, currentTrackId]);

    const toggleLike = async () => {
        if (!currentMedia) return;
        const next = !isLiked;
        setIsLiked(next);
        try {
            if (next) await musicService.likeTrack(currentMedia.id, serverId);
            else await musicService.unlikeTrack(currentMedia.id, serverId);
            window.dispatchEvent(new CustomEvent('music-likes-changed'));
        } catch (err) {
            console.error('Toggle like failed', err);
            setIsLiked(!next);
        }
    };

    if (!isFullscreen || !currentMedia || currentMedia.playbackContextType !== 'Music') return null;

    const posterUrl = currentMedia.posterUrl;
    const repeatIcon = repeatMode === 'one' ? (
        <svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor">
            <path d="M7 7h10v3l4-4-4-4v3H5v6h2V7zm10 10H7v-3l-4 4 4 4v-3h12v-6h-2v4z" />
            <text x="12" y="14" textAnchor="middle" fontSize="7" fill="currentColor" fontWeight="bold" style={{ fill: 'var(--vora-bg-canvas)' }}>1</text>
        </svg>
    ) : (
        <svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor">
            <path d="M7 7h10v3l4-4-4-4v3H5v6h2V7zm10 10H7v-3l-4 4 4 4v-3h12v-6h-2v4z" />
        </svg>
    );

    const panelsOpen = synthOn || lyricsOpen;
    const trackDetails = trackInfo && trackInfo.id === currentMedia.id && (
        <>
            <AudioQualityChip quality={currentMedia.streamQuality ?? trackInfo.quality} convertedFrom={currentMedia.streamQuality ? trackInfo.quality : null} />
            <SongFeel moods={trackInfo.moods} energy={trackInfo.energy} isInstrumental={trackInfo.isInstrumental} />
        </>
    );

    const posterFallback = <svg width="96" height="96" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M12 3v10.55c-.59-.34-1.27-.55-2-.55-2.21 0-4 1.79-4 4s1.79 4 4 4 4-1.79 4-4V7h4V3h-6z" /></svg>;

    return (
        <NowPlayingShell
            artworkKey={currentMedia.id}
            posterUrl={posterUrl}
            label={radioSeed ? (radioLabel ?? 'Radio') : 'Now Playing'}
            onMinimize={minimize}
            onClose={() => { setFullscreen(false); closePlayer(); }}
            initialFocusRef={playButtonRef}
            playerKeys={{
                isPlaying,
                onPlayPause: togglePlayPause,
                volume,
                onVolume: setVolume,
                onSkipForward: Number.isFinite(duration) && duration > 0 ? skipForward : undefined,
                onSkipBackward: Number.isFinite(duration) && duration > 0 ? skipBackward : undefined,
                enabled: !synthMenuOpen && !audioSettingsOpen && !addToPlaylistOpen && !stationDialogOpen,
                serverId: currentMedia.serverId,
            }}
            headerActions={radioSeed && (
                <NowPlayingPill
                    label={stationSaved ? 'Saved' : 'Save station'}
                    title={stationSaved ? 'Station saved' : 'Save this radio as a station you can replay later'}
                    active={stationSaved}
                    disabled={stationSaved}
                    onClick={() => { if (!stationSaved) setStationDialogOpen(true); }}
                    icon={<svg width="16" height="16" viewBox="0 0 24 24" fill={stationSaved ? 'currentColor' : 'none'} stroke="currentColor" strokeWidth="2" aria-hidden="true"><path d="M5 5a2 2 0 012-2h10a2 2 0 012 2v16l-7-3.5L5 21V5z" /></svg>}
                />
            )}
            controls={
                <>
                    <NowPlayingSeekBar mediaKey={currentMedia.id} currentTime={currentTime} duration={duration} onSeek={seek} serverId={currentMedia.serverId} />
                    <NowPlayingControlRow
                        transport={
                            <>
                                <NowPlayingIconButton label={isShuffled ? 'Shuffle: on' : 'Shuffle: off'} pressed={isShuffled} active={isShuffled} onClick={toggleShuffle}>
                                    <svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M10.59 9.17 5.41 4 4 5.41l5.17 5.17 1.42-1.41zM14.5 4l2.04 2.04L4 18.59 5.41 20 17.96 7.46 20 9.5V4h-5.5zm.33 9.41-1.41 1.41 3.13 3.13L14.5 20H20v-5.5l-2.04 2.04-3.13-3.13z" /></svg>
                                </NowPlayingIconButton>
                                <NowPlayingIconButton label="Previous" emphasis="primary" disabled={!hasPrevious} onClick={previousTrack}>
                                    <svg width="28" height="28" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M6 6h2v12H6zm3.5 6l8.5 6V6z" /></svg>
                                </NowPlayingIconButton>
                                <NowPlayingPlayButton isPlaying={isPlaying} onClick={togglePlayPause} buttonRef={playButtonRef} />
                                <NowPlayingIconButton label="Next" emphasis="primary" disabled={!hasNext} onClick={nextTrack}>
                                    <svg width="28" height="28" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M6 18l8.5-6L6 6v12zM16 6h2v12h-2z" /></svg>
                                </NowPlayingIconButton>
                                <NowPlayingIconButton label={`Repeat: ${repeatMode}`} pressed={repeatMode !== 'off'} active={repeatMode !== 'off'} onClick={cycleRepeatMode}>
                                    {repeatIcon}
                                </NowPlayingIconButton>
                            </>
                        }
                        actions={
                            <>
                                <NowPlayingIconButton
                                    label={isLiked ? 'Remove from Liked Songs' : 'Add to Liked Songs'}
                                    pressed={isLiked}
                                    active={isLiked}
                                    onClick={toggleLike}
                                >
                                    {isLiked ? (
                                        <svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M12 21.35l-1.45-1.32C5.4 15.36 2 12.28 2 8.5 2 5.42 4.42 3 7.5 3c1.74 0 3.41.81 4.5 2.09C13.09 3.81 14.76 3 16.5 3 19.58 3 22 5.42 22 8.5c0 3.78-3.4 6.86-8.55 11.54L12 21.35z" /></svg>
                                    ) : (
                                        <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true"><path strokeLinecap="round" strokeLinejoin="round" d="M4.318 6.318a4.5 4.5 0 000 6.364L12 20.364l7.682-7.682a4.5 4.5 0 00-6.364-6.364L12 7.636l-1.318-1.318a4.5 4.5 0 00-6.364 0z" /></svg>
                                    )}
                                </NowPlayingIconButton>
                                {!radioSeed && (
                                    <NowPlayingPill
                                        label="Playlist"
                                        title="Add this track to a playlist"
                                        active={addToPlaylistOpen}
                                        onClick={() => setAddToPlaylistOpen(true)}
                                        icon={<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true"><line x1="3" y1="6" x2="15" y2="6" /><line x1="3" y1="12" x2="15" y2="12" /><line x1="3" y1="18" x2="11" y2="18" /><line x1="18" y1="9" x2="18" y2="19" /><line x1="13" y1="14" x2="23" y2="14" /></svg>}
                                    />
                                )}
                                {showLyricsToggle && (
                                    <NowPlayingPill
                                        label="Lyrics"
                                        title={lyricsOpen ? 'Hide lyrics' : 'Show lyrics'}
                                        active={lyricsOpen}
                                        onClick={() => setLyricsWanted(!lyricsOpen)}
                                        icon={<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M3 5h12M3 10h12M3 15h7" /><path d="M19 17V5l3 1.5" /><circle cx="17" cy="17" r="2" /></svg>}
                                    />
                                )}
                                <NowPlayingSplitPill
                                    label="Synth"
                                    title={synthOn ? 'Hide the visualizer' : 'Show a visualizer that moves with the music'}
                                    active={synthOn}
                                    onClick={() => setSynthOn(!synthOn)}
                                    icon={<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true"><line x1="4" y1="10" x2="4" y2="14" /><line x1="8" y1="6" x2="8" y2="18" /><line x1="12" y1="3" x2="12" y2="21" /><line x1="16" y1="8" x2="16" y2="16" /><line x1="20" y1="11" x2="20" y2="13" /></svg>}
                                    menuLabel="Synth style"
                                    menuTitle="Choose the visualizer style and colours"
                                    menuOpen={synthMenuOpen}
                                    menuControls={SYNTH_MENU_ID}
                                    onMenu={() => { setSynthMenuOpen(v => !v); setAudioSettingsOpen(false); }}
                                    menuRef={synthMenuButtonRef}
                                />
                                <NowPlayingPill
                                    label="Queue"
                                    title={queueOpen ? 'Hide queue' : 'Show queue'}
                                    active={queueOpen}
                                    onClick={() => setQueueOpen(v => !v)}
                                    icon={<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true"><line x1="4" y1="6" x2="20" y2="6" /><line x1="4" y1="12" x2="20" y2="12" /><line x1="4" y1="18" x2="14" y2="18" /><polygon points="17 16 22 19 17 22 17 16" fill="currentColor" /></svg>}
                                />
                                <NowPlayingPill
                                    label="Audio"
                                    title="Audio settings"
                                    active={audioSettingsOpen}
                                    controls="now-playing-audio-settings"
                                    onClick={() => { setAudioSettingsOpen(v => !v); setSynthMenuOpen(false); }}
                                    icon={<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true"><line x1="4" y1="21" x2="4" y2="14" /><line x1="4" y1="10" x2="4" y2="3" /><line x1="12" y1="21" x2="12" y2="12" /><line x1="12" y1="8" x2="12" y2="3" /><line x1="20" y1="21" x2="20" y2="16" /><line x1="20" y1="12" x2="20" y2="3" /><line x1="1" y1="14" x2="7" y2="14" /><line x1="9" y1="8" x2="15" y2="8" /><line x1="17" y1="16" x2="23" y2="16" /></svg>}
                                />
                                <NowPlayingVolume value={volume} onChange={setVolume} />
                            </>
                        }
                    />
                    {synthMenuOpen && (
                        <SynthStyleMenu
                            id={SYNTH_MENU_ID}
                            style={synthStyle}
                            colors={synthColors}
                            onStyle={chooseSynthStyle}
                            onColors={chooseSynthColors}
                            onClose={closeSynthMenu}
                        />
                    )}
                    {audioSettingsOpen && (
                        <div
                            id="now-playing-audio-settings"
                            className="absolute bottom-full right-4 z-20 mb-2 w-80 max-w-[calc(100vw-2rem)] rounded-xl p-5 md:right-8"
                            style={{
                                background: 'var(--vora-bg-raised)',
                                border: '1px solid var(--vora-border-strong)',
                                boxShadow: 'var(--vora-shadow-overlay)',
                            }}
                        >
                            <div className="mb-4 flex items-center justify-between">
                                <h3 className="m-0 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Audio settings</h3>
                                <button
                                    type="button"
                                    onClick={() => setAudioSettingsOpen(false)}
                                    aria-label="Close"
                                    className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-full vora-icon-button transition-colors"
                                    style={{ color: 'var(--vora-text-muted)' }}
                                >
                                    <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><line x1="18" y1="6" x2="6" y2="18" /><line x1="6" y1="6" x2="18" y2="18" /></svg>
                                </button>
                            </div>

                            <div className="space-y-4">
                                <div>
                                    <label className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Audio quality</label>
                                    <select
                                        value={audioQuality}
                                        onChange={e => updateAudioQuality(e.target.value as AudioQuality)}
                                        className="w-full cursor-pointer rounded-md p-2 text-sm outline-none transition-colors"
                                        style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}
                                    >
                                        <option value="Auto">Auto (Original)</option>
                                        <option value="High">High (320 kbps)</option>
                                        <option value="Medium">Medium (192 kbps)</option>
                                        <option value="Low">Low (128 kbps)</option>
                                        <option value="Original">Original (no transcoding)</option>
                                    </select>
                                    <p className="mt-1.5 text-[10px]" style={{ color: 'var(--vora-text-muted)' }}>Lower for mobile / slow connections. Changes apply right away.</p>
                                </div>

                                <div>
                                    <label className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Crossfade: {crossfadeSec === 0 ? 'Off' : `${crossfadeSec}s`}</label>
                                    <input
                                        type="range"
                                        min={0}
                                        max={12}
                                        step={1}
                                        value={crossfadeSec}
                                        onChange={e => updateCrossfade(parseInt(e.target.value, 10))}
                                        className="w-full cursor-pointer accent-[var(--vora-accent-500)]"
                                    />
                                    <p className="mt-1.5 text-[10px]" style={{ color: 'var(--vora-text-muted)' }}>Smooth volume fade as each track approaches its end.</p>
                                </div>

                                <div>
                                    <label className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>EQ preset</label>
                                    <select
                                        value={eqPreset}
                                        onChange={e => updateEqPreset(e.target.value as EqPreset)}
                                        className="w-full cursor-pointer rounded-md p-2 text-sm outline-none transition-colors"
                                        style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}
                                    >
                                        <option value="Off">Off (Flat)</option>
                                        <option value="BassBoost">Bass Boost</option>
                                        <option value="TrebleBoost">Treble Boost</option>
                                        <option value="Vocal">Vocal Clarity</option>
                                        <option value="Loudness">Loudness</option>
                                    </select>
                                    <p className="mt-1.5 text-[10px]" style={{ color: 'var(--vora-text-muted)' }}>EQ applies in real time. Bass Boost adds low end, Vocal boosts the mids, etc.</p>
                                </div>
                            </div>
                        </div>
                    )}
                </>
            }
            overlays={
                <>
                    {addToPlaylistOpen && currentMedia && (
                        <AddToPlaylistModal
                            isOpen={true}
                            onClose={() => setAddToPlaylistOpen(false)}
                            mediaId={currentMedia.id}
                            kind="music"
                            serverId={currentMedia.serverId ?? serverId}
                        />
                    )}
                    <Modal
                        isOpen={stationDialogOpen}
                        onClose={() => { if (!savingStation) setStationDialogOpen(false); }}
                        size="md"
                        surface="gray-900"
                        zIndex="z-[210]"
                        closeOnBackdropClick={!savingStation}
                    >
                        <div className="p-6">
                            <h3 className="m-0 mb-2 text-xl font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Save station</h3>
                            <p className="m-0 mb-4 text-sm leading-relaxed" style={{ color: 'var(--vora-text-secondary)' }}>
                                Save the current radio so you can replay it from your library later. It will generate a fresh queue each time.
                            </p>
                            <label className="mb-2 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Name</label>
                            <input
                                autoFocus
                                type="text"
                                value={stationName}
                                onChange={e => setStationName(e.target.value)}
                                placeholder={radioLabel ?? 'Radio station'}
                                className="mb-5 w-full rounded-md p-3 text-sm outline-none transition-colors"
                                style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}
                            />
                            <div className="flex justify-end gap-2">
                                <button
                                    type="button"
                                    onClick={() => setStationDialogOpen(false)}
                                    disabled={savingStation}
                                    className="vora-button-secondary cursor-pointer disabled:opacity-50"
                                >
                                    Cancel
                                </button>
                                <button
                                    type="button"
                                    onClick={handleSaveStation}
                                    disabled={savingStation}
                                    className="vora-button-primary cursor-pointer disabled:opacity-50"
                                >
                                    {savingStation ? 'Saving…' : 'Save'}
                                </button>
                            </div>
                        </div>
                    </Modal>
                </>
            }
        >
            <div className="flex min-h-0 min-w-0 flex-1 flex-col items-center px-8 pb-4 max-md:px-4">
                {panelsOpen ? (
                    <NowPlayingSongBar
                        posterUrl={posterUrl}
                        title={currentMedia.title}
                        subtitle={currentMedia.subtitle}
                        showArt={!(synthOn && synthStyle === 'ring')}
                        fallbackIcon={posterFallback}
                        details={trackDetails && (
                            <div className="flex flex-col items-start gap-1.5 text-left" data-testid="now-playing-track-info">
                                {trackDetails}
                            </div>
                        )}
                    />
                ) : (
                    <>
                        <NowPlayingArtwork
                            artworkKey={currentMedia.id}
                            posterUrl={posterUrl}
                            title={currentMedia.title}
                            subtitle={currentMedia.subtitle}
                            fallbackIcon={posterFallback}
                        />
                        {trackDetails && (
                            <div className="mt-3 flex flex-col items-center gap-1.5 text-center" data-testid="now-playing-track-info">
                                {trackDetails}
                            </div>
                        )}
                    </>
                )}

                {synthOn && (
                    <div data-testid="synth-panel" className={`mt-4 min-h-[140px] w-full max-w-[1180px] ${lyricsOpen ? 'flex-[3]' : 'flex-1'}`}>
                        <SynthVisualizer
                            getAnalyser={getAudioAnalyser}
                            style={synthStyle}
                            palette={synthColors === 'art' ? coverArt.palette : null}
                            cover={coverArt.image}
                        />
                    </div>
                )}

                {lyricsOpen && (
                    <div
                        ref={lyricsScrollRef}
                        data-testid="lyrics-panel"
                        aria-label="Lyrics"
                        tabIndex={plainLyricsOpen ? 0 : undefined}
                        className={`min-h-0 w-full max-w-[640px] overflow-y-auto px-4 ${synthOn ? 'mt-2 min-h-[96px] flex-[2]' : 'mt-6 flex-1'}`}
                        style={synthOn ? { maskImage: LYRICS_FADE, WebkitMaskImage: LYRICS_FADE } : undefined}
                    >
                        {lyricsLoading ? (
                            <div className="py-16 text-center text-sm" style={{ color: 'var(--vora-text-muted)' }}>Loading lyrics…</div>
                        ) : !lyrics ? (
                            <div className="py-16 text-center text-sm" style={{ color: 'var(--vora-text-disabled)' }}>No lyrics found for this track.</div>
                        ) : lyrics.isSynced && parsedLrc.length > 0 ? (
                            <div className="space-y-3 pb-[60vh] pt-6">
                                {parsedLrc.map((line, i) => {
                                    const isActive = i === activeLineIdx;
                                    return (
                                        <div
                                            key={i}
                                            data-line={i}
                                            onClick={() => seek(line.time)}
                                            className={`cursor-pointer rounded px-2 py-1 text-center transition-all ${isActive ? `${synthOn ? 'text-lg' : 'text-2xl'} font-semibold` : synthOn ? 'text-sm' : 'text-base'}`}
                                            style={{ color: isActive ? 'var(--vora-text-primary)' : 'var(--vora-text-muted)' }}
                                        >
                                            {line.text || '♪'}
                                        </div>
                                    );
                                })}
                            </div>
                        ) : (
                            <>
                                {/* Said once, quietly, so the absence of a moving
                                    highlight reads as a kind of lyrics rather than
                                    as sync that has stopped working. */}
                                <div className="pt-4 text-center text-[11px] uppercase tracking-widest" style={{ color: 'var(--vora-text-disabled)' }}>
                                    Not synced to this recording
                                </div>
                                <pre className="whitespace-pre-wrap py-4 text-center font-sans text-base leading-relaxed" style={{ color: 'var(--vora-text-secondary)' }}>{lyrics.plainLyrics || ''}</pre>
                            </>
                        )}
                        {lyrics?.providerName && (
                            <div className="pb-4 text-center text-[10px]" style={{ color: 'var(--vora-text-disabled)' }}>Lyrics via {lyrics.providerName}</div>
                        )}
                    </div>
                )}
            </div>

            {queueOpen && (
                <aside
                    ref={showPlayingSongInQueue}
                    className="flex w-[340px] shrink-0 flex-col max-md:absolute max-md:inset-0 max-md:z-20 max-md:w-full max-md:bg-[var(--vora-bg-surface)]!"
                    style={{ background: 'color-mix(in srgb, var(--vora-bg-surface) 80%, transparent)', borderLeft: '1px solid var(--vora-border-subtle)' }}
                >
                    <div className="flex shrink-0 items-center justify-between gap-2 px-5 py-3" style={{ borderBottom: '1px solid var(--vora-border-subtle)' }}>
                        <span className="text-xs font-semibold uppercase tracking-widest" style={{ color: 'var(--vora-text-muted)' }}>Queue · {queue.length}</span>
                        {queuedSongIds.length > 0 && (
                            <button type="button" onClick={saveQueue} className="vora-pill cursor-pointer rounded-full px-3 py-1 text-xs font-semibold">
                                Save as playlist
                            </button>
                        )}
                    </div>
                    <div className="min-h-0 flex-1 space-y-1 overflow-y-auto p-2">
                        {queue.length === 0 ? (
                            <div className="py-12 text-center text-xs" style={{ color: 'var(--vora-text-disabled)' }}>Queue is empty.</div>
                        ) : queue.map((item, idx) => {
                            const isCurrent = idx === queueIndex;
                            return (
                                <button
                                    key={`${item.id}-${idx}`}
                                    type="button"
                                    aria-current={isCurrent ? 'true' : undefined}
                                    onClick={isCurrent ? togglePlayPause : () => jumpToQueueIndex(idx)}
                                    className="vora-queue-row flex w-full cursor-pointer items-center gap-3 rounded-md p-2 text-left"
                                >
                                    <div
                                        className="h-10 w-10 shrink-0 overflow-hidden rounded"
                                        style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}
                                    >
                                        {item.posterUrl ? <img src={item.posterUrl} alt="" className="h-full w-full object-cover" /> : null}
                                    </div>
                                    <div className="min-w-0 flex-1">
                                        <div className="truncate text-sm font-medium">{item.title}</div>
                                        {item.subtitle && <div className="vora-queue-row-detail truncate text-xs">{item.subtitle}</div>}
                                    </div>
                                    {isCurrent && <span className="flex shrink-0 pr-1"><PlayingBars playing={isPlaying} /></span>}
                                </button>
                            );
                        })}
                    </div>
                </aside>
            )}
        </NowPlayingShell>
    );
}
