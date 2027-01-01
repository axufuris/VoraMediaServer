import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { BookDetails } from '../../api/Books/bookService';
import type { BookReadAlong } from '../../api/Books/readAlongService';
import { DialogProvider } from '../../dialogs';
import ReadAlongNotes from './ReadAlongNotes';

const mocks = vi.hoisted(() => ({ make: vi.fn() }));
vi.mock('../../api/Books/readAlongService', () => ({ readAlongService: { make: mocks.make } }));

const show = (state: Partial<BookReadAlong> | null, format: 'EBook' | 'Audiobook' = 'Audiobook') => {
    const onChanged = vi.fn();
    const book = {
        id: 'this', format, title: 'Tides',
        otherEditions: [{
            id: 'other', format: format === 'EBook' ? 'Audiobook' : 'EBook', title: 'Tides', lengthSeconds: 60, isAbridged: false, progress: 0,
            readAlong: state && { status: 'Ready', mayBeAnotherEdition: false, canBeMade: false, isOffForLibrary: false, ...state },
        }],
    } as unknown as BookDetails;
    render(<DialogProvider><ReadAlongNotes book={book} onChanged={onChanged} /></DialogProvider>);
    return onChanged;
};

describe('ReadAlongNotes', () => {
    beforeEach(() => mocks.make.mockReset().mockResolvedValue(undefined));

    it('warns when the audiobook covers too little of the book', () => {
        show({ mayBeAnotherEdition: true, coverage: 0.72 });
        expect(screen.getByText('Read-along covers 72% of this book. The audiobook may be a different edition.')).toBeInTheDocument();
    });

    it('shows how far it is', () => {
        show({ status: 'Making', progress: 0.4 });
        expect(screen.getByText('Getting read-along ready: 40%')).toBeInTheDocument();
    });

    it('says nothing when there is nothing to say', () => {
        show(null);
        expect(screen.queryByText('Read-along')).not.toBeInTheDocument();
    });

    it('lets an admin try a failed book again from either format', async () => {
        const onChanged = show({ status: 'Failed', canBeMade: true, error: 'The audio could not be read.' });
        expect(screen.getByText('The audio could not be read.')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
        await waitFor(() => expect(onChanged).toHaveBeenCalled());
        expect(mocks.make).toHaveBeenCalledWith('other', 'this', undefined);
    });

    it('offers no button to people who cannot make it', () => {
        show({ status: 'Waiting' });
        expect(screen.queryByRole('button')).not.toBeInTheDocument();
    });
});
