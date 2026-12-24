export type MusicView = 'root' | 'artist' | 'album' | 'likes' | 'top' | 'mix' | 'recap' | 'genres' | 'genre' | 'mood' | 'folder' | 'playlist' | 'smartPlaylist';

export interface MusicFolderLocation {
    libraryId: string;
    path: string;
    libraryName?: string;
}

export interface MusicNavState {
    view: MusicView;
    artistId?: string;
    albumId?: string;
    mixId?: string;
    year?: number;
    genre?: string;
    mood?: string;
    folder?: MusicFolderLocation;
    playlistId?: string;
    savedCopy?: boolean;
    focusResume?: boolean;
}

const MUSIC_VIEWS: readonly MusicView[] = ['root', 'artist', 'album', 'likes', 'top', 'mix', 'recap', 'genres', 'genre', 'mood', 'folder', 'playlist', 'smartPlaylist'];

// Stored state can predate a rename (the hub used to be the 'artists' view), so
// anything unrecognised lands back on the sub-tab root instead of a blank page.
export function parseMusicNavState(raw: string): MusicNavState {
    try {
        const parsed = JSON.parse(raw) as Partial<MusicNavState>;
        if (parsed && typeof parsed.view === 'string' && MUSIC_VIEWS.includes(parsed.view)) {
            const isPlaylistView = parsed.view === 'playlist' || parsed.view === 'smartPlaylist';
            if (isPlaylistView && !parsed.playlistId) return { view: 'root' };
            if (parsed.view === 'folder' && (!parsed.folder?.libraryId || typeof parsed.folder.path !== 'string')) return { view: 'root' };
            return parsed as MusicNavState;
        }
    } catch {
        /* fall through to the root view */
    }
    return { view: 'root' };
}

// Where a Continue Listening tile for a playlist, smart playlist, artist or
// mood opens, with the place it stopped offered there.
export function resumeListNav(kind: 'Playlist' | 'SmartPlaylist' | 'Artist' | 'Mood', id: string): MusicNavState {
    switch (kind) {
        case 'Playlist': return { view: 'playlist', playlistId: id, focusResume: true };
        case 'SmartPlaylist': return { view: 'smartPlaylist', playlistId: id, focusResume: true };
        case 'Artist': return { view: 'artist', artistId: id, focusResume: true };
        case 'Mood': return { view: 'mood', mood: id, focusResume: true };
    }
}

export function folderCrumbs(folder: MusicFolderLocation): { name: string; location: MusicFolderLocation }[] {
    const segments = folder.path ? folder.path.split('/') : [];
    const crumbs = segments.map((name, index) => ({ name, location: { ...folder, path: segments.slice(0, index + 1).join('/') } }));
    return folder.libraryName ? [{ name: folder.libraryName, location: { ...folder, path: '' } }, ...crumbs] : crumbs;
}
