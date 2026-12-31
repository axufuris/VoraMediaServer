import { describe, it, expect } from 'vitest';
import { orderRequestTypes, requestTypeLabel } from './requestTypes';

describe('request types', () => {
    it.each([
        ['Movie', 'Movies'],
        ['TvShow', 'Shows'],
        ['Book', 'Books'],
        ['Ebook', 'Ebooks'],
        ['Audiobook', 'Audiobooks'],
        ['ComicBook', 'Comic books'],
        ['Comics', 'Comics'],
        ['', 'Other'],
    ])('names %s "%s"', (type, label) => {
        expect(requestTypeLabel(type)).toBe(label);
    });

    it('puts movies and shows first and lists each type once, in any case', () => {
        expect(orderRequestTypes(['Comic', 'tvshow', 'Book', 'TvShow', 'Movie', 'movie'])).toEqual(['Movie', 'tvshow', 'Book', 'Comic']);
    });
});
