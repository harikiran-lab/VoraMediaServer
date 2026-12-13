import { describe, it, expect } from 'vitest';
import { continueWatchingArt } from './continueWatchingArt';

describe('continueWatchingArt', () => {
    it('draws a film from its backdrop', () => {
        expect(continueWatchingArt({ type: 'Movie', posterUrl: '/poster.jpg', backgroundUrl: '/backdrop.jpg' }))
            .toEqual({ imageUrl: '/backdrop.jpg', imageFit: 'cover' });
    });

    it('fits a film with no backdrop into the tile from its poster', () => {
        expect(continueWatchingArt({ type: 'Movie', posterUrl: '/poster.jpg' }))
            .toEqual({ imageUrl: '/poster.jpg', imageFit: 'contain' });
    });

    it('draws an episode from its own still', () => {
        expect(continueWatchingArt({ type: 'Episode', stillUrl: '/still.jpg', posterUrl: '/show-poster.jpg', backgroundUrl: '/show-backdrop.jpg' }))
            .toEqual({ imageUrl: '/still.jpg', imageFit: 'cover' });
    });

    it('falls back to the show backdrop, then the show poster', () => {
        expect(continueWatchingArt({ type: 'Episode', posterUrl: '/show-poster.jpg', backgroundUrl: '/show-backdrop.jpg' }))
            .toEqual({ imageUrl: '/show-backdrop.jpg', imageFit: 'cover' });
        expect(continueWatchingArt({ type: 'Episode', posterUrl: '/show-poster.jpg' }))
            .toEqual({ imageUrl: '/show-poster.jpg', imageFit: 'contain' });
    });

    it('never uses a film poster as a still', () => {
        expect(continueWatchingArt({ type: 'Movie', stillUrl: '/still.jpg', posterUrl: '/poster.jpg' }).imageUrl).toBe('/poster.jpg');
    });

    it('leaves the tile to its placeholder when there is no art', () => {
        expect(continueWatchingArt({ type: 'Episode' })).toEqual({ imageUrl: null, imageFit: 'contain' });
    });
});
