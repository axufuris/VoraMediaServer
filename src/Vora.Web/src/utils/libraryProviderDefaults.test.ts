import { describe, expect, it } from 'vitest';
import { PROVIDER_PREFERENCES, keepOrPick } from './libraryProviderDefaults';

const options = (...ids: string[]) => ids.map(id => ({ id }));

describe('library provider defaults', () => {
    it('keeps a default whose plugin is set up', () => {
        expect(keepOrPick('omdb_imdb', options('omdb_imdb', 'tmdb_rating'), PROVIDER_PREFERENCES[1].rating1)).toBe('omdb_imdb');
    });

    it('falls back to a provider that has a key', () => {
        expect(keepOrPick('omdb_imdb', options('tmdb_rating'), PROVIDER_PREFERENCES[1].rating1)).toBe('tmdb_rating');
        expect(keepOrPick('tvdb_metadata', options('tmdb_metadata'), PROVIDER_PREFERENCES[2].metadata)).toBe('tmdb_metadata');
    });

    it('leaves the second rating empty rather than repeating the first', () => {
        expect(keepOrPick('mdblist_rotten_tomatoes', options('tmdb_rating'), PROVIDER_PREFERENCES[1].rating2, 'tmdb_rating')).toBe('');
    });

    it('takes Rotten Tomatoes from MDbList when its key is saved', () => {
        const ratings = options('omdb_imdb', 'omdb_metacritic', 'mdblist_rotten_tomatoes', 'tmdb_rating');
        expect(keepOrPick('mdblist_rotten_tomatoes', ratings, PROVIDER_PREFERENCES[1].rating2, 'omdb_imdb')).toBe('mdblist_rotten_tomatoes');
        expect(keepOrPick('mdblist_rotten_tomatoes', ratings, PROVIDER_PREFERENCES[2].rating2, 'omdb_imdb')).toBe('mdblist_rotten_tomatoes');
    });

    it('gives movies Metacritic from OMDb without an MDbList key, and shows nothing OMDb cannot fill', () => {
        expect(keepOrPick('mdblist_rotten_tomatoes', options('omdb_imdb', 'omdb_metacritic', 'tmdb_rating'), PROVIDER_PREFERENCES[1].rating2, 'omdb_imdb')).toBe('omdb_metacritic');
        expect(keepOrPick('mdblist_rotten_tomatoes', options('omdb_imdb', 'tmdb_rating'), PROVIDER_PREFERENCES[2].rating2, 'omdb_imdb')).toBe('');
    });

    it('respects None', () => {
        expect(keepOrPick('', options('omdb_imdb'), PROVIDER_PREFERENCES[1].rating1)).toBe('');
    });
});
