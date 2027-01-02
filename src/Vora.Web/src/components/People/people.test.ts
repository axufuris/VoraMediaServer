import { describe, expect, it } from 'vitest';
import { newPersonName, peopleInVideos, peopleMatching, videoHasEveryone } from './people';

const people = [{ id: 'a', name: 'José Salt', videoCount: 2 }, { id: 'b', name: 'Ben Reed', videoCount: 0 }];

describe('people', () => {
    it('finds people by any words, without accents', () => {
        expect(peopleMatching(people, 'salt jose').map(person => person.id)).toEqual(['a']);
        expect(peopleMatching(people, ' ')).toHaveLength(2);
    });

    it('offers a new name only when nobody has it', () => {
        expect(newPersonName(people, '  Ben ')).toBe('Ben');
        expect(newPersonName(people, 'ben  reed')).toBeNull();
        expect(newPersonName(people, ' ')).toBeNull();
    });

    it('wants everyone picked to be in the same video', () => {
        expect(videoHasEveryone({ personIds: ['a', 'b'] }, ['a', 'b'])).toBe(true);
        expect(videoHasEveryone({ personIds: ['a'] }, ['a', 'b'])).toBe(false);
        expect(videoHasEveryone({}, ['a'])).toBe(false);
        expect(peopleInVideos(people, [{ personIds: ['b'] }, {}]).map(person => person.id)).toEqual(['b']);
    });
});
