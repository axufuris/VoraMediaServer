import { describe, expect, it } from 'vitest';
import { MOVIE_RATINGS, TV_RATINGS, ratingChoices, ratingScaleFor } from './contentRatings';

describe('content ratings', () => {
    it('rates movies and other videos on the film scale, and shows, seasons and episodes on the TV scale', () => {
        expect(ratingScaleFor('Movie')).toBe('movie');
        expect(ratingScaleFor(undefined)).toBe('movie');
        expect(ratingScaleFor('TvShow')).toBe('tv');
        expect(ratingScaleFor('Season')).toBe('tv');
        expect(ratingScaleFor('Episode')).toBe('tv');
    });

    it('offers the scale for the item', () => {
        expect(ratingChoices('movie', 'PG-13')).toEqual([...MOVIE_RATINGS]);
        expect(ratingChoices('tv', '')).toEqual([...TV_RATINGS]);
        expect(ratingChoices('tv', null)).toEqual([...TV_RATINGS]);
    });

    it('keeps a rating the item already has that is not on its scale, so saving never drops it', () => {
        expect(ratingChoices('movie', '12A')).toEqual([...MOVIE_RATINGS, '12A']);
        expect(ratingChoices('movie', 'TV-MA')).toEqual([...MOVIE_RATINGS, 'TV-MA']);
    });
});
