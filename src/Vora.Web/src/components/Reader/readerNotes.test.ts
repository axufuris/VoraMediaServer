import type { Annotation } from '../../api/Books/annotationService';
import { bookmarkAt, chapterOf, placedNotes } from './readerNotes';

const note = (id: string, href: string, progression: number, totalProgression: number, kind: Annotation['kind'] = 'Bookmark'): Annotation =>
    ({ id, kind, locator: JSON.stringify({ href, locations: { progression, totalProgression } }), createdAt: '' });
const entry = (title: string, href: string, start: number) => ({ title, href, start, depth: 0 }) as Parameters<typeof chapterOf>[1][number];

describe('reader notes', () => {
    it('puts notes in the order of the book and leaves out places it cannot read', () => {
        const placed = placedNotes([note('late', 'two', 0, 0.6), { ...note('broken', 'one', 0, 0), locator: 'nothing' }, note('early', 'one', 0, 0.1)]);
        expect(placed.map(item => item.note.id)).toEqual(['early', 'late']);
    });

    it('finds the bookmark of this page only', () => {
        const placed = placedNotes([note('here', 'one', 0.5, 0.1), note('words', 'one', 0.2, 0.05, 'Highlight')]);
        const at = (href: string, progression: number) => ({ href, type: '', locations: { progression } });
        expect(bookmarkAt(placed, at('one', 0.5))?.id).toBe('here');
        expect(bookmarkAt(placed, at('two', 0.5))).toBeUndefined();
        expect(bookmarkAt(placed, at('one', 0.2))).toBeUndefined();
    });

    it('names the chapter a note is in', () => {
        const contents = [entry('One', 'one', 0), entry('Two', 'two', 0.5)];
        expect(chapterOf({ href: 'two', type: '', locations: {} }, contents)).toBe('Two');
        expect(chapterOf({ href: 'inside', type: '', locations: { totalProgression: 0.3 } }, contents)).toBe('One');
    });
});
