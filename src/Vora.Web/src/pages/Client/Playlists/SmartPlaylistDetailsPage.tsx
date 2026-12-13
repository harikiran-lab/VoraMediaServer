import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import {
    smartPlaylistService,
    type SmartPlaylistDetailVM,
    type SmartPlaylistItemsVM,
    type PlaylistMediaType
} from '../../../api/Music/smartPlaylistService';
import { musicService, type ArtistTrackVM } from '../../../api/Music/musicService';
import { usePlayer, type PlayableMedia } from '../../../contexts/usePlayer';
import { serverVault } from '../../../utils/serverVault';
import { audioQualityStore } from '../../../utils/audioQuality';
import { useDialog } from '../../../dialogs';
import SmartPlaylistEditorModal from './SmartPlaylistEditorModal';
import { PlaylistSharingControls, PlaylistUnavailable, SavedCopyBanner, type SavedCopyState } from './PlaylistSharing';
import MediaGrid from '../../../components/Client/Primitives/MediaGrid';
import MediaCard from '../../../components/Client/Primitives/MediaCard';
import ResumeHereLabel from '../../../components/Music/ResumeHereLabel';
import { useMusicResumePoint, type MusicResumePoint } from '../../../hooks/useMusicResumePoint';
import { useScrollIntoViewOnce } from '../../../hooks/useScrollIntoViewOnce';
import { useResumeMusic } from '../../../hooks/useResumeMusic';
import ListPlayButton from '../../../components/Music/ListPlayButton';
import PlayingBars from '../../../components/Music/PlayingBars';
import { useNowPlaying, useScrollToPlaying } from '../../../hooks/useNowPlaying';
import { resumeStart } from '../../../utils/musicResume';

// Hosted inside the Music tab, a smart playlist opens like a mix does: the tab
// supplies the id and the way back and keeps the breadcrumb.
export interface EmbeddedSmartPlaylistHost {
    playlistId: string;
    savedCopy: boolean;
    focusResume?: boolean;
    onLoaded: (name: string) => void;
    onDeleted: () => void;
    onOpenCopy: (copyId: string) => void;
    onMissing: () => void;
}

export default function SmartPlaylistDetailsPage({ host }: { host?: EmbeddedSmartPlaylistHost } = {}) {
    const { serverId, id: routeId } = useParams<{ serverId?: string; id: string }>();
    const id = host?.playlistId ?? routeId;
    const navigate = useNavigate();
    const dialog = useDialog();
    const { playQueue } = usePlayer();

    const [detail, setDetail] = useState<SmartPlaylistDetailVM | null>(null);
    const [items, setItems] = useState<SmartPlaylistItemsVM | null>(null);
    const [loading, setLoading] = useState(true);
    const [editing, setEditing] = useState(false);
    const resumePoint = useMusicResumePoint('SmartPlaylist', items?.mediaType === 'Music' ? id : undefined, serverId);
    const resumeMusic = useResumeMusic(serverId);

    const load = useCallback(async (quietly = false) => {
        if (!id) return;
        if (!quietly) setLoading(true);
        try {
            const [d, t] = await Promise.all([
                smartPlaylistService.get(id, serverId),
                smartPlaylistService.getItems(id, serverId)
            ]);
            setDetail(d);
            setItems(t);
        } catch (err) {
            console.error(err);
        } finally {
            setLoading(false);
        }
    }, [id, serverId]);

    useEffect(() => { load(); }, [load]);

    const reportName = host?.onLoaded;
    const playlistName = detail?.name;
    useEffect(() => {
        if (playlistName) reportName?.(playlistName);
    }, [playlistName, reportName]);

    const handleToggleShared = async (next: boolean) => {
        if (!detail) return;
        try {
            await smartPlaylistService.setShared(detail.id, next, serverId);
            setDetail(prev => prev ? { ...prev, isShared: next } : prev);
        } catch {
            await dialog.alert(next ? 'Could not share this playlist.' : 'Could not stop sharing this playlist.');
        }
    };

    // Copies the rules. The copy is the viewer's own, runs on their plays and
    // ratings from then on, and starts unshared.
    const handleSaveCopy = async () => {
        if (!detail) return;
        try {
            const { id: copyId } = await smartPlaylistService.copy(detail.id, serverId);
            if (host) {
                host.onOpenCopy(copyId);
                return;
            }
            const state: SavedCopyState = { savedCopy: true };
            navigate(serverId ? `/server/${serverId}/smart-playlist/${copyId}` : `/smart-playlist/${copyId}`, { state });
        } catch {
            await dialog.alert('Could not save a copy. The playlist may no longer be shared.');
        }
    };

    const buildMusicQueue = (list: ArtistTrackVM[]): PlayableMedia[] => {
        const server = serverId ? serverVault.getServer(serverId) : serverVault.getActiveServer();
        const baseUrl = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
        return list.map(t => ({
            id: t.id,
            title: t.title,
            subtitle: t.artist ?? '',
            posterUrl: t.albumArtworkUrl,
            streamUrl: musicService.getTrackStreamUrl(t.id, baseUrl, audioQualityStore.get()),
            serverId: server?.id,
            container: 'audio',
            playbackContextType: 'Music',
            musicSource: id ? { type: 'SmartPlaylist', id } : undefined
        }));
    };

    const handlePlay = (startIndex = 0, startPosition?: number) => {
        if (!items) return;
        if (items.mediaType === 'Music' && items.tracks && items.tracks.length > 0) {
            playQueue(buildMusicQueue(items.tracks), startIndex, startPosition);
        } else if (items.mediaType === 'Movies' && items.movies && items.movies.length > 0) {
            const movie = items.movies[startIndex];
            navigate(serverId ? `/server/${serverId}/media/${movie.id}` : `/media/${movie.id}`);
        } else if (items.mediaType === 'Shows' && items.episodes && items.episodes.length > 0) {
            const ep = items.episodes[startIndex];
            navigate(serverId ? `/server/${serverId}/media/${ep.id}` : `/media/${ep.id}`);
        }
    };

    const handleShuffle = () => {
        if (!items) return;
        if (items.mediaType === 'Music' && items.tracks && items.tracks.length > 0) {
            const shuffled = [...items.tracks].sort(() => Math.random() - 0.5);
            playQueue(buildMusicQueue(shuffled), 0);
        }
    };

    const handleDelete = async () => {
        if (!detail) return;
        if (!await dialog.confirm(`Delete the smart playlist "${detail.name}"?`)) return;
        try {
            await smartPlaylistService.remove(detail.id, serverId);
            if (host) host.onDeleted();
            else navigate(serverId ? `/server/${serverId}/playlists` : '/playlists');
        } catch (err) {
            console.error(err);
            await dialog.alert('Failed to delete smart playlist.');
        }
    };

    const formatDuration = (s?: number) => {
        if (!s || s <= 0) return '';
        const h = Math.floor(s / 3600);
        const m = Math.floor((s % 3600) / 60);
        const sec = Math.floor(s % 60);
        if (h > 0) return `${h}:${m.toString().padStart(2, '0')}:${sec.toString().padStart(2, '0')}`;
        return `${m}:${sec.toString().padStart(2, '0')}`;
    };

    if (loading) {
        return <div className="p-12 text-center text-[var(--vora-text-muted)] mt-16">Loading…</div>;
    }
    // The service turns a 404 into null: deleted, unshared or never existed.
    if (!detail || !items) {
        return <PlaylistUnavailable backTo={serverId ? `/server/${serverId}/playlists` : '/playlists'} onBack={host?.onMissing} />;
    }

    // Someone else's shared smart playlist is read-only here; the server refuses
    // an edit from anyone but the owner regardless.
    const canEdit = detail.isOwner;

    const itemCount = items.mediaType === 'Music'
        ? items.tracks?.length ?? 0
        : items.mediaType === 'Movies'
            ? items.movies?.length ?? 0
            : items.episodes?.length ?? 0;

    const itemLabel = items.mediaType === 'Shows' ? 'episodes' : items.mediaType === 'Movies' ? 'movies' : 'tracks';
    const showShuffleBtn = items.mediaType === 'Music';

    const heroGradient = items.mediaType === 'Music'
        ? 'bg-[linear-gradient(135deg,color-mix(in_srgb,var(--vora-accent-500)_70%,var(--vora-bg-canvas)),var(--vora-bg-sunken))]'
        : items.mediaType === 'Movies'
            ? 'bg-[linear-gradient(135deg,color-mix(in_srgb,var(--vora-info-500)_70%,var(--vora-bg-canvas)),var(--vora-bg-sunken))]'
            : 'bg-[linear-gradient(135deg,color-mix(in_srgb,var(--vora-warning-500)_65%,var(--vora-bg-canvas)),color-mix(in_srgb,var(--vora-danger-500)_35%,var(--vora-bg-sunken)))]';

    const playLabel = items.mediaType === 'Music' ? '▶ Play' : '▶ Open';

    return (
        <div className={host ? 'pb-16' : 'min-h-full pb-16'}>
            <div data-music-list="" className={host ? 'w-full' : 'mx-auto w-full max-w-6xl px-8 max-md:px-4 pt-12'}>
                <SavedCopyBanner saved={host?.savedCopy} />
                <div
                    data-music-list-header=""
                    className={`mb-8 flex items-end gap-6 pb-6 ${items.mediaType === 'Music' ? 'md:sticky md:top-0 md:z-20 md:bg-[var(--vora-bg-canvas)] md:pt-4' : ''}`}
                    style={{ borderBottom: '1px solid var(--vora-border-subtle)' }}
                >
                    <div className={`w-48 h-48 rounded shadow-[var(--vora-shadow-overlay)] flex items-center justify-center ${heroGradient} flex-shrink-0 relative overflow-hidden`}>
                        {detail.artworkUrl
                            ? <img src={detail.artworkUrl} alt="" className="w-full h-full object-cover" />
                            : <span className="text-6xl">⚙</span>}
                        <div className="absolute top-2 right-2 px-2 py-0.5 text-[10px] uppercase tracking-widest font-bold rounded bg-[color-mix(in_srgb,var(--vora-text-primary)_20%,transparent)] text-[var(--vora-text-primary)] border border-[color-mix(in_srgb,var(--vora-text-primary)_30%,transparent)]">Smart</div>
                    </div>
                    <div className="flex-1 min-w-0">
                        <div className="text-xs uppercase tracking-widest text-[var(--vora-text-muted)] mb-2 font-bold">Smart Playlist · {detail.mediaType}</div>
                        <h1 className="text-4xl font-bold text-[var(--vora-text-primary)] truncate" title={detail.name}>{detail.name}</h1>
                        {detail.description && <p className="text-[var(--vora-text-muted)] mt-2">{detail.description}</p>}
                        <div className="text-sm text-[var(--vora-text-muted)] mt-3">{itemCount} {itemLabel} · auto-updates as your library changes</div>
                        <div className="flex flex-wrap gap-3 mt-4">
                            {items.mediaType === 'Music' ? (
                                <ListPlayButton
                                    source={id ? { type: 'SmartPlaylist', id } : undefined}
                                    resume={resumePoint}
                                    onPlay={() => handlePlay(0)}
                                    onResume={() => { if (id) resumeMusic({ source: 'SmartPlaylist', sourceId: id }).catch(err => console.error('Failed to continue listening', err)); }}
                                    disabled={itemCount === 0}
                                    className="flex items-center gap-2 px-6 py-2 bg-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-hover)] text-[var(--vora-accent-contrast)] font-bold rounded shadow-[var(--vora-shadow-lg)] cursor-pointer disabled:opacity-40 disabled:cursor-not-allowed"
                                />
                            ) : (
                                <button onClick={() => handlePlay(0)} disabled={itemCount === 0} className="px-6 py-2 bg-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-hover)] text-[var(--vora-accent-contrast)] font-bold rounded shadow-[var(--vora-shadow-lg)] cursor-pointer disabled:opacity-40 disabled:cursor-not-allowed">{playLabel}</button>
                            )}
                            {showShuffleBtn && (
                                <button onClick={handleShuffle} disabled={itemCount === 0} className="px-4 py-2 bg-[var(--vora-bg-sunken)] hover:bg-[var(--vora-bg-raised)] text-[var(--vora-text-primary)] font-bold rounded cursor-pointer disabled:opacity-40 disabled:cursor-not-allowed">🔀 Shuffle</button>
                            )}
                            {canEdit && (<>
                                <button onClick={() => setEditing(true)} className="px-4 py-2 bg-[var(--vora-bg-sunken)] hover:bg-[var(--vora-bg-raised)] text-[var(--vora-text-primary)] font-bold rounded cursor-pointer">Edit Rules</button>
                                <button onClick={handleDelete} className="px-4 py-2 bg-[var(--vora-danger-soft)] hover:bg-[var(--vora-danger-500)] text-[var(--vora-danger-text)] hover:text-[var(--vora-text-primary)] font-bold rounded cursor-pointer">Delete</button>
                            </>)}
                            <div className="self-center">
                                <PlaylistSharingControls
                                    isOwner={detail.isOwner}
                                    isShared={detail.isShared}
                                    ownerName={detail.ownerName}
                                    onToggleShared={handleToggleShared}
                                    onSaveCopy={handleSaveCopy}
                                />
                            </div>
                        </div>
                    </div>
                </div>

                {itemCount === 0 ? (
                    <div
                        className="mt-12 rounded-xl p-8 text-center text-sm"
                        style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-muted)' }}
                    >
                        {canEdit
                            ? <>No {itemLabel} match the current rules. Try loosening them in Edit Rules.</>
                            : <>Nothing in this playlist is available to you right now.</>}
                    </div>
                ) : items.mediaType === 'Music' && items.tracks ? (
                    <MusicTable
                        tracks={items.tracks}
                        playlistId={id}
                        onPlay={handlePlay}
                        formatDuration={formatDuration}
                        resume={resumePoint}
                        focusResume={host?.focusResume ?? false}
                        onResume={index => handlePlay(index, resumeStart(resumePoint?.positionSeconds))}
                    />
                ) : items.mediaType === 'Movies' && items.movies ? (
                    <MovieGrid movies={items.movies} serverId={serverId} onChanged={() => { void load(true); }} onSelect={(idx) => handlePlay(idx)} />
                ) : items.mediaType === 'Shows' && items.episodes ? (
                    <EpisodeList episodes={items.episodes} onSelect={(idx) => handlePlay(idx)} formatDuration={formatDuration} />
                ) : null}
            </div>

            {editing && (
                <SmartPlaylistEditorModal
                    serverId={serverId}
                    initialId={detail.id}
                    initialMediaType={detail.mediaType as PlaylistMediaType}
                    onClose={() => setEditing(false)}
                    onSaved={() => { setEditing(false); load(); }}
                />
            )}
        </div>
    );
}

interface MusicTableProps {
    tracks: ArtistTrackVM[];
    playlistId: string | undefined;
    onPlay: (i: number) => void;
    formatDuration: (s?: number) => string;
    resume: MusicResumePoint | null;
    focusResume: boolean;
    onResume: (i: number) => void;
}

function MusicTable({ tracks, playlistId, onPlay, formatDuration, resume, focusResume, onResume }: MusicTableProps) {
    const resumeIndex = resume ? tracks.findIndex(t => t.id === resume.trackId) : -1;
    const scrollToResume = useScrollIntoViewOnce(focusResume);
    const nowPlaying = useNowPlaying(playlistId ? { type: 'SmartPlaylist', id: playlistId } : undefined);
    const scrollToPlaying = useScrollToPlaying(nowPlaying);
    return (
        <div className="bg-[var(--vora-bg-canvas)]/40 border border-[var(--vora-border-subtle)] rounded overflow-hidden">
            <table className="w-full text-sm">
                <thead className="text-[var(--vora-text-muted)] border-b border-[var(--vora-border-subtle)] text-left">
                    <tr>
                        <th className="w-12 px-3 py-2">#</th>
                        <th className="px-3 py-2">Title</th>
                        <th className="px-3 py-2 hidden md:table-cell">Album</th>
                        <th className="px-3 py-2 hidden md:table-cell text-right">Duration</th>
                    </tr>
                </thead>
                <tbody>
                    {tracks.map((t, idx) => {
                        const isCurrent = t.id === nowPlaying.trackId;
                        return (
                        <tr
                            key={t.id}
                            ref={element => {
                                if (idx === resumeIndex) scrollToResume(element);
                                if (isCurrent) scrollToPlaying(element);
                            }}
                            aria-current={isCurrent || idx === resumeIndex ? 'true' : undefined}
                            className={`vora-row-interactive border-b cursor-pointer ${idx === resumeIndex || isCurrent ? 'border-[var(--vora-accent-500)]' : 'border-[var(--vora-border-subtle)]'} ${isCurrent ? 'bg-[color-mix(in_srgb,var(--vora-accent-500)_10%,transparent)]' : ''}`}
                            onClick={() => { if (idx === resumeIndex) onResume(idx); else onPlay(idx); }}
                        >
                            <td className="px-3 py-2 text-[var(--vora-text-muted)]">{isCurrent ? <PlayingBars playing={nowPlaying.isPlaying} /> : idx + 1}</td>
                            <td className="px-3 py-2">
                                <div className="flex items-center gap-3">
                                    {t.albumArtworkUrl ? <img src={t.albumArtworkUrl} alt="" className="w-9 h-9 rounded object-cover flex-shrink-0" /> : <div className="w-9 h-9 rounded bg-[var(--vora-bg-sunken)] flex-shrink-0" />}
                                    <div className="min-w-0">
                                        <div className={`truncate ${isCurrent ? 'font-semibold text-[var(--vora-accent-text)]' : 'text-[var(--vora-text-primary)]'}`}>{t.title}</div>
                                        <div className="text-xs text-[var(--vora-text-muted)] truncate">{t.artist ?? ''}</div>
                                        {idx === resumeIndex && resume && <ResumeHereLabel positionSeconds={resume.positionSeconds} />}
                                    </div>
                                </div>
                            </td>
                            <td className="px-3 py-2 hidden md:table-cell text-[var(--vora-text-muted)] truncate max-w-[280px]" title={t.albumTitle ?? ''}>{t.albumTitle ?? '—'}</td>
                            <td className="px-3 py-2 hidden md:table-cell text-right text-[var(--vora-text-muted)] font-mono">{formatDuration(t.durationSeconds)}</td>
                        </tr>
                        );
                    })}
                </tbody>
            </table>
        </div>
    );
}

function MovieGrid({ movies, serverId, onChanged, onSelect }: { movies: { id: string; title: string; year?: number; posterUrl?: string; isWatched: boolean }[]; serverId?: string; onChanged: () => void; onSelect: (i: number) => void }) {
    return (
        <MediaGrid>
            {movies.map((m, idx) => (
                <MediaCard
                    key={m.id}
                    title={m.title}
                    captionLines={m.year ? [String(m.year)] : []}
                    imageUrl={m.posterUrl}
                    isPlayed={m.isWatched}
                    fill
                    onClick={() => onSelect(idx)}
                    menu={{ id: m.id, serverId, onChanged }}
                />
            ))}
        </MediaGrid>
    );
}

function EpisodeList({ episodes, onSelect, formatDuration }: { episodes: { id: string; title: string; showTitle?: string; seasonNumber?: number; episodeNumber?: number; posterUrl?: string; durationSeconds?: number; isWatched: boolean }[]; onSelect: (i: number) => void; formatDuration: (s?: number) => string }) {
    return (
        <div className="bg-[var(--vora-bg-canvas)]/40 border border-[var(--vora-border-subtle)] rounded overflow-hidden">
            <table className="w-full text-sm">
                <thead className="text-[var(--vora-text-muted)] border-b border-[var(--vora-border-subtle)] text-left">
                    <tr>
                        <th className="w-12 px-3 py-2">#</th>
                        <th className="px-3 py-2">Show</th>
                        <th className="px-3 py-2 w-20">S/E</th>
                        <th className="px-3 py-2">Episode</th>
                        <th className="px-3 py-2 hidden md:table-cell text-right w-24">Duration</th>
                    </tr>
                </thead>
                <tbody>
                    {episodes.map((e, idx) => (
                        <tr key={e.id} className="vora-row-interactive border-b border-[var(--vora-border-subtle)] cursor-pointer" onClick={() => onSelect(idx)}>
                            <td className="px-3 py-2 text-[var(--vora-text-muted)]">{idx + 1}</td>
                            <td className="px-3 py-2 text-[var(--vora-text-secondary)] truncate max-w-[200px]" title={e.showTitle ?? ''}>{e.showTitle ?? '—'}</td>
                            <td className="px-3 py-2 text-[var(--vora-text-muted)] font-mono">{e.seasonNumber != null && e.episodeNumber != null ? `S${e.seasonNumber.toString().padStart(2, '0')}E${e.episodeNumber.toString().padStart(2, '0')}` : '—'}</td>
                            <td className="px-3 py-2">
                                <div className="flex items-center gap-2">
                                    <span className="text-[var(--vora-text-primary)] truncate" title={e.title}>{e.title}</span>
                                    {e.isWatched && <span className="px-1.5 py-0.5 text-[9px] uppercase font-bold rounded bg-[var(--vora-success-soft)] text-[var(--vora-success-text)] border border-[color-mix(in_srgb,var(--vora-success-500)_30%,transparent)]">✓</span>}
                                </div>
                            </td>
                            <td className="px-3 py-2 hidden md:table-cell text-right text-[var(--vora-text-muted)] font-mono">{formatDuration(e.durationSeconds)}</td>
                        </tr>
                    ))}
                </tbody>
            </table>
        </div>
    );
}
