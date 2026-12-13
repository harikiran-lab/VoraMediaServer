export type MusicView = 'root' | 'artist' | 'album' | 'likes' | 'top' | 'mix' | 'recap' | 'genres' | 'genre' | 'mood' | 'playlist' | 'smartPlaylist';

export interface MusicNavState {
    view: MusicView;
    artistId?: string;
    albumId?: string;
    mixId?: string;
    year?: number;
    genre?: string;
    mood?: string;
    playlistId?: string;
    savedCopy?: boolean;
    focusResume?: boolean;
}

const MUSIC_VIEWS: readonly MusicView[] = ['root', 'artist', 'album', 'likes', 'top', 'mix', 'recap', 'genres', 'genre', 'mood', 'playlist', 'smartPlaylist'];

// Stored state can predate a rename (the hub used to be the 'artists' view), so
// anything unrecognised lands back on the sub-tab root instead of a blank page.
export function parseMusicNavState(raw: string): MusicNavState {
    try {
        const parsed = JSON.parse(raw) as Partial<MusicNavState>;
        if (parsed && typeof parsed.view === 'string' && MUSIC_VIEWS.includes(parsed.view)) {
            const isPlaylistView = parsed.view === 'playlist' || parsed.view === 'smartPlaylist';
            if (isPlaylistView && !parsed.playlistId) return { view: 'root' };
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
