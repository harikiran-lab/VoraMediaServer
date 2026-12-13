import { describe, it, expect } from 'vitest';
import { posterCaption } from './posterCaption';

describe('posterCaption', () => {
    it('movie: title, then year · edition', () => {
        const cap = posterCaption({ type: 'Movie', title: 'Blade Runner', releaseDate: '1982-06-25', edition: "Director's Cut" });
        expect(cap.title).toBe('Blade Runner');
        expect(cap.lines).toEqual(["1982 · Director's Cut"]);
    });

    it('movie without edition: just the year', () => {
        const cap = posterCaption({ type: 'Movie', title: 'Dune', releaseDate: '2021-10-22' });
        expect(cap.lines).toEqual(['2021']);
    });

    it('tv show: title then year', () => {
        const cap = posterCaption({ type: 'TvShow', title: 'Severance', releaseDate: '2022-02-18' });
        expect(cap.title).toBe('Severance');
        expect(cap.lines).toEqual(['2022']);
    });

    it('season: show name, Season N, year', () => {
        const cap = posterCaption({ type: 'Season', title: 'Season 5', tvShowTitle: 'Jersey Shore: Family Vacation', seasonNumber: 5, seasonName: 'Season 5', releaseDate: '2026-01-01' });
        expect(cap.title).toBe('Jersey Shore: Family Vacation');
        expect(cap.lines).toEqual(['Season 5', '2026']);
    });

    it('season with a real name shows the name', () => {
        const cap = posterCaption({ type: 'Season', title: 'Specials', tvShowTitle: 'Doctor Who', seasonNumber: 0, seasonName: 'Specials' });
        expect(cap.lines[0]).toBe('Specials');
    });

    it('episode: show, S#E#, episode title', () => {
        const cap = posterCaption({ type: 'Episode', title: 'We Light the Way', tvShowTitle: 'House of the Dragon', seasonNumber: 1, seasonName: 'Season 1', episodeNumber: 5 });
        expect(cap.title).toBe('House of the Dragon');
        expect(cap.lines).toEqual(['We Light the Way', 'S1 · E5']);
    });

    it('episode inside its own season: its title, then when it aired, with the corner chip doing the numbering', () => {
        const cap = posterCaption({ type: 'Episode', title: 'Anjin', seasonNumber: 1, episodeNumber: 1, releaseDate: '2024-02-27', withinSeason: true });
        expect(cap.title).toBe('Anjin');
        expect(cap.lines).toHaveLength(1);
        expect(cap.lines[0]).toMatch(/2024/);
        expect(posterCaption({ type: 'Episode', title: 'Anjin', episodeNumber: 1, withinSeason: true }).lines).toEqual([]);
    });

    it('episode: named season without a number falls back to label · E#', () => {
        const cap = posterCaption({ type: 'Episode', title: 'The Snowmen', tvShowTitle: 'Doctor Who', seasonName: 'Specials', episodeNumber: 3 });
        expect(cap.lines).toEqual(['The Snowmen', 'Specials · E3']);
    });

    it('drops empty parts (no year, no edition)', () => {
        const cap = posterCaption({ type: 'Movie', title: 'Untitled' });
        expect(cap.lines).toEqual([]);
    });

    it('names the owner of someone else\'s shared playlist on its own line', () => {
        const caption = posterCaption({ type: 'Playlist', title: 'Road Trip', itemCount: 12, mediaTypeLabel: 'Music', ownerName: 'Andy' });
        expect(caption.lines).toEqual(['12 items · Music', 'by Andy']);
    });

    it('never names the owner of your own playlist', () => {
        const caption = posterCaption({ type: 'Playlist', title: 'Road Trip', itemCount: 12, mediaTypeLabel: 'Music' });
        expect(caption.lines).toEqual(['12 items · Music']);
    });

    it('marks a playlist of your own that you have shared', () => {
        const caption = posterCaption({ type: 'Playlist', title: 'Road Trip', itemCount: 12, mediaTypeLabel: 'Music', sharedByYou: true });
        expect(caption.lines).toEqual(['12 items · Music · Shared']);
    });

    it('leads a song tile with the song, then the artist, then the album', () => {
        expect(posterCaption({ type: 'Track', title: 'Feel So Close', artistName: 'Calvin Harris', albumTitle: '18 Months', releaseDate: '2012-10-26' }))
            .toEqual({ title: 'Feel So Close', lines: ['Calvin Harris', '18 Months · 2012'] });
    });

    it('episode on a wide tile: show, then S1 E3 · title on one line', () => {
        const cap = posterCaption({ type: 'Episode', title: 'Jinchu', tvShowTitle: 'Shōgun', seasonNumber: 1, episodeNumber: 3, wideTile: true });
        expect(cap.title).toBe('Shōgun');
        expect(cap.lines).toEqual(['S1 E3 · Jinchu']);
    });

    it('double episode on a wide tile keeps its range', () => {
        const cap = posterCaption({ type: 'Episode', title: 'Pilot', tvShowTitle: 'Lost', seasonNumber: 1, episodeNumber: 1, endEpisodeNumber: 2, wideTile: true });
        expect(cap.lines).toEqual(['S1 E1-E2 · Pilot']);
    });
});
