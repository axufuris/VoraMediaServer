import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { ReadingEdits } from '../../../api/Books/readingEditService';
import EditReadingDetailsModal from './EditReadingDetailsModal';

const mocks = vi.hoisted(() => ({ getEdits: vi.fn(), saveEdits: vi.fn(), getArtworkOptions: vi.fn() }));
vi.mock('../../../api/Books/readingEditService', () => ({ readingEditService: mocks }));
vi.mock('../../../api/Media/artworkService', () => ({ artworkService: mocks }));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ alert: vi.fn(), confirm: vi.fn() }) }));

const book: ReadingEdits = {
    title: 'Night Train', sortTitle: 'Night Train', overview: 'A long way.', authors: ['Ada Example', 'Bo Second'], narrators: [],
    seriesName: 'The Lines', seriesPosition: 2.5, releaseDate: '1901-04-02', ageRating: 'Teen 13+', genres: ['Travel'], coverUrl: '/old.jpg', lockedFields: ['Publisher'],
};

const open = (kind: 'book' | 'comicIssue' = 'book') => {
    const onClose = vi.fn();
    const onSaved = vi.fn();
    render(<EditReadingDetailsModal kind={kind} id="b1" serverId="s1" onClose={onClose} onSaved={onSaved} />);
    return { onClose, onSaved };
};
const saved = (): ReadingEdits => mocks.saveEdits.mock.calls[0][2] as ReadingEdits;

beforeEach(() => {
    mocks.getEdits.mockReset().mockResolvedValue(book);
    mocks.saveEdits.mockReset().mockResolvedValue(undefined);
    mocks.getArtworkOptions.mockReset().mockResolvedValue([{ id: 'a1', url: '/new.jpg', type: 'Poster', isUserUploaded: false }]);
});

describe('EditReadingDetailsModal', () => {
    it('locks what was changed and sends the rest back as it was', async () => {
        const { onClose, onSaved } = open();
        const title = await screen.findByRole('textbox', { name: 'Title' });
        await userEvent.clear(title);
        await userEvent.type(title, 'Day Train');
        await userEvent.type(screen.getByRole('textbox', { name: /^Authors/ }), '\nCy Third');
        await userEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(onClose).toHaveBeenCalled());
        expect(onSaved).toHaveBeenCalled();
        expect(mocks.saveEdits).toHaveBeenCalledWith('book', 'b1', expect.anything(), 's1');
        expect(saved()).toMatchObject({
            title: 'Day Train', overview: 'A long way.', authors: ['Ada Example', 'Bo Second', 'Cy Third'], seriesName: 'The Lines', seriesPosition: 2.5,
            releaseDate: '1901-04-02', ageRating: 'Teen 13+', genres: ['Travel'], coverUrl: '/old.jpg', lockedFields: ['Publisher', 'Title', 'Cast'],
        });
    });

    it('opens a lock again when it is pressed', async () => {
        open();
        const lock = await screen.findByRole('button', { name: 'Lock Publisher' });
        expect(lock).toHaveAttribute('aria-pressed', 'true');
        await userEvent.click(lock);
        await userEvent.click(screen.getByRole('button', { name: 'Save' }));
        await waitFor(() => expect(saved().lockedFields).toEqual([]));
    });

    it('keeps the cover that was picked', async () => {
        open();
        await screen.findByRole('textbox', { name: 'Title' });
        await userEvent.click(screen.getByText('Cover'));
        await userEvent.click((await screen.findAllByAltText('poster option'))[1]);
        await userEvent.click(screen.getByRole('button', { name: 'Save' }));
        await waitFor(() => expect(saved()).toMatchObject({ coverUrl: '/new.jpg', lockedFields: ['Publisher', 'PosterUrl'] }));
    });

    it('asks for a title and stays open when saving fails', async () => {
        mocks.saveEdits.mockRejectedValue(new Error('no'));
        const { onClose } = open();
        const title = await screen.findByRole('textbox', { name: 'Title' });
        await userEvent.clear(title);
        await userEvent.click(screen.getByRole('button', { name: 'Save' }));
        expect(await screen.findByRole('alert')).toHaveTextContent('Give it a title.');
        expect(mocks.saveEdits).not.toHaveBeenCalled();

        await userEvent.type(title, 'Day Train');
        await userEvent.click(screen.getByRole('button', { name: 'Save' }));
        await waitFor(() => expect(mocks.saveEdits).toHaveBeenCalled());
        expect(await screen.findByRole('alert')).toBeInTheDocument();
        expect(onClose).not.toHaveBeenCalled();
    });

    it('edits the credits of a comic issue by role', async () => {
        mocks.getEdits.mockResolvedValue({ title: 'Harbor Watch #1', credits: [{ role: 'Writer', names: ['Ada Example'] }, { role: 'Inker', names: [] }], lockedFields: [] });
        open('comicIssue');
        expect(await screen.findByRole('textbox', { name: /^Writers/ })).toHaveValue('Ada Example');
        await userEvent.type(screen.getByRole('textbox', { name: /^Inkers/ }), 'Ink Example');
        await userEvent.click(screen.getByRole('button', { name: 'Save' }));
        await waitFor(() => expect(saved().credits).toEqual(expect.arrayContaining([{ role: 'Writer', names: ['Ada Example'] }, { role: 'Inker', names: ['Ink Example'] }])));
    });
});
