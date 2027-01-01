import { describe, it, expect } from 'vitest';
import { orderRequestTypes, requestTypeLabel, serverForRequest } from './requestTypes';

describe('request types', () => {
    it.each([
        ['Movie', 'Movies'],
        ['TvShow', 'Shows'],
        ['Book', 'Books'],
        ['EBook', 'E-books'],
        ['Audiobook', 'Audiobooks'],
        ['Comic', 'Comics'],
        ['ComicBook', 'Comic books'],
        ['Comics', 'Comics'],
        ['', 'Other'],
    ])('names %s "%s"', (type, label) => {
        expect(requestTypeLabel(type)).toBe(label);
    });

    it('sends a book request to a server for its own format first, then to one for every book', () => {
        const server = (name: string, mediaType: string, isEnabled = true) => ({ name, mediaType, isDefault: true, isEnabled });
        const servers = [server('Any', 'Book'), server('Recordings', 'Audiobook'), server('Off', 'Comic', false)];

        expect(serverForRequest(servers, 'EBook')?.name).toBe('Any');
        expect(serverForRequest(servers, 'Audiobook')?.name).toBe('Recordings');
        expect(serverForRequest(servers, 'Comic')).toBeUndefined();
    });

    it('puts movies and shows first and lists each type once, in any case', () => {
        expect(orderRequestTypes(['Comic', 'tvshow', 'Book', 'TvShow', 'Movie', 'movie'])).toEqual(['Movie', 'tvshow', 'Book', 'Comic']);
    });
});
