import { expect, it } from 'vitest';
import { readBookView, statusQuery, statusesFor } from './bookView';

it('offers and remembers the unmatched filter for admins only', () => {
    const saved = JSON.stringify({ sort: 'Title', descending: false, status: 'Unmatched' });

    expect(readBookView(saved, true).status).toBe('Unmatched');
    expect(readBookView(saved).status).toBe('All');
    expect(statusesFor(false).some(option => option.value === 'Unmatched')).toBe(false);
});

it('asks the server for unmatched titles with their own switch', () => {
    expect(statusQuery('Unmatched')).toEqual({ unmatched: true });
    expect(statusQuery('Finished')).toEqual({ status: 'Finished' });
    expect(statusQuery('All')).toEqual({});
});
