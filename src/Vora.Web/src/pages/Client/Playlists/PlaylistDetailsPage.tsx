import { useEffect, useState, useCallback } from 'react';
import ContentRatingBadge from '../../../components/Media/ContentRatingBadge';
import { useParams, useNavigate } from 'react-router-dom';
import { playlistService, type PlaylistDetailsVM, type PlaylistItemVM } from '../../../api/Collections/playlistService';
import { mediaService } from '../../../api/Media/mediaService';
import { musicService } from '../../../api/Music/musicService';
import { usePlayer } from '../../../contexts/usePlayer';
import { streamingService } from '../../../api/Streaming/streamingService';
import { serverVault } from '../../../utils/serverVault';
import { useDialog } from '../../../dialogs';
import { audioQualityStore } from '../../../utils/audioQuality';
import CinematicBackdrop from '../../../components/Client/Primitives/CinematicBackdrop';
import { StorageKeys } from '../../../utils/storageKeys';
import { isAxiosError } from 'axios';
import { PlaylistSharingControls, PlaylistUnavailable, SavedCopyBanner, type SavedCopyState } from './PlaylistSharing';
import MusicPlaylistView from './MusicPlaylistView';
import PlaylistCover from '../../../components/Collections/PlaylistCover';
import { seasonEpisodeLabel, seasonName } from '../../../utils/seasonLabel';
import { reorderListProps, reorderRowProps, useTouchReorder } from '../../../hooks/useTouchReorder';
import { mediaMenuTarget } from '../../../components/Media/ItemMenu/mediaItemMenu';
import MediaMenuArea from '../../../components/Media/ItemMenu/MediaMenuArea';
import { useMusicResumePoint } from '../../../hooks/useMusicResumePoint';
import { useResumeMusic } from '../../../hooks/useResumeMusic';
import { resumeStart } from '../../../utils/musicResume';

// Hosted inside the Music tab, a music playlist opens like a mix does: the tab
// supplies the id and the way back (the Playlists or For You list it came from),
// and keeps the breadcrumb, so nothing here navigates away.
export interface EmbeddedPlaylistHost {
    playlistId: string;
    savedCopy: boolean;
    focusResume?: boolean;
    onLoaded: (name: string) => void;
    onDeleted: () => void;
    onOpenCopy: (copyId: string) => void;
    onMissing: () => void;
}

export default function PlaylistDetailsPage({ host }: { host?: EmbeddedPlaylistHost } = {}) {
    const dialog = useDialog();
    const { serverId, id: routeId } = useParams<{ serverId?: string, id: string }>();
    const id = host?.playlistId ?? routeId;
    const navigate = useNavigate();
    const { playMedia, playQueue, isShuffled, toggleShuffle, playNext, addToQueue } = usePlayer();

    const formatTrackDuration = (s?: number): string => {
        if (!s || s <= 0) return '';
        const m = Math.floor(s / 60);
        const sec = Math.floor(s % 60);
        return `${m}:${sec.toString().padStart(2, '0')}`;
    };

    const [playlist, setPlaylist] = useState<PlaylistDetailsVM | null>(null);
    const [selectedItem, setSelectedItem] = useState<PlaylistItemVM | null>(null);
    const [loading, setLoading] = useState(true);
    const [draggedIndex, setDraggedIndex] = useState<number | null>(null);
    const [unavailable, setUnavailable] = useState(false);
    const resumePoint = useMusicResumePoint('Playlist', playlist?.mediaType === 'Music' ? id : undefined, serverId);
    const resumeMusic = useResumeMusic(serverId);

    const [isEditModalOpen, setIsEditModalOpen] = useState(false);
    const [editName, setEditName] = useState('');
    const [editDescription, setEditDescription] = useState('');
    const [coverBusy, setCoverBusy] = useState(false);

    const loadPlaylist = useCallback(async () => {
        if (!id) return;
        try {
            const data = await playlistService.getPlaylist(id, serverId);
            setPlaylist(data);
            if (data.items.length > 0) {
                const firstUnwatched = data.mediaType === 'Music'
                    ? data.items[0]
                    : data.items.find(i => !i.isPlayed) || data.items[0];

                setSelectedItem(prev => {
                    if (prev) {
                        const stillExists = data.items.find(i => i.id === prev.id);
                        if (stillExists) return stillExists;
                    }
                    return firstUnwatched;
                });
            } else {
                setSelectedItem(null);
            }
        } catch (e) {
            // 404 is deleted, unshared or never existed — all the same to a viewer.
            if (isAxiosError(e) && e.response?.status === 404) setUnavailable(true);
            else console.error(e);
        } finally {
            setLoading(false);
        }
    }, [id, serverId]);

    const handleToggleShared = async (next: boolean) => {
        if (!playlist) return;
        try {
            await playlistService.setShared(playlist.id, next, serverId);
            setPlaylist(prev => prev ? { ...prev, isShared: next } : prev);
        } catch {
            await dialog.alert(next ? 'Could not share this playlist.' : 'Could not stop sharing this playlist.');
        }
    };

    // The copy is the viewer's own and starts unshared. Opened straight away,
    // with state that shows a confirmation there rather than a toast here.
    const handleSaveCopy = async () => {
        if (!playlist) return;
        try {
            const { id: copyId } = await playlistService.copy(playlist.id, serverId);
            if (host) {
                host.onOpenCopy(copyId);
                return;
            }
            const state: SavedCopyState = { savedCopy: true };
            navigate(serverId ? `/server/${serverId}/playlist/${copyId}` : `/playlist/${copyId}`, { state });
        } catch {
            await dialog.alert('Could not save a copy. The playlist may no longer be shared.');
        }
    };

    useEffect(() => { loadPlaylist(); }, [loadPlaylist]);

    const reportName = host?.onLoaded;
    const playlistName = playlist?.name;
    useEffect(() => {
        if (playlistName) reportName?.(playlistName);
    }, [playlistName, reportName]);

    const handleDragStart = (e: React.DragEvent, index: number) => {
        setDraggedIndex(index);
        e.dataTransfer.effectAllowed = "move";
    };

    const handleDragOver = (e: React.DragEvent) => {
        e.preventDefault();
        e.dataTransfer.dropEffect = "move";
    };

    const moveItem = async (from: number, to: number) => {
        if (from === to || !playlist) return;

        const newItems = [...playlist.items];
        const [movedItem] = newItems.splice(from, 1);
        newItems.splice(to, 0, movedItem);

        newItems.forEach((item, idx) => item.order = idx);
        setPlaylist({ ...playlist, items: newItems });

        try {
            await playlistService.reorderPlaylist(playlist.id, newItems.map(i => i.id), serverId);
        } catch {
            await dialog.alert("Failed to save new order.");
            loadPlaylist();
        }
    };

    const handleDrop = async (e: React.DragEvent, dropIndex: number) => {
        e.preventDefault();
        const from = draggedIndex;
        setDraggedIndex(null);
        if (from !== null) await moveItem(from, dropIndex);
    };

    const touch = useTouchReorder((from, to) => { void moveItem(from, to); });

    const handleMarkAllUnwatched = async () => {
        if (!playlist || !await dialog.confirm("Mark all items in this playlist as unwatched?")) return;
        await playlistService.markAllUnplayed(playlist.id, serverId);
        loadPlaylist();
    };

    const handleRemoveItem = async (itemId: string) => {
        if (!playlist || !await dialog.confirm("Remove this item?")) return;
        await playlistService.removeFromPlaylist(playlist.id, itemId, serverId);
        loadPlaylist();
    };

    const handleTogglePlayed = async (e: React.MouseEvent, mediaId: string, currentIsPlayed: boolean) => {
        e.stopPropagation();
        try {
            await mediaService.markAsPlayed(mediaId, !currentIsPlayed, serverId);
            loadPlaylist();
        } catch (error) {
            console.error("Failed to toggle played state", error);
            await dialog.alert("Failed to update play state.");
        }
    };

    // Plays the playlist's songs from one of them. Shuffle is the player's own
    // mode, switched to match the button pressed so Play after Shuffle plays in
    // order again.
    const trackPlayables = () => {
        if (!playlist) return [];
        const server = serverId ? serverVault.getServer(serverId) : serverVault.getActiveServer();
        const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
        return playlist.items.filter(i => i.type === 'Track').map(t => ({
            id: t.mediaItemId,
            title: t.title,
            subtitle: t.artistName && t.albumTitle ? `${t.artistName} — ${t.albumTitle}` : (t.albumTitle ?? playlist.name),
            posterUrl: t.albumArtworkUrl,
            streamUrl: musicService.getTrackStreamUrl(t.mediaItemId, baseUrl, audioQualityStore.get()),
            serverId: server?.id,
            container: 'audio' as const,
            playbackContextType: 'Music' as const,
            musicSource: { type: 'Playlist' as const, id: playlist.id }
        }));
    };

    const queueTracks = (index: number | null, next: boolean) => {
        const all = trackPlayables();
        const items = index === null ? all : all.slice(index, index + 1);
        if (items.length === 0) return;
        if (next) playNext(items);
        else addToQueue(items);
    };

    const playTracks = (startIndex: number, shuffle: boolean, startPosition?: number) => {
        const queue = trackPlayables();
        if (queue.length === 0) return;
        if (shuffle !== isShuffled) toggleShuffle();
        playQueue(queue, Math.max(0, Math.min(startIndex, queue.length - 1)), startPosition);
    };

    const resumeTrack = (index: number) => playTracks(index, false, resumeStart(resumePoint?.positionSeconds));

    const handlePlay = async () => {
        if (!selectedItem) return;

        if (selectedItem.type === 'Track' && playlist) {
            const trackItems = playlist.items.filter(i => i.type === 'Track');
            playTracks(Math.max(0, trackItems.findIndex(i => i.id === selectedItem.id)), false);
            return;
        }

        const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';

        let targetMediaId = selectedItem.mediaItemId;
        let startPos = selectedItem.resumePositionSeconds || 0;
        let playTitle = selectedItem.title;
        let playSubtitle = selectedItem.type === 'Episode' && selectedItem.seasonNumber != null && selectedItem.episodeNumber != null
            ? `${seasonEpisodeLabel(selectedItem.seasonNumber, selectedItem.episodeNumber)} - ${selectedItem.tvShowTitle}`
            : playlist?.name;

        if (selectedItem.type === 'Season') {
            try {
                const seasonData = await mediaService.getSeason(selectedItem.mediaItemId, serverId);
                if (!seasonData.episodes || seasonData.episodes.length === 0) {
                    await dialog.alert("This season has no episodes to play.");
                    return;
                }

                const firstUnwatched = seasonData.episodes.find(e => !e.isPlayed) || seasonData.episodes[0];

                targetMediaId = firstUnwatched.id;
                startPos = firstUnwatched.resumePositionSeconds || 0;
                playTitle = firstUnwatched.title;
                playSubtitle = `${seasonEpisodeLabel(seasonData.seasonNumber, firstUnwatched.episodeNumber)} - ${seasonData.tvShowTitle}`;
            } catch (error) {
                console.error("Failed to load season episodes", error);
                await dialog.alert("Failed to resolve episodes for this season.");
                return;
            }
        }

        try {
            const session = await streamingService.startSession(targetMediaId, deviceId, startPos, undefined, undefined, undefined, serverId);
            playMedia({
                id: targetMediaId,
                title: playTitle,
                subtitle: playSubtitle,
                posterUrl: selectedItem.posterUrl,
                backgroundUrl: selectedItem.backgroundUrl,
                ...session,
                serverId: serverId ?? serverVault.getActiveServerId() ?? undefined,
                startPosition: startPos,
                playbackContextType: 'playlist',
                playbackContextId: playlist?.id
            });
        } catch {
            await dialog.alert("Failed to start playback.");
        }
    };

    if (loading) return <div className="p-12 text-center text-[var(--vora-text-muted)] mt-16">Loading playlist...</div>;
    if (unavailable || !playlist) return <PlaylistUnavailable backTo={serverId ? `/server/${serverId}/playlists` : '/playlists'} onBack={host?.onMissing} />;

    // Someone else's shared playlist is read-only here. The server enforces it —
    // every edit answers 404 to anyone but the owner — so this only stops the
    // page offering controls that would fail.
    const canEdit = playlist.isOwner;

    const inProgress = selectedItem && selectedItem.resumePositionSeconds > 0 && !selectedItem.isPlayed;

    const totalMinutes = playlist.items.reduce((acc, item) => acc + (item.durationMinutes || 0), 0);
    const totalDurationFormatted = totalMinutes > 0 ? `${Math.floor(totalMinutes / 60)}h ${totalMinutes % 60}m` : '';

    const handleDeletePlaylist = async () => {
        if (!playlist || !await dialog.confirm(`Are you absolutely sure you want to delete "${playlist.name}"?`)) return;
        try {
            await playlistService.deletePlaylist(playlist.id, serverId);
            if (host) host.onDeleted();
            else navigate(serverId ? `/server/${serverId}/playlists` : '/playlists');
        } catch {
            await dialog.alert("Failed to delete playlist.");
        }
    };

    const handleOpenEdit = () => {
        if (!playlist) return;
        setEditName(playlist.name);
        setEditDescription(playlist.description || '');
        setIsEditModalOpen(true);
    };

    const handleCoverUpload = async (e: React.ChangeEvent<HTMLInputElement>) => {
        const file = e.target.files?.[0];
        e.target.value = '';
        if (!file || !playlist) return;
        setCoverBusy(true);
        try {
            const url = await playlistService.uploadImage(playlist.id, file, serverId);
            setPlaylist(prev => prev ? { ...prev, imageUrl: url } : prev);
        } catch {
            await dialog.alert('Could not use that image. Choose a PNG, JPEG or WebP image up to 10 MB.');
        } finally {
            setCoverBusy(false);
        }
    };

    const handleCoverRemove = async () => {
        if (!playlist) return;
        setCoverBusy(true);
        try {
            await playlistService.removeImage(playlist.id, serverId);
            setPlaylist(prev => prev ? { ...prev, imageUrl: null } : prev);
        } catch {
            await dialog.alert('Could not remove the cover.');
        } finally {
            setCoverBusy(false);
        }
    };

    const handleSaveEdit = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!playlist || !editName.trim()) return;

        try {
            await playlistService.updatePlaylist(playlist.id, editName, editDescription, serverId);
            setIsEditModalOpen(false);
            loadPlaylist();
        } catch {
            await dialog.alert("Failed to update playlist.");
        }
    };

    const headerActions = (
        <div className="flex items-center gap-2">
                                <PlaylistSharingControls
                                    isOwner={playlist.isOwner}
                                    isShared={playlist.isShared}
                                    ownerName={playlist.ownerName}
                                    onToggleShared={handleToggleShared}
                                    onSaveCopy={handleSaveCopy}
                                />
                                {canEdit && (<>
                                <button onClick={handleOpenEdit} className="p-1.5 rounded-md text-[var(--vora-text-muted)] hover:text-[var(--vora-text-primary)] hover:bg-[var(--vora-bg-sunken)] transition-colors cursor-pointer" title="Edit Playlist">
                                    <svg className="w-5 h-5" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M15.232 5.232l3.536 3.536m-2.036-5.036a2.5 2.5 0 113.536 3.536L6.5 21.036H3v-3.572L16.732 3.732z" /></svg>
                                </button>
                                <button onClick={handleDeletePlaylist} className="p-1.5 rounded-md text-[var(--vora-text-muted)] hover:text-[var(--vora-danger-500)] hover:bg-[var(--vora-bg-sunken)] transition-colors cursor-pointer" title="Delete Playlist">
                                    <svg className="w-5 h-5" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16" /></svg>
                                </button>
                                </>)}
        </div>
    );

    // A playlist of songs gets the album-style layout. Mixed playlists that
    // hold only songs count too; anything with a film or episode in it keeps
    // the film layout, which is built around one selected item.
    const isMusic = playlist.mediaType === 'Music'
        || (playlist.items.length > 0 && playlist.items.every(i => i.type === 'Track'));

    const editModal = isEditModalOpen && (
        <div className="fixed inset-0 z-[200] flex items-center justify-center bg-[var(--vora-bg-overlay)] backdrop-blur-sm p-4">
            <div className="bg-[var(--vora-bg-raised)] border border-[var(--vora-border-subtle)] rounded-xl shadow-[var(--vora-shadow-overlay)] max-w-md w-full p-6">
                <h2 className="text-2xl font-bold text-[var(--vora-text-primary)] mb-6">Edit Playlist</h2>

                <div className="mb-5 flex items-center gap-4">
                    <div className="w-24 shrink-0">
                        <PlaylistCover imageUrl={playlist.imageUrl} posterUrls={playlist.posterUrls} shape={isMusic ? 'square' : 'poster'} className="shadow-none" />
                    </div>
                    <div className="min-w-0 flex-1 space-y-2">
                        <div className="text-sm font-bold text-[var(--vora-text-muted)]">Cover</div>
                        <p className="text-xs text-[var(--vora-text-muted)]">
                            {playlist.imageUrl ? 'Your own image.' : 'Made from the artwork of the first items.'}
                        </p>
                        <div className="flex flex-wrap gap-2">
                            <label className={`vora-pill cursor-pointer rounded-full px-3 py-1.5 text-xs font-semibold ${coverBusy ? 'pointer-events-none opacity-60' : ''}`}>
                                {coverBusy ? 'Saving…' : 'Upload image'}
                                <input type="file" accept="image/png,image/jpeg,image/webp" className="hidden" onChange={handleCoverUpload} disabled={coverBusy} />
                            </label>
                            {playlist.imageUrl && (
                                <button type="button" onClick={handleCoverRemove} disabled={coverBusy} className="vora-pill cursor-pointer rounded-full px-3 py-1.5 text-xs font-semibold disabled:opacity-60">
                                    Use the playlist's artwork
                                </button>
                            )}
                        </div>
                    </div>
                </div>

                <form onSubmit={handleSaveEdit} className="space-y-4">
                    <div>
                        <label className="block text-sm font-bold text-[var(--vora-text-muted)] mb-2">Name</label>
                        <input
                            autoFocus
                            required
                            type="text"
                            value={editName}
                            onChange={e => setEditName(e.target.value)}
                            className="w-full bg-[var(--vora-bg-canvas)] border border-[var(--vora-border-subtle)] rounded-md p-3 text-[var(--vora-text-primary)] outline-none focus:border-[var(--vora-accent-500)]"
                        />
                    </div>

                    <div>
                        <label className="block text-sm font-bold text-[var(--vora-text-muted)] mb-2">Description</label>
                        <textarea
                            value={editDescription}
                            onChange={e => setEditDescription(e.target.value)}
                            className="w-full bg-[var(--vora-bg-canvas)] border border-[var(--vora-border-subtle)] rounded-md p-3 text-[var(--vora-text-primary)] outline-none focus:border-[var(--vora-accent-500)] min-h-[100px] resize-none"
                        />
                    </div>

                    <div className="flex justify-end gap-3 mt-8 pt-4 border-t border-[var(--vora-border-subtle)]">
                        <button
                            type="button"
                            onClick={() => setIsEditModalOpen(false)}
                            className="px-4 py-2 rounded text-[var(--vora-text-secondary)] hover:bg-[var(--vora-bg-raised)] transition-colors cursor-pointer"
                        >
                            Cancel
                        </button>
                        <button
                            type="submit"
                            className="px-6 py-2 bg-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-hover)] text-[var(--vora-text-primary)] font-bold rounded shadow-[var(--vora-shadow-lg)] transition-colors cursor-pointer"
                        >
                            Save Changes
                        </button>
                    </div>
                </form>
            </div>
        </div>
    );

    if (isMusic) {
        return (
            <div className={host ? 'relative pb-16' : 'relative min-h-full pb-16'}>
                <div className={host ? 'relative z-10 w-full' : 'relative z-10 mx-auto w-full max-w-7xl flex-1 px-4 pt-8 sm:px-12'}>
                    <SavedCopyBanner saved={host?.savedCopy} />
                    <MusicPlaylistView
                        playlist={playlist}
                        canEdit={canEdit}
                        headerActions={headerActions}
                        onPlay={playTracks}
                        resume={resumePoint}
                        focusResume={host?.focusResume ?? false}
                        onResume={resumeTrack}
                        onResumeQueue={() => { if (id) resumeMusic({ source: 'Playlist', sourceId: id }).catch(err => console.error('Failed to continue listening', err)); }}
                        onQueue={queueTracks}
                        onRemove={handleRemoveItem}
                        draggedIndex={draggedIndex}
                        onDragStart={handleDragStart}
                        onDragOver={handleDragOver}
                        onDrop={handleDrop}
                        touchReorder={touch}
                    />
                </div>
                {editModal}
            </div>
        );
    }

    return (
        <div className={host ? 'relative pb-16' : 'relative min-h-full pb-16'}>

            <div className="absolute inset-x-0 top-0 z-0">
                <CinematicBackdrop src={selectedItem?.backgroundUrl} intensity="detail" parallax transitionKey={selectedItem?.id} />
            </div>

            <div className={host ? 'relative z-10 w-full' : 'relative z-10 mx-auto w-full max-w-7xl flex-1 px-12 max-md:px-4 pt-8'}>
                <SavedCopyBanner saved={host?.savedCopy} />

                <div className="flex flex-col md:flex-row gap-10 mb-16 max-md:gap-5 max-md:mb-10">
                    <div className="w-64 shrink-0 relative max-md:w-36">
                        <div className={`${selectedItem?.type === 'Track' ? 'aspect-square' : 'aspect-[2/3]'} rounded-lg overflow-hidden shadow-[var(--vora-shadow-overlay)] border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] relative`}>
                            {(selectedItem?.type === 'Track' ? selectedItem.albumArtworkUrl : selectedItem?.posterUrl) ? (
                                <img src={selectedItem?.type === 'Track' ? selectedItem.albumArtworkUrl : selectedItem?.posterUrl} alt="" className="w-full h-full object-cover" />
                            ) : (
                                <div className="w-full h-full flex items-center justify-center text-[var(--vora-text-muted)]">{selectedItem?.type === 'Track' ? <svg className="w-16 h-16" fill="currentColor" viewBox="0 0 24 24"><path d="M12 3v10.55c-.59-.34-1.27-.55-2-.55-2.21 0-4 1.79-4 4s1.79 4 4 4 4-1.79 4-4V7h4V3h-6z" /></svg> : 'No Image'}</div>
                            )}
                            {selectedItem?.isPlayed && (
                                <div className="absolute top-2 right-2 bg-[color-mix(in_srgb,var(--vora-bg-canvas)_60%,transparent)] backdrop-blur-sm rounded-full p-1 shadow-[var(--vora-shadow-lg)] border border-[color-mix(in_srgb,var(--vora-text-primary)_10%,transparent)]">
                                    <svg className="w-5 h-5 text-[var(--vora-text-primary)]" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={3} d="M5 13l4 4L19 7" /></svg>
                                </div>
                            )}

                            {inProgress && selectedItem.durationMinutes && (
                                <div className="absolute bottom-0 left-0 right-0 h-1.5 bg-[var(--vora-bg-sunken)] z-10">
                                    <div className="h-full bg-[var(--vora-accent-500)]" style={{ width: `${(selectedItem.resumePositionSeconds / (selectedItem.durationMinutes * 60)) * 100}%` }}></div>
                                </div>
                            )}
                        </div>
                    </div>

                    <div className="flex-1 pt-0">
                        <div className="flex items-center justify-between mb-1 max-md:flex-wrap max-md:gap-2">
                            <h2 className="text-xl font-bold text-[var(--vora-accent-500)] tracking-wider uppercase flex items-center gap-3 max-md:flex-wrap max-md:gap-x-2 max-md:gap-y-0 max-md:text-lg">
                                {playlist.name}
                                <span className="text-[var(--vora-text-muted)] text-sm font-medium tracking-normal normal-case">
                                    ({playlist.items.length} items {totalDurationFormatted ? `• ${totalDurationFormatted}` : ''})
                                </span>
                            </h2>

                            {headerActions}
                        </div>

                        {playlist.description && (
                            <p className="text-[var(--vora-text-muted)] text-sm mb-4 max-w-3xl">{playlist.description}</p>
                        )}

                        <h1 className="text-[2.75rem] leading-tight font-bold text-[var(--vora-text-primary)] drop-shadow-[0_4px_4px_color-mix(in_srgb,var(--vora-bg-canvas)_70%,transparent)] mb-1 max-md:text-3xl">
                            {selectedItem?.type === 'Episode' || selectedItem?.type === 'Season'
                                ? selectedItem.tvShowTitle
                                : selectedItem?.title || "Empty Playlist"}
                        </h1>

                        {(selectedItem?.type === 'Episode' || selectedItem?.type === 'Season') && (
                            <h2 className="text-2xl font-bold text-[var(--vora-text-secondary)] mb-5 max-md:text-xl">{selectedItem.title}</h2>
                        )}

                        {selectedItem?.type === 'Track' && (
                            <h2 className="text-2xl font-bold text-[var(--vora-text-secondary)] mb-5 max-md:text-xl">
                                {selectedItem.artistName ? `${selectedItem.artistName}${selectedItem.albumTitle ? ` — ${selectedItem.albumTitle}` : ''}` : selectedItem.albumTitle}
                            </h2>
                        )}

                        <div className="flex items-center gap-3 text-sm font-medium text-[var(--vora-text-muted)] mb-8 max-md:mb-5 max-md:flex-wrap">
                            {selectedItem?.type === 'Episode' && <span>Season {selectedItem.seasonNumber} &nbsp;&nbsp; Episode {selectedItem.episodeNumber}</span>}
                            {selectedItem?.releaseYear && <span>{selectedItem.releaseYear}</span>}
                            {selectedItem?.type === 'Track' && selectedItem.durationSeconds ? (
                                <span>{formatTrackDuration(selectedItem.durationSeconds)}</span>
                            ) : selectedItem?.durationMinutes ? (
                                <span>{selectedItem.durationMinutes} min</span>
                            ) : null}
                            {selectedItem?.type === 'Track'
                                ? <ContentRatingBadge rating={selectedItem.contentRating} />
                                : selectedItem?.contentRating && <span>{selectedItem.contentRating}</span>}
                        </div>

                        {selectedItem && (
                            <div className="flex flex-wrap gap-3 items-center">
                                <button onClick={handlePlay} className="px-6 py-2.5 bg-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-hover)] text-[var(--vora-accent-contrast)] font-bold rounded shadow-[var(--vora-shadow-lg)] transition-colors flex items-center gap-2 cursor-pointer">
                                    <svg className="w-5 h-5" fill="currentColor" viewBox="0 0 20 20"><path d="M4 4l12 6-12 6z" /></svg>
                                    {inProgress ? 'Resume' : 'Play'}
                                </button>

                                <button
                                    onClick={(e) => handleTogglePlayed(e, selectedItem.mediaItemId, selectedItem.isPlayed)}
                                    className={`p-2.5 rounded-full transition-colors border cursor-pointer shrink-0 ${selectedItem.isPlayed ? 'bg-[var(--vora-accent-500)] text-[var(--vora-text-primary)] border-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-hover)]' : 'text-[var(--vora-text-secondary)] hover:bg-[var(--vora-bg-sunken)] hover:text-[var(--vora-text-primary)] border-[var(--vora-border-subtle)] hover:border-[var(--vora-border-subtle)]'}`}
                                    title={selectedItem.isPlayed ? "Mark as Unplayed" : "Mark as Played"}
                                >
                                    <svg className="w-5 h-5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                                        <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={selectedItem.isPlayed ? 3 : 2} d="M5 13l4 4L19 7" opacity={selectedItem.isPlayed ? 1 : 0.4} />
                                    </svg>
                                </button>
                                <button
                                    onClick={handleMarkAllUnwatched}
                                    className="px-4 py-2.5 bg-[var(--vora-bg-sunken)] hover:bg-[var(--vora-bg-raised)] text-[var(--vora-text-secondary)] font-bold rounded shadow-[var(--vora-shadow-lg)] transition-colors border border-[var(--vora-border-subtle)] cursor-pointer text-sm"
                                >
                                    Unwatch All
                                </button>
                            </div>
                        )}
                    </div>
                </div>

                <div>
                    <h2 className="text-2xl font-bold mb-6 text-[var(--vora-text-primary)] border-b border-[var(--vora-border-subtle)] pb-2 max-md:text-xl max-md:mb-4">Up Next ({playlist.items.length})</h2>
                    <div {...reorderListProps} className="space-y-3">
                        {playlist.items.map((item, index) => (
                            <MediaMenuArea
                                key={item.id}
                                target={mediaMenuTarget({ id: item.mediaItemId, type: item.type }, serverId, { onChanged: loadPlaylist })}
                                {...reorderRowProps(index)}
                                style={touch.rowStyle(index)}
                                draggable={canEdit}
                                onDragStart={canEdit ? (e) => handleDragStart(e, index) : undefined}
                                onDragOver={canEdit ? handleDragOver : undefined}
                                onDrop={canEdit ? (e) => handleDrop(e, index) : undefined}
                                onClick={() => setSelectedItem(item)}
                                className={`flex items-center gap-4 p-3 rounded-lg border transition-all cursor-pointer max-md:gap-3 max-md:p-2 ${draggedIndex === index ? 'opacity-50' : 'opacity-100'} ${item.isPlayed ? 'opacity-60 grayscale-[40%]' : ''} ${selectedItem?.id === item.id ? 'bg-[var(--vora-bg-sunken)] border-[var(--vora-accent-500)]' : 'bg-[var(--vora-bg-raised)]/50 border-[var(--vora-border-subtle)] hover:border-[var(--vora-border-subtle)]'}`}
                            >
                                {canEdit && (
                                    <div {...touch.handleProps(index)} className="text-[var(--vora-text-muted)] px-2 cursor-grab touch-none" title="Drag to reorder">
                                        <svg className="w-5 h-5" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M4 8h16M4 16h16" /></svg>
                                    </div>
                                )}
                                {item.type === 'Track' ? (
                                    <div className="w-16 h-16 shrink-0 bg-[var(--vora-bg-sunken)] rounded overflow-hidden relative">
                                        {item.albumArtworkUrl
                                            ? <img src={item.albumArtworkUrl} className="w-full h-full object-cover" />
                                            : <div className="w-full h-full flex items-center justify-center text-[var(--vora-text-muted)]"><svg className="w-6 h-6" fill="currentColor" viewBox="0 0 24 24"><path d="M12 3v10.55c-.59-.34-1.27-.55-2-.55-2.21 0-4 1.79-4 4s1.79 4 4 4 4-1.79 4-4V7h4V3h-6z" /></svg></div>}
                                    </div>
                                ) : (
                                    <div className="w-16 h-24 shrink-0 bg-[var(--vora-bg-sunken)] rounded overflow-hidden relative max-md:w-12 max-md:h-[4.5rem]">
                                        {item.posterUrl ? <img src={item.posterUrl} className="w-full h-full object-cover" /> : null}
                                        {item.isPlayed && (
                                            <div className="absolute top-1 right-1 bg-[color-mix(in_srgb,var(--vora-bg-canvas)_60%,transparent)] rounded-full p-0.5">
                                                <svg className="w-3 h-3 text-[var(--vora-text-primary)]" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={3} d="M5 13l4 4L19 7" /></svg>
                                            </div>
                                        )}
                                        {!item.isPlayed && item.resumePositionSeconds > 0 && item.durationMinutes && (
                                            <div className="absolute bottom-0 left-0 right-0 h-1 bg-[var(--vora-bg-sunken)] z-10">
                                                <div className="h-full bg-[var(--vora-accent-500)]" style={{ width: `${(item.resumePositionSeconds / (item.durationMinutes * 60)) * 100}%` }}></div>
                                            </div>
                                        )}
                                    </div>
                                )}
                                <div className="flex-1 flex flex-col justify-center max-md:min-w-0">
                                    <h4 className={`flex items-center gap-2 font-bold text-lg max-md:text-base ${selectedItem?.id === item.id ? 'text-[var(--vora-accent-500)]' : 'text-[var(--vora-text-secondary)]'}`}>
                                        {item.type === 'Episode' ? `${item.episodeNumber}. ${item.title}` : item.title}
                                        {item.type === 'Track' && <ContentRatingBadge rating={item.contentRating} />}
                                    </h4>
                                    <div className="flex items-center gap-3 text-sm text-[var(--vora-text-muted)] font-medium max-md:flex-wrap max-md:gap-x-2 max-md:gap-y-0 max-md:text-xs">
                                        {item.type === 'Track' ? (
                                            <span>
                                                {item.artistName ? `${item.artistName}${item.albumTitle ? ` — ${item.albumTitle}` : ''}` : (item.albumTitle ?? 'Track')}
                                            </span>
                                        ) : (
                                            <span>
                                                {item.type === 'Episode' || item.type === 'Season' ? `${item.tvShowTitle} - ${seasonName(item.seasonNumber)}` : item.type}
                                            </span>
                                        )}
                                        {item.type === 'Track' && item.durationSeconds ? (
                                            <>
                                                <span className="w-1 h-1 rounded-full bg-[var(--vora-bg-sunken)]"></span>
                                                <span>{formatTrackDuration(item.durationSeconds)}</span>
                                            </>
                                        ) : item.durationMinutes ? (
                                            <>
                                                <span className="w-1 h-1 rounded-full bg-[var(--vora-bg-sunken)]"></span>
                                                <span>{item.durationMinutes} min</span>
                                            </>
                                        ) : null}
                                    </div>
                                </div>

                                <div className="flex items-center">
                                    <button
                                        onClick={(e) => handleTogglePlayed(e, item.mediaItemId, item.isPlayed)}
                                        className={`p-2 transition-colors cursor-pointer ${item.isPlayed ? 'text-[var(--vora-accent-500)] hover:text-[var(--vora-accent-500)]' : 'text-[var(--vora-text-muted)] hover:text-[var(--vora-text-primary)]'}`}
                                        title={item.isPlayed ? "Mark as Unplayed" : "Mark as Played"}
                                    >
                                        <svg className="w-5 h-5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                                            <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={item.isPlayed ? 3 : 2} d="M5 13l4 4L19 7" />
                                        </svg>
                                    </button>
                                    {canEdit && (
                                        <button
                                            onClick={(e) => { e.stopPropagation(); handleRemoveItem(item.id); }}
                                            className="p-2 text-[var(--vora-text-muted)] hover:text-[var(--vora-danger-500)] transition-colors cursor-pointer"
                                            title="Remove from Playlist"
                                        >
                                            <svg className="w-5 h-5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                                                <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16" />
                                            </svg>
                                        </button>
                                    )}
                                </div>
                            </MediaMenuArea>
                        ))}
                    </div>
                </div>
            </div>

            {editModal}
        </div>
    );
}