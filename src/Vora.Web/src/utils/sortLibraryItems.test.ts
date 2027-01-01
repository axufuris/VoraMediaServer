import { describe, expect, it } from 'vitest';
import type { LibraryItem } from '../api/Media/libraryService';
import { sortLibraryItems } from './sortLibraryItems';

const item = (id: string, fields: Partial<LibraryItem> = {}): LibraryItem => ({ id, title: id, type: 'Movie', libraryId: 'lib', ...fields });
const ids = (items: LibraryItem[]) => items.map(i => i.id).join(' ');

describe('sortLibraryItems', () => {
    it('sorts titles on their sort title, without minding case or accents', () => {
        const items = [item('zebra'), item('The Apple', { sortTitle: 'Apple' }), item('éclair'), item('Banana')];
        expect(sortLibraryItems(items, 'title', 'asc').map(i => i.title)).toEqual(['The Apple', 'Banana', 'éclair', 'zebra']);
        expect(sortLibraryItems(items, 'title', 'desc').map(i => i.title)).toEqual(['zebra', 'éclair', 'Banana', 'The Apple']);
    });

    it('keeps equal titles in the order they came, in both directions', () => {
        const items = [item('a', { myRating: 5 }), item('b', { myRating: 5 }), item('c', { myRating: 8 })];
        expect(ids(sortLibraryItems(items, 'myRating', 'asc'))).toBe('a b c');
        expect(ids(sortLibraryItems(items, 'myRating', 'desc'))).toBe('c a b');
    });

    it('ranks resolutions rather than spelling them, with none last', () => {
        const items = [item('sd', { resolution: 'SD' }), item('none'), item('uhd', { resolution: '4K' }), item('hd', { resolution: '1080p' })];
        expect(ids(sortLibraryItems(items, 'resolution', 'desc'))).toBe('uhd hd sd none');
    });

    it('places every size the server names', () => {
        const items = ['360p', '1440p', '480p', '2160p', '540p', '1080p'].map(resolution => item(resolution, { resolution }));
        expect(ids(sortLibraryItems(items, 'resolution', 'desc'))).toBe('2160p 1440p 1080p 540p 480p 360p');
    });

    it('sorts a show on its newest episode when sorting by date added', () => {
        const items = [
            item('film', { addedAt: '2026-06-01T00:00:00Z' }),
            item('show', { addedAt: '2020-01-01T00:00:00Z', lastContentAddedAt: '2026-07-01T00:00:00Z' }),
        ];
        expect(ids(sortLibraryItems(items, 'dateAdded', 'desc'))).toBe('show film');
    });

    it('leaves the list it was given alone', () => {
        const items = [item('b'), item('a')];
        sortLibraryItems(items, 'title', 'asc');
        expect(ids(items)).toBe('b a');
    });
});
