import { useCallback, useEffect, useRef, useState } from 'react';
import { musicService, type ArtistTrackVM, type MusicFolderEntryVM, type MusicFolderVM } from '../../../../api/Music/musicService';
import { PlayIcon, ShuffleIcon } from '../../../../components/Client/Primitives/ActionIcons';
import EmptyState from '../../../../components/Client/Primitives/EmptyState';
import MediaCard from '../../../../components/Client/Primitives/MediaCard';
import MediaGrid from '../../../../components/Client/Primitives/MediaGrid';
import { useLoadMoreOnScroll } from '../../../../hooks/useLoadMoreOnScroll';
import { useNowPlaying } from '../../../../hooks/useNowPlaying';
import type { MusicFolderLocation } from './musicNavState';
import MusicTrackRow from './MusicTrackRow';

const FOLDER_PAGE_SIZE = 100;

interface MusicFoldersViewProps {
    location?: MusicFolderLocation;
    serverId?: string;
    refreshKey: number;
    isShuffled: boolean;
    toggleShuffle: () => void;
    playArtistTrackList: (tracks: ArtistTrackVM[], startIndex: number) => void;
    formatDuration: (seconds?: number) => string;
    onOpenFolder: (folder: MusicFolderLocation) => void;
    onMissing: () => void;
}

const songCount = (count: number) => `${count.toLocaleString()} ${count === 1 ? 'song' : 'songs'}`;
const ignoreRow = () => undefined;

function FolderIcon() {
    return (
        <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.5} strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
            <path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z" />
        </svg>
    );
}

export default function MusicFoldersView({
    location,
    serverId,
    refreshKey,
    isShuffled,
    toggleShuffle,
    playArtistTrackList,
    formatDuration,
    onOpenFolder,
    onMissing,
}: MusicFoldersViewProps) {
    const nowPlaying = useNowPlaying(undefined);
    const libraryId = location?.libraryId;
    const path = location?.path ?? '';
    const [folder, setFolder] = useState<MusicFolderVM | null>(null);
    const [tracks, setTracks] = useState<ArtistTrackVM[]>([]);
    const [isLoadingMore, setIsLoadingMore] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const fetchPage = useCallback(
        (skip: number) => musicService.getFolder(libraryId ? { libraryId, path } : undefined, skip, FOLDER_PAGE_SIZE, serverId),
        [libraryId, path, serverId],
    );

    useEffect(() => {
        let cancelled = false;
        fetchPage(0)
            .then(result => {
                if (cancelled) return;
                if (!result) {
                    onMissing();
                    return;
                }
                setError(null);
                setFolder(result);
                setTracks(result.tracks);
            })
            .catch(() => { if (!cancelled) setError('Could not load this folder. Try again in a moment.'); });
        return () => { cancelled = true; };
    }, [fetchPage, refreshKey, onMissing]);

    const loading = useRef(false);
    const hasMore = folder !== null && tracks.length < folder.trackCount;
    const loadMore = async () => {
        if (loading.current) return;
        loading.current = true;
        setIsLoadingMore(true);
        try {
            const next = await fetchPage(tracks.length);
            if (next) {
                setError(null);
                setTracks(current => [...current, ...next.tracks.filter(t => !current.some(c => c.id === t.id))]);
            }
        } catch {
            setError('Could not load more songs. Try again in a moment.');
        } finally {
            loading.current = false;
            setIsLoadingMore(false);
        }
    };
    const loadMoreOnScroll = useLoadMoreOnScroll(hasMore && !error, () => { void loadMore(); });

    const playFolder = async (target: { libraryId: string; path: string }, shuffle: boolean) => {
        try {
            const songs = await musicService.getFolderTracks(target.libraryId, target.path, shuffle, serverId);
            if (songs.length === 0) return;
            setError(null);
            if (isShuffled !== shuffle) toggleShuffle();
            playArtistTrackList(songs, 0);
        } catch {
            setError('Could not play this folder. Try again in a moment.');
        }
    };

    const open = (entry: MusicFolderEntryVM) => onOpenFolder({
        libraryId: entry.libraryId,
        path: entry.path,
        libraryName: entry.path === '' ? entry.name : location?.libraryName,
    });

    if (!folder) {
        return error
            ? <p role="alert" className="py-12 text-center text-sm text-[var(--vora-danger-text)]">{error}</p>
            : <div className="text-[var(--vora-text-muted)] py-12 text-center">Loading folders...</div>;
    }

    if (folder.folders.length === 0 && folder.trackCount === 0) {
        return (
            <EmptyState
                title="No folders yet"
                description="Create a Music library in Server Settings, point it at a folder of audio files, then trigger a scan."
            />
        );
    }

    const playable = folder.libraryId ? { libraryId: folder.libraryId, path: folder.path } : null;

    return (
        <>
            <div className="mb-6 flex flex-wrap items-end justify-between gap-3">
                <div className="min-w-0">
                    <h2 className="text-2xl font-bold text-[var(--vora-text-primary)] [overflow-wrap:anywhere]">{location ? folder.name : 'Folders'}</h2>
                    <p className="text-sm text-[var(--vora-text-muted)]">{songCount(folder.totalTrackCount)}</p>
                </div>
                {playable && (
                    <div className="flex flex-wrap items-center gap-2">
                        <button
                            type="button"
                            onClick={() => { void playFolder(playable, false); }}
                            className="text-sm px-4 py-2 bg-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-hover)] text-[var(--vora-accent-contrast)] font-bold rounded transition-colors cursor-pointer flex items-center gap-2"
                        >
                            <PlayIcon size={16} />
                            Play
                        </button>
                        <button
                            type="button"
                            onClick={() => { void playFolder(playable, true); }}
                            className="text-sm px-4 py-2 bg-[var(--vora-bg-surface)] hover:bg-[var(--vora-bg-raised)] text-[var(--vora-text-primary)] rounded transition-colors cursor-pointer flex items-center gap-2"
                        >
                            <ShuffleIcon size={16} />
                            Shuffle
                        </button>
                    </div>
                )}
            </div>

            {error && <p role="alert" className="mb-4 text-sm text-[var(--vora-danger-text)]">{error}</p>}

            {folder.folders.length > 0 && (
                <MediaGrid size="xs" className="mb-8">
                    {folder.folders.map(entry => (
                        <MediaCard
                            key={`${entry.libraryId}|${entry.path}`}
                            navId={`${entry.libraryId}|${entry.path}`}
                            title={entry.name}
                            captionLines={[songCount(entry.trackCount)]}
                            imageUrl={entry.artworkUrl}
                            placeholderIcon={<FolderIcon />}
                            shape="square"
                            size="xs"
                            fill
                            onClick={() => open(entry)}
                            onPlay={entry.trackCount > 0 ? () => { void playFolder(entry, false); } : undefined}
                        />
                    ))}
                </MediaGrid>
            )}

            {tracks.length > 0 && (
                <div className="space-y-1">
                    {tracks.map((track, index) => (
                        <MusicTrackRow
                            key={track.id}
                            track={track}
                            position={index + 1}
                            onPlay={() => playArtistTrackList(tracks, index)}
                            formatDuration={formatDuration}
                            playing={track.id === nowPlaying.trackId ? { isPlaying: nowPlaying.isPlaying, rowRef: ignoreRow } : undefined}
                        />
                    ))}
                </div>
            )}

            {hasMore && (
                <div ref={loadMoreOnScroll} className="mt-6 flex justify-center">
                    <button
                        type="button"
                        onClick={() => { void loadMore(); }}
                        disabled={isLoadingMore}
                        className="text-sm px-4 py-2 bg-[var(--vora-bg-surface)] hover:bg-[var(--vora-bg-raised)] text-[var(--vora-text-primary)] rounded transition-colors cursor-pointer disabled:cursor-wait disabled:opacity-60"
                    >
                        {isLoadingMore ? 'Loading…' : `Show more (${(folder.trackCount - tracks.length).toLocaleString()} left)`}
                    </button>
                </div>
            )}
        </>
    );
}
