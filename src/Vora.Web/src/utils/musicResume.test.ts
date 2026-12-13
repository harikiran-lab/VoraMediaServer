import { describe, expect, it } from 'vitest';
import type { PlayableMedia } from '../contexts/usePlayer';
import { musicResumeKey, musicResumeSnapshot, resumeButtonText, resumeHereText, resumeListOf, resumePosition, resumeStart, resumeTileArt, resumeTileKey, resumeWindow, RESUME_MAX_QUEUE } from './musicResume';
import { secureImageUrl } from './secureImageUrl';

const song = (id: string, musicSource?: PlayableMedia['musicSource']): PlayableMedia => ({
    id,
    title: id,
    streamUrl: '',
    playbackContextType: 'Music',
    musicSource,
});

const ids = (count: number) => Array.from({ length: count }, (_, i) => `t${i}`);

describe('the window of a long queue', () => {
    it('is the whole queue when it fits', () => {
        expect(resumeWindow(ids(40), 7)).toEqual({ ids: ids(40), index: 7 });
        expect(resumeWindow(ids(RESUME_MAX_QUEUE), 299).ids).toHaveLength(RESUME_MAX_QUEUE);
    });

    it.each([
        [500, 10, 0, 10],
        [500, 200, 150, 50],
        [500, 499, 200, 299],
        [1000, 0, 0, 0],
    ])('keeps 300 of %i songs around index %i, starting at %i with the current one at %i', (count, index, start, windowIndex) => {
        const all = ids(count);

        const window = resumeWindow(all, index);

        expect(window.ids).toHaveLength(RESUME_MAX_QUEUE);
        expect(window.ids[0]).toBe(all[start]);
        expect(window.index).toBe(windowIndex);
        expect(window.ids[window.index]).toBe(all[index]);
    });
});

describe('the snapshot of a music queue', () => {
    it('is the queue in play order, the current song and the source the current song came from', () => {
        const queue = [song('a', { type: 'Playlist', id: 'p1' }), song('b', { type: 'Playlist', id: 'p1' }), song('c', { type: 'Playlist', id: 'p1' })];

        expect(musicResumeSnapshot(queue, 1)).toEqual({ source: 'Playlist', sourceId: 'p1', trackIds: ['a', 'b', 'c'], index: 1 });
    });

    it('has no source for a queue that came from nowhere in particular', () => {
        expect(musicResumeSnapshot([song('a'), song('b')], 0)).toEqual({ source: 'None', sourceId: undefined, trackIds: ['a', 'b'], index: 0 });
    });

    it('follows the current song when songs from different places were queued', () => {
        const queue = [song('a', { type: 'Album', id: 'al1' }), song('b', { type: 'Playlist', id: 'p1' })];

        expect(musicResumeSnapshot(queue, 1)?.source).toBe('Playlist');
    });

    it('is nothing for an empty queue, an index off the end or a current item that is not a song', () => {
        const episode: PlayableMedia = { id: 'e1', title: 'Pilot', streamUrl: '', playbackContextType: 'Video' };

        expect(musicResumeSnapshot([], 0)).toBeNull();
        expect(musicResumeSnapshot([song('a')], 3)).toBeNull();
        expect(musicResumeSnapshot([episode], 0)).toBeNull();
    });

    it('leaves out anything in the queue that is not a song and counts the index among the songs', () => {
        const episode: PlayableMedia = { id: 'e1', title: 'Pilot', streamUrl: '', playbackContextType: 'Video' };

        expect(musicResumeSnapshot([episode, song('a'), song('b')], 2)).toMatchObject({ trackIds: ['a', 'b'], index: 1 });
    });

    it('is windowed when the queue is long', () => {
        const queue = ids(500).map(id => song(id));

        const snapshot = musicResumeSnapshot(queue, 400);

        expect(snapshot?.trackIds).toHaveLength(RESUME_MAX_QUEUE);
        expect(snapshot?.trackIds[snapshot.index]).toBe('t400');
    });
});

describe('the key of a snapshot', () => {
    const base = { source: 'Mix' as const, sourceId: 'm1', trackIds: ['a', 'b', 'c'], index: 1 };

    it('is the same for the same state and changes with the source, the song or the queue', () => {
        expect(musicResumeKey({ ...base })).toBe(musicResumeKey({ ...base, trackIds: [...base.trackIds] }));
        expect(musicResumeKey({ ...base, index: 2 })).not.toBe(musicResumeKey(base));
        expect(musicResumeKey({ ...base, sourceId: 'm2' })).not.toBe(musicResumeKey(base));
        expect(musicResumeKey({ ...base, source: 'Playlist' })).not.toBe(musicResumeKey(base));
        expect(musicResumeKey({ ...base, trackIds: ['a', 'b', 'c', 'd'] })).not.toBe(musicResumeKey(base));
    });
});

describe('the place in a song', () => {
    it('is kept to a tenth of a second, and is the top of the song when the element had none', () => {
        expect(resumePosition(83.46)).toBe(83.5);
        expect(resumePosition(Number.NaN)).toBe(0);
        expect(resumePosition(-1)).toBe(0);
    });

    it('is where a resumed song starts only once it is a few seconds in', () => {
        expect(resumeStart(2.9)).toBeUndefined();
        expect(resumeStart(undefined)).toBeUndefined();
        expect(resumeStart(3)).toBe(3);
    });

    it('is told as a place to resume from, or as where it stopped', () => {
        expect(resumeHereText(83)).toBe('Resume from 1:23');
        expect(resumeHereText(1)).toBe('You stopped here');
    });

    it('changes what counts as a new save by whole seconds', () => {
        const base = { source: 'Mix' as const, sourceId: 'm1', trackIds: ['a'], index: 0 };
        expect(musicResumeKey({ ...base, positionSeconds: 10.2 })).toBe(musicResumeKey({ ...base, positionSeconds: 10.4 }));
        expect(musicResumeKey({ ...base, positionSeconds: 12 })).not.toBe(musicResumeKey({ ...base, positionSeconds: 10 }));
    });
});

describe('a point a tile opens', () => {
    it('is its playlist or smart playlist, and nothing else', () => {
        expect(resumeListOf({ source: 'Playlist', sourceId: 'p1' })).toEqual({ kind: 'Playlist', id: 'p1' });
        expect(resumeListOf({ source: 'SmartPlaylist', sourceId: 's1' })).toEqual({ kind: 'SmartPlaylist', id: 's1' });
        expect(resumeListOf({ source: 'Mix', sourceId: 'm1' })).toBeNull();
        expect(resumeListOf({ source: 'Album', sourceId: 'a1' })).toBeNull();
        expect(resumeListOf({ source: 'Playlist', sourceId: null })).toBeNull();
    });
});

describe('a mood queue', () => {
    it('is saved by the mood name and cleared the same way', () => {
        const song = (id: string) => ({ id, title: id, streamUrl: '', playbackContextType: 'Music', musicSource: { type: 'Mood' as const, id: 'Chill' } });

        expect(musicResumeSnapshot([song('a'), song('b')], 1)).toEqual({ source: 'Mood', sourceName: 'Chill', trackIds: ['a', 'b'], index: 1 });
    });

    it('opens the mood and the artist its tile is for', () => {
        expect(resumeListOf({ source: 'Mood', sourceId: 'k1', sourceName: 'Chill' })).toEqual({ kind: 'Mood', id: 'Chill' });
        expect(resumeListOf({ source: 'Mood', sourceId: 'k1' })).toBeNull();
        expect(resumeListOf({ source: 'Artist', sourceId: 'ar1' })).toEqual({ kind: 'Artist', id: 'ar1' });
    });

    it('names the song and the place on the Resume button', () => {
        expect(resumeButtonText({ trackTitle: 'Airbag', positionSeconds: 83 })).toBe('Resume Airbag · 1:23');
        expect(resumeButtonText({ trackTitle: 'Airbag', positionSeconds: 0 })).toBe('Resume Airbag');
    });
});


describe('a Continue Listening tile', () => {
    it('draws a podcast episode through the server with how far in it is, and a queue by its cover', () => {
        const episode = {
            id: 'e1', showId: 'sh1', subscriptionId: 'sub1', showTitle: 'Hard Fork', title: 'Episode 1', showArtworkUrl: 'http://cdn.test/show.jpg',
            audioUrl: 'https://cdn.test/1.mp3', durationSeconds: 2000, positionSeconds: 500, isPlayed: false,
        };

        const art = resumeTileArt({ artworkUrl: 'http://cdn.test/show.jpg', podcastEpisode: episode });
        expect(art.uncachedImage).toBe(true);
        expect(art.progressPercent).toBe(25);
        expect(art.imageUrl).toBe(secureImageUrl('http://cdn.test/show.jpg', 'poster'));

        expect(resumeTileArt({ artworkUrl: '/cover.jpg', podcastEpisode: null })).toEqual({ imageUrl: '/cover.jpg', uncachedImage: false });
        expect(resumeTileKey({ kind: 'PodcastEpisode', id: 'e1', source: 'None', sourceId: null })).toBe('podcast-e1');
        expect(resumeTileKey({ kind: 'Playlist', id: 'p1', source: 'Playlist', sourceId: 'p1' })).toBe('Playlist-p1');
    });
});
