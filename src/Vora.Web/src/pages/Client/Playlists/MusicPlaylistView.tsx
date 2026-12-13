import type { ReactNode } from 'react';
import type { PlaylistDetailsVM } from '../../../api/Collections/playlistService';
import PlaylistCover from '../../../components/Collections/PlaylistCover';
import AddToPlaylistButton from '../../../components/Collections/AddToPlaylistButton';
import ContentRatingBadge from '../../../components/Media/ContentRatingBadge';
import TrackListeners from '../../../components/Media/TrackListeners';
import { useState } from 'react';
import { reorderListProps, reorderRowProps, type TouchReorder } from '../../../hooks/useTouchReorder';
import { useScrollIntoViewOnce } from '../../../hooks/useScrollIntoViewOnce';
import type { MusicResumePoint } from '../../../hooks/useMusicResumePoint';
import ResumeHereLabel from '../../../components/Music/ResumeHereLabel';
import ListPlayButton from '../../../components/Music/ListPlayButton';
import PlayingBars from '../../../components/Music/PlayingBars';
import { useNowPlaying, useScrollToPlaying } from '../../../hooks/useNowPlaying';

// A music playlist laid out like an album: its own cover, name and length at
// the top, and a numbered list where clicking a song plays from there.
//
// The film layout it used before headlined whichever item was selected, so the
// page's title was a song's name rather than the playlist's, and it carried
// watched checkmarks, Unwatch All and View Details - none of which mean
// anything for a song.
interface MusicPlaylistViewProps {
    playlist: PlaylistDetailsVM;
    canEdit: boolean;
    headerActions: ReactNode;
    onPlay: (startIndex: number, shuffle: boolean) => void;
    // Into the player's queue without replacing it: one song (its index) or the
    // whole playlist (null), straight after the current song or at the end.
    onQueue: (index: number | null, next: boolean) => void;
    onRemove: (itemId: string) => void;
    draggedIndex: number | null;
    onDragStart: (e: React.DragEvent, index: number) => void;
    onDragOver: (e: React.DragEvent) => void;
    onDrop: (e: React.DragEvent, index: number) => void;
    touchReorder: TouchReorder;
    // The song this playlist was last left on: marked, scrolled to when the
    // page was opened from Continue Listening, and continued from its place
    // when picked.
    resume?: MusicResumePoint | null;
    focusResume?: boolean;
    onResume?: (index: number) => void;
    onResumeQueue?: () => void;
}

const formatDuration = (s?: number): string => {
    if (!s || s <= 0) return '';
    return `${Math.floor(s / 60)}:${Math.floor(s % 60).toString().padStart(2, '0')}`;
};

const formatTotal = (seconds: number): string => {
    const minutes = Math.round(seconds / 60);
    if (minutes < 60) return `${minutes} min`;
    return `${Math.floor(minutes / 60)} hr ${minutes % 60} min`;
};

export default function MusicPlaylistView({
    playlist, canEdit, headerActions, onPlay, onQueue, onRemove, draggedIndex, onDragStart, onDragOver, onDrop, touchReorder,
    resume, focusResume = false, onResume, onResumeQueue,
}: MusicPlaylistViewProps) {
    const [menuFor, setMenuFor] = useState<number | null>(null);
    const tracks = playlist.items;
    const resumeIndex = resume ? tracks.findIndex(t => t.mediaItemId === resume.trackId) : -1;
    const scrollToResume = useScrollIntoViewOnce(focusResume);
    const nowPlaying = useNowPlaying({ type: 'Playlist', id: playlist.id });
    const scrollToPlaying = useScrollToPlaying(nowPlaying);
    const totalSeconds = tracks.reduce((sum, t) => sum + (t.durationSeconds ?? 0), 0);
    const summary = [
        `${tracks.length} ${tracks.length === 1 ? 'song' : 'songs'}`,
        totalSeconds > 0 ? formatTotal(totalSeconds) : null,
    ].filter(Boolean).join(' • ');

    return (
        <div data-music-list="">
            <div data-music-list-header="" className="mb-10 flex flex-col items-center gap-6 sm:flex-row sm:items-end md:sticky md:top-0 md:z-20 md:mb-6 md:border-b md:border-[var(--vora-border-subtle)] md:bg-[var(--vora-bg-canvas)] md:py-4">
                <div className="w-44 shrink-0 sm:w-56">
                    <PlaylistCover imageUrl={playlist.imageUrl} posterUrls={playlist.posterUrls} shape="square" />
                </div>
                <div className="min-w-0 flex-1 text-center sm:text-left">
                    <div className="mb-1 text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">Playlist</div>
                    <h1 className="text-3xl font-bold text-[var(--vora-text-primary)] sm:text-5xl">{playlist.name}</h1>
                    {playlist.description && (
                        <p className="mt-2 max-w-3xl text-sm text-[var(--vora-text-secondary)]">{playlist.description}</p>
                    )}
                    <p className="mt-2 text-sm text-[var(--vora-text-muted)]">{summary}</p>
                    <div className="mt-4 flex flex-wrap items-center justify-center gap-3 sm:justify-start">
                        {tracks.length > 0 && (
                            <>
                                <ListPlayButton
                                    source={{ type: 'Playlist', id: playlist.id }}
                                    resume={resume}
                                    onPlay={() => onPlay(0, false)}
                                    onResume={onResumeQueue}
                                    className="vora-button-primary flex cursor-pointer items-center gap-2 rounded px-5 py-2 text-sm font-bold"
                                />
                                <button
                                    type="button"
                                    onClick={() => onPlay(0, true)}
                                    className="vora-pill flex cursor-pointer items-center gap-2 rounded px-4 py-2 text-sm font-semibold"
                                >
                                    <svg className="h-4 w-4" fill="none" stroke="currentColor" strokeWidth={2} viewBox="0 0 24 24" aria-hidden="true"><path strokeLinecap="round" strokeLinejoin="round" d="M16 3h5v5M4 20L21 3M21 16v5h-5M15 15l6 6M4 4l5 5" /></svg>
                                    Shuffle
                                </button>
                                <button type="button" onClick={() => onQueue(null, true)} className="vora-pill cursor-pointer rounded px-4 py-2 text-sm font-semibold">
                                    Play next
                                </button>
                                <button type="button" onClick={() => onQueue(null, false)} className="vora-pill cursor-pointer rounded px-4 py-2 text-sm font-semibold">
                                    Add to queue
                                </button>
                            </>
                        )}
                        {headerActions}
                    </div>
                </div>
            </div>

            {tracks.length === 0 ? (
                <div className="rounded-lg border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] py-12 text-center text-sm text-[var(--vora-text-muted)]">
                    {canEdit
                        ? 'No songs yet. Add them with the playlist button beside any song.'
                        : 'Nothing in this playlist is available to you right now.'}
                </div>
            ) : (
                <ol {...reorderListProps} className="space-y-1">
                    {tracks.map((track, index) => {
                        const isCurrent = track.mediaItemId === nowPlaying.trackId;
                        return (
                        <li
                            key={track.id}
                            {...reorderRowProps(index)}
                            style={touchReorder.rowStyle(index)}
                            draggable={canEdit}
                            onDragStart={canEdit ? e => onDragStart(e, index) : undefined}
                            onDragOver={canEdit ? onDragOver : undefined}
                            onDrop={canEdit ? e => onDrop(e, index) : undefined}
                            ref={element => {
                                if (index === resumeIndex) scrollToResume(element);
                                if (isCurrent) scrollToPlaying(element);
                            }}
                            onClick={() => { if (index === resumeIndex && onResume) onResume(index); else onPlay(index, false); }}
                            aria-current={isCurrent || index === resumeIndex ? 'true' : undefined}
                            className={`vora-row-interactive group flex cursor-pointer items-center gap-3 rounded border p-2 transition-all max-md:gap-2 max-md:px-1 ${index === resumeIndex || isCurrent ? 'border-[var(--vora-accent-500)]' : 'border-transparent'} ${isCurrent ? 'bg-[color-mix(in_srgb,var(--vora-accent-500)_10%,transparent)]' : ''} ${draggedIndex === index ? 'opacity-50' : ''}`}
                        >
                            {canEdit && (
                                <span
                                    {...touchReorder.handleProps(index)}
                                    onClick={e => e.stopPropagation()}
                                    aria-hidden="true"
                                    className="hidden shrink-0 touch-none items-center text-[var(--vora-text-muted)] pointer-coarse:flex"
                                >
                                    <svg className="h-5 w-5" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M4 8h16M4 16h16" /></svg>
                                </span>
                            )}
                            <div className="flex w-6 shrink-0 justify-end text-sm tabular-nums text-[var(--vora-text-muted)] group-hover:text-[var(--vora-accent-text)] sm:w-8">
                                {isCurrent ? <PlayingBars playing={nowPlaying.isPlaying} /> : index + 1}
                            </div>
                            <div className="h-10 w-10 shrink-0 overflow-hidden rounded border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-canvas)]">
                                {track.albumArtworkUrl && <img src={track.albumArtworkUrl} alt="" className="h-full w-full object-cover" />}
                            </div>
                            <div className="min-w-0 flex-1">
                                <div className={`flex min-w-0 items-center gap-2 text-sm ${isCurrent ? 'font-semibold text-[var(--vora-accent-text)]' : 'text-[var(--vora-text-primary)]'}`}>
                                    <span className="truncate">{track.title}</span>
                                    <ContentRatingBadge rating={track.contentRating} />
                                </div>
                                <div className="truncate text-xs text-[var(--vora-text-muted)]">
                                    {[track.artistName, track.albumTitle].filter(Boolean).join(' — ')}
                                </div>
                                {index === resumeIndex && resume && <ResumeHereLabel positionSeconds={resume.positionSeconds} />}
                            </div>
                            <TrackListeners listeners={track.globalListeners} source={track.popularitySource} />
                            <AddToPlaylistButton mediaId={track.mediaItemId} title={track.title} />
                            <div className="relative shrink-0" onClick={e => e.stopPropagation()}>
                                <button
                                    type="button"
                                    onClick={() => setMenuFor(menuFor === index ? null : index)}
                                    aria-label={`Queue options for ${track.title}`}
                                    aria-haspopup="menu"
                                    aria-expanded={menuFor === index}
                                    className="vora-icon-button cursor-pointer rounded-full p-1.5 text-[var(--vora-text-muted)]"
                                >
                                    <svg className="h-4 w-4" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><circle cx="5" cy="12" r="1.8" /><circle cx="12" cy="12" r="1.8" /><circle cx="19" cy="12" r="1.8" /></svg>
                                </button>
                                {menuFor === index && (
                                    <>
                                        <div className="fixed inset-0 z-40" onClick={() => setMenuFor(null)} />
                                        <div
                                            role="menu"
                                            className="absolute right-0 z-50 mt-1 w-40 overflow-hidden rounded-lg"
                                            style={{ background: 'var(--vora-bg-raised)', border: '1px solid var(--vora-border-strong)', boxShadow: 'var(--vora-shadow-lg)' }}
                                        >
                                            <button type="button" role="menuitem" onClick={() => { onQueue(index, true); setMenuFor(null); }} className="vora-row-interactive block w-full cursor-pointer px-3 py-2 text-left text-sm text-[var(--vora-text-primary)]">Play next</button>
                                            <button type="button" role="menuitem" onClick={() => { onQueue(index, false); setMenuFor(null); }} className="vora-row-interactive block w-full cursor-pointer px-3 py-2 text-left text-sm text-[var(--vora-text-primary)]">Add to queue</button>
                                        </div>
                                    </>
                                )}
                            </div>
                            <div className="w-12 shrink-0 text-right text-xs tabular-nums text-[var(--vora-text-muted)] max-md:w-9">{formatDuration(track.durationSeconds)}</div>
                            {canEdit && (
                                <button
                                    type="button"
                                    onClick={e => { e.stopPropagation(); onRemove(track.id); }}
                                    aria-label={`Remove ${track.title} from the playlist`}
                                    title="Remove from playlist"
                                    className="vora-icon-button shrink-0 cursor-pointer rounded-full p-1.5 text-[var(--vora-text-muted)] hover:text-[var(--vora-danger-500)]"
                                >
                                    <svg className="h-4 w-4" fill="none" stroke="currentColor" strokeWidth={2} viewBox="0 0 24 24" aria-hidden="true"><path strokeLinecap="round" strokeLinejoin="round" d="M6 18L18 6M6 6l12 12" /></svg>
                                </button>
                            )}
                        </li>
                        );
                    })}
                </ol>
            )}
        </div>
    );
}
