import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import MusicMoodView from './MusicMoodView';
import BrowseByMoodRow from './BrowseByMoodRow';
import type { ArtistTrackVM, MoodTracksVM } from '../../../../api/Music/musicService';

const mocks = vi.hoisted(() => ({
    getMoodTracks: vi.fn(),
    getMoodShuffle: vi.fn(),
}));

vi.mock('../../../../api/Music/musicService', () => ({
    musicService: { getMoodTracks: mocks.getMoodTracks, getMoodShuffle: mocks.getMoodShuffle },
}));
vi.mock('../../../../components/Collections/AddToPlaylistButton', () => ({ default: () => null }));

const player = vi.hoisted(() => ({
    currentMedia: null as { id: string; playbackContextType: string; musicSource?: { type: string; id: string } } | null,
    isPlaying: false,
    togglePlayPause: vi.fn(),
}));
vi.mock('../../../../contexts/usePlayer', () => ({ usePlayer: () => player }));

const song = (id: string, title: string): ArtistTrackVM => ({
    id,
    title,
    trackNumber: 1,
    albumTitle: `${title} album`,
    albumArtworkUrl: `/${id}.jpg`,
    isLiked: false,
});

const page = (tracks: ArtistTrackVM[], totalCount = tracks.length): MoodTracksVM => ({ mood: 'chill', name: 'Chill', totalCount, tracks });

const renderMood = (overrides: { isShuffled?: boolean; resume?: { trackId: string; trackTitle: string; positionSeconds: number }; onResume?: () => void } = {}) => {
    const props = {
        playArtistTrackList: vi.fn(),
        toggleShuffle: vi.fn(),
        onMissing: vi.fn(),
    };
    render(
        <MusicMoodView
            mood="chill"
            refreshKey={0}
            isShuffled={overrides.isShuffled ?? false}
            resume={overrides.resume}
            onResume={overrides.onResume}
            formatDuration={() => '3:00'}
            {...props}
        />,
    );
    return props;
};

describe('MusicMoodView', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(m => m.mockReset());
        player.currentMedia = null;
        player.isPlaying = false;
        player.togglePlayPause.mockReset();
    });

    it('marks the song playing from this mood and offers Pause instead of Play', async () => {
        mocks.getMoodTracks.mockResolvedValue(page([song('t1', 'Teardrop'), song('t2', 'Roads')]));
        player.currentMedia = { id: 't2', playbackContextType: 'Music', musicSource: { type: 'Mood', id: 'chill' } };
        player.isPlaying = true;
        renderMood();

        const roads = await screen.findByText('Roads');
        expect(roads.closest('[aria-current]')).not.toBeNull();
        expect(screen.getByRole('img', { name: 'Playing' })).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Pause' }));
        expect(player.togglePlayPause).toHaveBeenCalledTimes(1);
    });

    it('continues where the mood was left from the one Resume button', async () => {
        mocks.getMoodTracks.mockResolvedValue(page([song('t1', 'Teardrop'), song('t2', 'Roads')]));
        const onResume = vi.fn();
        const { playArtistTrackList } = renderMood({ resume: { trackId: 't2', trackTitle: 'Roads', positionSeconds: 80 }, onResume });

        fireEvent.click(await screen.findByRole('button', { name: 'Resume' }));

        expect(onResume).toHaveBeenCalledTimes(1);
        expect(playArtistTrackList).not.toHaveBeenCalled();
        expect(screen.queryByRole('button', { name: 'Play' })).toBeNull();
    });

    it('lists the mood with how many songs have it, most listened first', async () => {
        mocks.getMoodTracks.mockResolvedValue(page([song('t1', 'Teardrop'), song('t2', 'Roads')], 1234));
        renderMood();

        expect(await screen.findByRole('heading', { name: 'Chill' })).toBeInTheDocument();
        expect(screen.getByText('1,234 songs, most listened first')).toBeInTheDocument();
        expect(screen.getByText('Teardrop')).toBeInTheDocument();
        expect(mocks.getMoodTracks).toHaveBeenCalledWith('chill', 0, 100, undefined);
    });

    it('plays the loaded songs from the top, with shuffle off', async () => {
        const tracks = [song('t1', 'Teardrop'), song('t2', 'Roads')];
        mocks.getMoodTracks.mockResolvedValue(page(tracks));
        const { playArtistTrackList, toggleShuffle } = renderMood({ isShuffled: true });

        fireEvent.click(await screen.findByRole('button', { name: 'Play' }));

        expect(toggleShuffle).toHaveBeenCalledTimes(1);
        expect(playArtistTrackList).toHaveBeenCalledWith(tracks, 0, { type: 'Mood', id: 'chill' });
    });

    it('shuffles from every song with the mood, not just the ones shown', async () => {
        mocks.getMoodTracks.mockResolvedValue(page([song('t1', 'Teardrop')], 500));
        const shuffled = [song('t9', 'Glory Box'), song('t7', 'Unfinished Sympathy')];
        mocks.getMoodShuffle.mockResolvedValue(shuffled);
        const { playArtistTrackList, toggleShuffle } = renderMood();

        fireEvent.click(await screen.findByRole('button', { name: 'Shuffle' }));

        await waitFor(() => expect(playArtistTrackList).toHaveBeenCalledWith(shuffled, 0, { type: 'Mood', id: 'chill' }));
        expect(mocks.getMoodShuffle).toHaveBeenCalledWith('chill', 100, undefined);
        expect(toggleShuffle).toHaveBeenCalledTimes(1);
    });

    it('shows more songs on request until every one is listed', async () => {
        mocks.getMoodTracks
            .mockResolvedValueOnce(page([song('t1', 'Teardrop')], 2))
            .mockResolvedValueOnce(page([song('t2', 'Roads')], 2));
        renderMood();

        fireEvent.click(await screen.findByRole('button', { name: 'Show more (1 left)' }));

        expect(await screen.findByText('Roads')).toBeInTheDocument();
        expect(mocks.getMoodTracks).toHaveBeenLastCalledWith('chill', 1, 100, undefined);
        expect(screen.queryByRole('button', { name: /Show more/ })).not.toBeInTheDocument();
    });

    it('loads further pages until the song playing from this mood is listed, then scrolls to it', async () => {
        const scrollIntoView = vi.fn();
        Element.prototype.scrollIntoView = scrollIntoView;
        const rect = vi.spyOn(Element.prototype, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 5000, 100, 40));
        mocks.getMoodTracks
            .mockResolvedValueOnce(page([song('t1', 'Teardrop')], 3))
            .mockResolvedValueOnce(page([song('t2', 'Roads')], 3))
            .mockResolvedValueOnce(page([song('t3', 'Glory Box')], 3));
        player.currentMedia = { id: 't3', playbackContextType: 'Music', musicSource: { type: 'Mood', id: 'chill' } };
        player.isPlaying = true;
        renderMood();

        const playing = await screen.findByText('Glory Box');
        expect(mocks.getMoodTracks).toHaveBeenCalledTimes(3);
        expect(mocks.getMoodTracks).toHaveBeenLastCalledWith('chill', 2, 100, undefined);
        expect(playing.closest('[aria-current]')).not.toBeNull();
        expect(scrollIntoView.mock.contexts.at(-1)).toBe(playing.closest('[aria-current]'));
        rect.mockRestore();
    });

    it('loads the next page when the end of the list comes into view', async () => {
        let seen: (entries: { isIntersecting: boolean }[]) => void = () => {};
        class FakeObserver {
            constructor(callback: (entries: { isIntersecting: boolean }[]) => void) { seen = callback; }
            observe() {}
            disconnect() {}
        }
        vi.stubGlobal('IntersectionObserver', FakeObserver);
        mocks.getMoodTracks
            .mockResolvedValueOnce(page([song('t1', 'Teardrop')], 2))
            .mockResolvedValueOnce(page([song('t2', 'Roads')], 2));
        renderMood();
        await screen.findByText('Teardrop');

        seen([{ isIntersecting: true }]);

        expect(await screen.findByText('Roads')).toBeInTheDocument();
        expect(mocks.getMoodTracks).toHaveBeenLastCalledWith('chill', 1, 100, undefined);
        vi.unstubAllGlobals();
    });

    it('goes back when the server does not know the mood', async () => {
        mocks.getMoodTracks.mockResolvedValue(null);
        const { onMissing } = renderMood();

        await waitFor(() => expect(onMissing).toHaveBeenCalled());
    });
});

describe('BrowseByMoodRow', () => {
    it('opens a mood from its tile and shows how many songs it has', () => {
        const onOpen = vi.fn();
        render(<BrowseByMoodRow moods={[{ mood: 'chill', name: 'Chill', trackCount: 1234, sampleArtworkUrl: '/c.jpg' }]} onOpen={onOpen} />);

        expect(screen.getByText('1,234 songs')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: /Chill/ }));

        expect(onOpen).toHaveBeenCalledWith('chill');
    });

    it('is not shown when no song has been described yet', () => {
        const { container } = render(<BrowseByMoodRow moods={[]} onOpen={vi.fn()} />);

        expect(container).toBeEmptyDOMElement();
    });
});
