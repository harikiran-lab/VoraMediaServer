import { describe, it, expect, vi, beforeEach } from 'vitest';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import MusicPlaylistView from './MusicPlaylistView';
import PlaylistCover from '../../../components/Collections/PlaylistCover';
import { playlistTileArt } from '../../../utils/playlistArt';
import type { PlaylistDetailsVM, PlaylistItemVM } from '../../../api/Collections/playlistService';
import type { TouchReorder } from '../../../hooks/useTouchReorder';
import type { PlayableMedia } from '../../../contexts/usePlayer';

const player = vi.hoisted(() => ({
    currentMedia: null as PlayableMedia | null,
    isPlaying: false,
    togglePlayPause: vi.fn(),
}));

vi.mock('../../../contexts/usePlayer', () => ({ usePlayer: () => player }));

const playing = (trackId: string, isPlaying: boolean, source = { type: 'Playlist' as const, id: 'p1' }) => {
    player.currentMedia = { id: trackId, title: trackId, streamUrl: '', playbackContextType: 'Music', musicSource: source };
    player.isPlaying = isPlaying;
};

beforeEach(() => {
    player.currentMedia = null;
    player.isPlaying = false;
    player.togglePlayPause.mockReset();
});

const song = (n: number, overrides: Partial<PlaylistItemVM> = {}): PlaylistItemVM => ({
    id: `i${n}`, mediaItemId: `t${n}`, order: n, title: `Song ${n}`, type: 'Track',
    isPlayed: false, resumePositionSeconds: 0, artistName: 'blink-182', albumTitle: 'Wasting Time',
    durationSeconds: 166, ...overrides,
});

const playlist = (overrides: Partial<PlaylistDetailsVM> = {}): PlaylistDetailsVM => ({
    id: 'p1', name: 'TEST', mediaType: 'Music', itemCount: 2, posterUrls: ['/a.jpg'], backdropUrls: [],
    isShared: true, isOwner: true, ownerName: 'Andy', items: [song(1), song(2)], ...overrides,
});

const noTouchReorder: TouchReorder = {
    drag: null,
    handleProps: () => ({ onPointerDown: vi.fn() }),
    rowStyle: () => undefined,
};

const renderView = (p: PlaylistDetailsVM, handlers: { onPlay?: (i: number, s: boolean) => void; onQueue?: (i: number | null, next: boolean) => void; onRemove?: (id: string) => void } = {}) => render(
    <MemoryRouter>
        <MusicPlaylistView
            playlist={p}
            canEdit={p.isOwner}
            headerActions={null}
            onPlay={handlers.onPlay ?? vi.fn()}
            onQueue={handlers.onQueue ?? vi.fn()}
            onRemove={handlers.onRemove ?? vi.fn()}
            draggedIndex={null}
            onDragStart={vi.fn()}
            onDragOver={vi.fn()}
            onDrop={vi.fn()}
            touchReorder={noTouchReorder}
        />
    </MemoryRouter>,
);

describe('MusicPlaylistView', () => {
    it("headlines the playlist, not a song, and says how long it is", () => {
        renderView(playlist());

        expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('TEST');
        expect(screen.getByText('2 songs • 6 min')).toBeInTheDocument();
    });

    // Watched state and View Details mean nothing for a song.
    it('has no watched checkmarks, Unwatch All or View Details', () => {
        renderView(playlist());

        expect(screen.queryByText(/unwatch/i)).toBeNull();
        expect(screen.queryByTitle(/mark as/i)).toBeNull();
        expect(screen.queryByTitle(/view details/i)).toBeNull();
    });

    it('plays from the song clicked, and shuffles from the Shuffle button', () => {
        const onPlay = vi.fn();
        renderView(playlist(), { onPlay });

        fireEvent.click(screen.getByText('Song 2'));
        fireEvent.click(screen.getByRole('button', { name: 'Shuffle' }));

        expect(onPlay).toHaveBeenNthCalledWith(1, 1, false);
        expect(onPlay).toHaveBeenNthCalledWith(2, 0, true);
    });

    it('lets the owner remove a song, and only the owner', () => {
        const onRemove = vi.fn();
        const { unmount } = renderView(playlist(), { onRemove });

        fireEvent.click(screen.getByRole('button', { name: 'Remove Song 1 from the playlist' }));
        expect(onRemove).toHaveBeenCalledWith('i1');
        unmount();

        renderView(playlist({ isOwner: false }));
        expect(screen.queryByRole('button', { name: /remove/i })).toBeNull();
    });

    it('offers to add every song to another playlist', () => {
        renderView(playlist());

        expect(screen.getAllByRole('button', { name: /to a playlist$/ })).toHaveLength(2);
    });

    it('explains an empty playlist', () => {
        renderView(playlist({ items: [], itemCount: 0 }));

        expect(screen.getByText(/No songs yet/)).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Play' })).toBeNull();
    });
});

describe('playlist covers', () => {
    it("uses the owner's image over any mosaic", () => {
        const { container } = render(<PlaylistCover imageUrl="/mine.png" posterUrls={['/a', '/b', '/c', '/d']} shape="square" />);

        expect(container.querySelectorAll('img')).toHaveLength(1);
        expect(container.querySelector('img')).toHaveAttribute('src', '/mine.png');
    });

    it('makes a four-image mosaic from four different images, and one image otherwise', () => {
        const four = render(<PlaylistCover posterUrls={['/a', '/b', '/c', '/d']} shape="square" />);
        expect(four.container.querySelectorAll('img')).toHaveLength(4);
        four.unmount();

        const repeats = render(<PlaylistCover posterUrls={['/a', '/a', '/a', '/a']} shape="square" />);
        expect(repeats.container.querySelectorAll('img')).toHaveLength(1);
    });

    it("gives a tile the owner's cover instead of the mosaic", () => {
        const base = { id: 'p', name: 'x', mediaType: 'Music' as const, itemCount: 1, backdropUrls: [], isShared: false, isOwner: true, ownerName: '' };

        expect(playlistTileArt({ ...base, imageUrl: '/mine.png', posterUrls: ['/a', '/b'] })).toEqual({ imageUrl: '/mine.png' });
        expect(playlistTileArt({ ...base, posterUrls: ['/a', '/b'] })).toEqual({ mosaicUrls: ['/a', '/b'], imageUrl: '/a' });
    });

    it('queues the whole playlist next or at the end without replacing the queue', () => {
        const onQueue = vi.fn();
        renderView(playlist(), { onQueue });

        fireEvent.click(screen.getByRole('button', { name: 'Play next' }));
        fireEvent.click(screen.getByRole('button', { name: 'Add to queue' }));

        expect(onQueue).toHaveBeenNthCalledWith(1, null, true);
        expect(onQueue).toHaveBeenNthCalledWith(2, null, false);
    });

    it('queues a single song from its menu without starting playback', () => {
        const onQueue = vi.fn();
        const onPlay = vi.fn();
        renderView(playlist(), { onQueue, onPlay });

        fireEvent.click(screen.getByRole('button', { name: 'Queue options for Song 2' }));
        fireEvent.click(screen.getByRole('menuitem', { name: 'Play next' }));

        expect(onQueue).toHaveBeenCalledWith(1, true);
        expect(onPlay).not.toHaveBeenCalled();
    });

    it('never shows played state on a song', () => {
        renderView(playlist({ items: [song(1, { isPlayed: true, resumePositionSeconds: 42 })] }));

        expect(screen.queryByText(/watched|played/i)).toBeNull();
        expect(screen.queryByRole('progressbar')).toBeNull();
    });

    describe('the song it was left on', () => {
        const renderWithResume = (onPlay: (i: number, s: boolean) => void, onResume: (i: number) => void, focusResume = false) => render(
            <MemoryRouter>
                <MusicPlaylistView
                    playlist={playlist({ items: [song(1), song(2), song(3)] })}
                    canEdit={false}
                    headerActions={null}
                    onPlay={onPlay}
                    onQueue={vi.fn()}
                    onRemove={vi.fn()}
                    draggedIndex={null}
                    onDragStart={vi.fn()}
                    onDragOver={vi.fn()}
                    onDrop={vi.fn()}
                    touchReorder={noTouchReorder}
                    resume={{ trackId: 't2', trackTitle: 'Song 2', positionSeconds: 83 }}
                    focusResume={focusResume}
                    onResume={onResume}
                />
            </MemoryRouter>,
        );

        it('is marked with where it continues from', () => {
            renderWithResume(vi.fn(), vi.fn());

            const row = screen.getByText('Song 2').closest('li');
            expect(row).toHaveAttribute('aria-current', 'true');
            expect(row).toHaveTextContent('Resume from 1:23');
            expect(screen.getAllByText(/Resume from/)).toHaveLength(1);
        });

        it('continues from its place when picked, while any other song plays from the top', () => {
            const onPlay = vi.fn();
            const onResume = vi.fn();
            renderWithResume(onPlay, onResume);

            fireEvent.click(screen.getByText('Song 2'));
            fireEvent.click(screen.getByText('Song 3'));

            expect(onResume).toHaveBeenCalledWith(1);
            expect(onPlay).toHaveBeenCalledTimes(1);
            expect(onPlay).toHaveBeenCalledWith(2, false);
        });

        it('is scrolled into view when the page was opened to continue it', () => {
            const scrollIntoView = vi.fn();
            Element.prototype.scrollIntoView = scrollIntoView;

            renderWithResume(vi.fn(), vi.fn(), true);

            expect(scrollIntoView).toHaveBeenCalledTimes(1);
            expect(scrollIntoView.mock.contexts[0]).toBe(screen.getByText('Song 2').closest('li'));
        });
    });

    describe('the song playing', () => {
        const renderPlaylist = (extra: { onPlay?: (i: number, s: boolean) => void; onResumeQueue?: () => void; resume?: boolean } = {}) => render(
            <MemoryRouter>
                <MusicPlaylistView
                    playlist={playlist({ items: [song(1), song(2), song(3)] })}
                    canEdit={false}
                    headerActions={null}
                    onPlay={extra.onPlay ?? vi.fn()}
                    onQueue={vi.fn()}
                    onRemove={vi.fn()}
                    draggedIndex={null}
                    onDragStart={vi.fn()}
                    onDragOver={vi.fn()}
                    onDrop={vi.fn()}
                    touchReorder={noTouchReorder}
                    resume={extra.resume ? { trackId: 't2', trackTitle: 'Song 2', positionSeconds: 83 } : null}
                    onResumeQueue={extra.onResumeQueue}
                />
            </MemoryRouter>,
        );

        it('carries a moving equalizer while it plays and a still one while paused', () => {
            playing('t2', true);
            const { rerender } = renderPlaylist();

            const row = screen.getByText('Song 2').closest('li');
            expect(row).toHaveAttribute('aria-current', 'true');
            expect(screen.getByRole('img', { name: 'Playing' })).toHaveAttribute('data-playing', 'true');
            expect(screen.getByText('Song 1').closest('li')).not.toHaveAttribute('aria-current');

            playing('t2', false);
            rerender(
                <MemoryRouter>
                    <MusicPlaylistView
                        playlist={playlist({ items: [song(1), song(2), song(3)] })}
                        canEdit={false}
                        headerActions={null}
                        onPlay={vi.fn()}
                        onQueue={vi.fn()}
                        onRemove={vi.fn()}
                        draggedIndex={null}
                        onDragStart={vi.fn()}
                        onDragOver={vi.fn()}
                        onDrop={vi.fn()}
                        touchReorder={noTouchReorder}
                    />
                </MemoryRouter>,
            );
            expect(screen.getByRole('img', { name: 'Paused' })).toHaveAttribute('data-playing', 'false');
        });

        it('is scrolled to when it starts from this playlist, and not when it plays from elsewhere', () => {
            const scrollIntoView = vi.fn();
            Element.prototype.scrollIntoView = scrollIntoView;
            vi.spyOn(Element.prototype, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 5000, 100, 40));

            playing('t3', true, { type: 'Album', id: 'a1' });
            renderPlaylist();
            expect(scrollIntoView).not.toHaveBeenCalled();
            cleanup();

            playing('t3', true);
            renderPlaylist();
            expect(scrollIntoView).toHaveBeenCalledTimes(1);
            expect(scrollIntoView.mock.contexts[0]).toBe(screen.getByText('Song 3').closest('li'));
            vi.restoreAllMocks();
        });

        it('turns the Play button into Pause while this playlist plays, and Resume while it is paused', () => {
            const onPlay = vi.fn();
            playing('t2', true);
            renderPlaylist({ onPlay });

            fireEvent.click(screen.getByRole('button', { name: 'Pause' }));
            expect(player.togglePlayPause).toHaveBeenCalledTimes(1);
            expect(screen.queryByRole('button', { name: 'Play' })).toBeNull();
            cleanup();

            playing('t2', false);
            renderPlaylist({ onPlay });
            fireEvent.click(screen.getByRole('button', { name: 'Resume' }));
            expect(player.togglePlayPause).toHaveBeenCalledTimes(2);
            expect(onPlay).not.toHaveBeenCalled();
        });

        it('offers one Resume button for the place it was left, and Play when there is none', () => {
            const onPlay = vi.fn();
            const onResumeQueue = vi.fn();
            renderPlaylist({ onPlay, onResumeQueue, resume: true });

            expect(screen.getAllByRole('button', { name: /^Resume/ })).toHaveLength(1);
            expect(screen.queryByRole('button', { name: 'Play' })).toBeNull();
            fireEvent.click(screen.getByRole('button', { name: 'Resume' }));
            expect(onResumeQueue).toHaveBeenCalledTimes(1);
            cleanup();

            renderPlaylist({ onPlay, onResumeQueue });
            fireEvent.click(screen.getByRole('button', { name: 'Play' }));
            expect(onPlay).toHaveBeenCalledWith(0, false);
        });
    });
});
