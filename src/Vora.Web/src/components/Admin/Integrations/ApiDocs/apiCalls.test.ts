import { describe, expect, it } from 'vitest';
import { curlCommand, readApiGroups, searchApiGroups } from './apiCalls';
import { DESCRIPTION } from './testDescription';

const groups = readApiGroups(DESCRIPTION);
const call = (id: string) => {
    const found = groups.flatMap(group => group.calls).find(item => item.id === id);
    if (!found) throw new Error(`No call ${id}`);
    return found;
};

describe('readApiGroups', () => {
    it('puts each call under its group, in the order of the description', () => {
        expect(groups.map(group => [group.name, group.calls.map(item => item.id)])).toEqual([
            ['Libraries', ['ListTitles', 'MarkWatched', 'MarkUnwatched']],
            ['Requests', ['CreateRequest']],
        ]);
    });

    it('says in plain words what each input is', () => {
        const [libraryId, type, limit] = call('ListTitles').inputs;

        expect(libraryId).toMatchObject({ name: 'libraryId', place: 'path', required: true, type: 'id', description: "The library's id." });
        expect(type).toMatchObject({ place: 'query', required: false, type: 'text', choices: ['Movie', 'TvShow'] });
        expect(limit).toMatchObject({ type: 'whole number', example: '25' });
    });

    it('follows references into the fields of the answer', () => {
        const [items, total] = call('ListTitles').answerFields;

        expect(items).toMatchObject({ type: 'list of object', description: 'The entries.' });
        expect(items.fields.map(field => [field.name, field.type, field.canBeEmpty])).toEqual([['title', 'text', false], ['show', 'object', true]]);
        expect(total).toMatchObject({ type: 'whole number', fields: [] });
    });

    it('stops at a schema that holds itself', () => {
        expect(call('ListTitles').answerFields[0].fields[1].fields[1].name).toBe('show');
    });

    it('takes the answer from the success that has an example', () => {
        expect(call('CreateRequest').answerExample).toEqual({ outcome: 'Requested' });
        expect(call('CreateRequest').answers.map(answer => answer.code)).toEqual(['200', '201', '409']);
        expect(call('MarkWatched').answerFields).toEqual([]);
    });

    it('joins the kinds a value may have', () => {
        expect(call('CreateRequest').body?.fields[0].type).toBe('text or whole number');
    });
});

describe('searchApiGroups', () => {
    const ids = (text: string, scope = '') => searchApiGroups(groups, text, scope).flatMap(group => group.calls.map(item => item.id));

    it('needs every word, in any case, in the title, path, permission or inputs', () => {
        expect(ids('')).toHaveLength(4);
        expect(ids('MARK watched')).toEqual(['MarkWatched', 'MarkUnwatched']);
        expect(ids('delete')).toEqual(['MarkUnwatched']);
        expect(ids('libraryid')).toEqual(['ListTitles']);
        expect(ids('nothing like it')).toEqual([]);
    });

    it('keeps only the calls a permission allows', () => {
        expect(ids('', 'watched:write')).toEqual(['MarkWatched', 'MarkUnwatched']);
        expect(ids('unwatched', 'library:read')).toEqual([]);
    });
});

describe('curlCommand', () => {
    it('fills in the address, the path and the query', () => {
        expect(curlCommand(call('ListTitles'), 'http://vora.local:8080'))
            .toBe('curl -H "X-Api-Key: YOUR_KEY" "http://vora.local:8080/api/v1/libraries/abc/items?limit=25"');
    });

    it('sends a body with its quotes escaped', () => {
        expect(curlCommand(call('CreateRequest'), 'http://vora.local'))
            .toBe('curl -X POST -H "X-Api-Key: YOUR_KEY" -H "Content-Type: application/json" -d "{\\"tmdbId\\":\\"693134\\"}" "http://vora.local/api/v1/requests"');
    });
});
