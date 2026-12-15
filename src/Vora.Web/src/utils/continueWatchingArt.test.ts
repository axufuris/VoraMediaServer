import { describe, it, expect } from 'vitest';
import { continueWatchingArt } from './continueWatchingArt';

const wide = (imageUrl: string | null, imageFit = 'cover') => ({ imageUrl, imageFit, shape: 'still', size: 'video' });

describe('continueWatchingArt', () => {
    describe('as posters', () => {
        it('draws every title from its poster, as Home always has', () => {
            expect(continueWatchingArt({ type: 'Episode', stillUrl: '/still.jpg', posterUrl: '/show-poster.jpg', backgroundUrl: '/show-backdrop.jpg' }, 'Posters'))
                .toEqual({ imageUrl: '/show-poster.jpg', imageFit: 'cover', shape: 'poster', size: 'md' });
            expect(continueWatchingArt({ type: 'Movie', posterUrl: '/poster.jpg', backgroundUrl: '/backdrop.jpg' }, 'Posters').imageUrl).toBe('/poster.jpg');
        });

        it('falls back to the backdrop, then to the placeholder', () => {
            expect(continueWatchingArt({ type: 'Movie', backgroundUrl: '/backdrop.jpg' }, 'Posters').imageUrl).toBe('/backdrop.jpg');
            expect(continueWatchingArt({ type: 'Movie' }, 'Posters').imageUrl).toBeNull();
        });
    });

    describe('as wide tiles', () => {
        it('draws an episode from its own still', () => {
            expect(continueWatchingArt({ type: 'Episode', stillUrl: '/still.jpg', posterUrl: '/show-poster.jpg', backgroundUrl: '/show-backdrop.jpg' }, 'Wide'))
                .toEqual(wide('/still.jpg'));
        });

        it('falls back to the show backdrop, then the show poster at full height', () => {
            expect(continueWatchingArt({ type: 'Episode', posterUrl: '/show-poster.jpg', backgroundUrl: '/show-backdrop.jpg' }, 'Wide'))
                .toEqual(wide('/show-backdrop.jpg'));
            expect(continueWatchingArt({ type: 'Episode', posterUrl: '/show-poster.jpg' }, 'Wide'))
                .toEqual(wide('/show-poster.jpg', 'portrait'));
        });

        it('draws a film from its backdrop, else its poster at full height', () => {
            expect(continueWatchingArt({ type: 'Movie', posterUrl: '/poster.jpg', backgroundUrl: '/backdrop.jpg' }, 'Wide')).toEqual(wide('/backdrop.jpg'));
            expect(continueWatchingArt({ type: 'Movie', posterUrl: '/poster.jpg' }, 'Wide')).toEqual(wide('/poster.jpg', 'portrait'));
        });

        it('never uses a still for a film', () => {
            expect(continueWatchingArt({ type: 'Movie', stillUrl: '/still.jpg', posterUrl: '/poster.jpg' }, 'Wide').imageUrl).toBe('/poster.jpg');
        });

        it('leaves the tile to its placeholder when there is no art', () => {
            expect(continueWatchingArt({ type: 'Episode' }, 'Wide')).toEqual(wide(null, 'portrait'));
        });
    });
});
