import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { BookDetails } from '../../api/Books/bookService';
import BookMatchModal from './BookMatchModal';

const mocks = vi.hoisted(() => ({ findMatches: vi.fn(), chooseMatch: vi.fn() }));
vi.mock('../../api/Books/bookService', () => ({ bookService: mocks }));

const book = { id: 'b1', format: 'EBook', title: 'Night Train', people: [{ id: 'p1', name: 'Ada Example', isAuthor: true, isNarrator: false, books: 1 }] } as BookDetails;
const match = { providerId: 'openlibrary_books', providerName: 'Open Library', externalId: 'OL1W', title: 'Night Train', authors: 'Ada Example', year: 1901 };

const open = () => {
    const onClose = vi.fn();
    const onMatched = vi.fn();
    render(<BookMatchModal book={book} serverId="s1" onClose={onClose} onMatched={onMatched} />);
    return { onClose, onMatched };
};

beforeEach(() => {
    mocks.findMatches.mockReset().mockResolvedValue({ title: 'Night Train', matches: [match], unavailable: ['Audnexus'] });
    mocks.chooseMatch.mockReset().mockResolvedValue(undefined);
});

describe('BookMatchModal', () => {
    it('searches for the book itself and applies the one picked', async () => {
        const { onClose, onMatched } = open();
        expect(screen.getByRole('button', { name: 'Apply match' })).toBeDisabled();

        await userEvent.click(await screen.findByRole('radio', { name: /Night Train/ }));
        await userEvent.click(screen.getByRole('button', { name: 'Apply match' }));

        expect(mocks.findMatches).toHaveBeenCalledWith('b1', 'Night Train', 'Ada Example', 's1');
        expect(mocks.chooseMatch).toHaveBeenCalledWith('b1', match, 's1');
        await waitFor(() => expect(onClose).toHaveBeenCalled());
        expect(onMatched).toHaveBeenCalled();
    });

    it('names a source that cannot be asked', async () => {
        open();
        expect(await screen.findByText(/Audnexus can't be asked right now/)).toBeInTheDocument();
    });

    it('searches again with other words, and stays open when the match fails', async () => {
        mocks.chooseMatch.mockRejectedValue(new Error('no'));
        const { onClose } = open();
        await screen.findByRole('radio');

        await userEvent.clear(screen.getByRole('searchbox', { name: 'Title' }));
        await userEvent.type(screen.getByRole('searchbox', { name: 'Title' }), 'Day Train{Enter}');
        await waitFor(() => expect(mocks.findMatches).toHaveBeenLastCalledWith('b1', 'Day Train', 'Ada Example', 's1'));

        await userEvent.click(await screen.findByRole('radio'));
        await userEvent.click(screen.getByRole('button', { name: 'Apply match' }));
        expect(await screen.findByRole('alert')).toBeInTheDocument();
        expect(onClose).not.toHaveBeenCalled();
    });
});
