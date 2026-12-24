import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import MusicFoldersView from './MusicFoldersView';
import { folderCrumbs, parseMusicNavState, type MusicFolderLocation } from './musicNavState';
import type { ArtistTrackVM, MusicFolderVM } from '../../../../api/Music/musicService';

const mocks = vi.hoisted(() => ({ getFolder: vi.fn(), getFolderTracks: vi.fn() }));
vi.mock('../../../../api/Music/musicService', () => ({ musicService: mocks }));
vi.mock('../../../../components/Collections/AddToPlaylistButton', () => ({ default: () => null }));
vi.mock('../../../../contexts/usePlayer', () => ({ usePlayer: () => ({ currentMedia: null, isPlaying: false }) }));

const song = (id: string, title: string): ArtistTrackVM => ({ id, title, trackNumber: 1, isLiked: false });
const folder = (overrides: Partial<MusicFolderVM>): MusicFolderVM => ({
    libraryId: 'lib', path: '', name: 'Music', totalTrackCount: 0, folders: [], trackCount: 0, tracks: [], ...overrides,
});

const renderFolders = (location?: MusicFolderLocation, isShuffled = false) => {
    const props = { playArtistTrackList: vi.fn(), toggleShuffle: vi.fn(), onOpenFolder: vi.fn(), onMissing: vi.fn() };
    render(<MusicFoldersView location={location} refreshKey={0} isShuffled={isShuffled} formatDuration={() => '3:00'} {...props} />);
    return props;
};

describe('MusicFoldersView', () => {
    beforeEach(() => Object.values(mocks).forEach(m => m.mockReset()));

    it('opens a subfolder from its tile and plays it from its play button', async () => {
        mocks.getFolder.mockResolvedValue(folder({ totalTrackCount: 2, folders: [{ libraryId: 'lib', path: 'Rock', name: 'Rock', trackCount: 2 }] }));
        const songs = [song('a', 'One'), song('b', 'Two')];
        mocks.getFolderTracks.mockResolvedValue(songs);
        const { onOpenFolder, playArtistTrackList } = renderFolders();

        fireEvent.click(await screen.findByRole('button', { name: 'Play Rock' }));
        await waitFor(() => expect(playArtistTrackList).toHaveBeenCalledWith(songs, 0));
        expect(mocks.getFolderTracks).toHaveBeenCalledWith('lib', 'Rock', false, undefined);
        expect(onOpenFolder).not.toHaveBeenCalled();

        fireEvent.click(screen.getByText('Rock'));
        expect(onOpenFolder).toHaveBeenCalledWith({ libraryId: 'lib', path: 'Rock', libraryName: undefined });
    });

    it('lists the songs of a folder and plays from the one picked', async () => {
        const tracks = [song('a', 'One'), song('b', 'Two')];
        mocks.getFolder.mockResolvedValue(folder({ path: 'Rock', name: 'Rock', totalTrackCount: 2, trackCount: 2, tracks }));
        const { playArtistTrackList } = renderFolders({ libraryId: 'lib', path: 'Rock' });

        fireEvent.click(await screen.findByText('Two'));
        expect(playArtistTrackList).toHaveBeenCalledWith(tracks, 1);
        expect(mocks.getFolder).toHaveBeenCalledWith({ libraryId: 'lib', path: 'Rock' }, 0, 100, undefined);
    });

    it('asks for a random draw and turns shuffle on for Shuffle', async () => {
        mocks.getFolder.mockResolvedValue(folder({ path: 'Rock', name: 'Rock', totalTrackCount: 1, trackCount: 1, tracks: [song('a', 'One')] }));
        mocks.getFolderTracks.mockResolvedValue([song('a', 'One')]);
        const { toggleShuffle } = renderFolders({ libraryId: 'lib', path: 'Rock' });

        fireEvent.click(await screen.findByRole('button', { name: 'Shuffle' }));
        await waitFor(() => expect(toggleShuffle).toHaveBeenCalledTimes(1));
        expect(mocks.getFolderTracks).toHaveBeenCalledWith('lib', 'Rock', true, undefined);
    });

    it('lists the libraries first when there are several, with nothing to play at the top', async () => {
        mocks.getFolder.mockResolvedValue(folder({ libraryId: null, name: '', totalTrackCount: 3, folders: [
            { libraryId: 'x', path: '', name: 'Classical', trackCount: 1 },
            { libraryId: 'y', path: '', name: 'Pop', trackCount: 2 },
        ] }));
        const { onOpenFolder } = renderFolders();

        fireEvent.click(await screen.findByText('Pop'));
        expect(onOpenFolder).toHaveBeenCalledWith({ libraryId: 'y', path: '', libraryName: 'Pop' });
        expect(screen.queryByRole('button', { name: 'Shuffle' })).toBeNull();
    });

    it('goes back when the folder is gone', async () => {
        mocks.getFolder.mockResolvedValue(null);
        const { onMissing } = renderFolders({ libraryId: 'lib', path: 'Gone' });
        await waitFor(() => expect(onMissing).toHaveBeenCalled());
    });
});

describe('a folder in the address of the Music page', () => {
    it('has a crumb for the library, when there are several, and every folder above it', () => {
        const crumbs = folderCrumbs({ libraryId: 'y', path: 'Rock/Live', libraryName: 'Pop' });
        expect(crumbs.map(c => [c.name, c.location.path])).toEqual([['Pop', ''], ['Rock', 'Rock'], ['Live', 'Rock/Live']]);
        expect(folderCrumbs({ libraryId: 'y', path: 'Rock' }).map(c => c.name)).toEqual(['Rock']);
    });

    it('is restored after a refresh, unless it names no folder', () => {
        const saved = { view: 'folder', folder: { libraryId: 'y', path: 'Rock' } };
        expect(parseMusicNavState(JSON.stringify(saved))).toEqual(saved);
        expect(parseMusicNavState('{"view":"folder"}')).toEqual({ view: 'root' });
    });
});
