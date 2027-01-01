import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { StorageKeys } from '../../../utils/storageKeys';
import type { NamedTarget } from './mergeCandidates';
import { useNameActions } from './useNameActions';

const mocks = vi.hoisted(() => ({
    getNames: vi.fn(), rename: vi.fn(), merge: vi.fn(), addPersonName: vi.fn(), forgetName: vi.fn(),
    getLibraries: vi.fn(), getSeries: vi.fn(), getBookPeople: vi.fn(), getComicPeople: vi.fn(), getAllSeries: vi.fn(), confirm: vi.fn(),
}));
vi.mock('../../../api/Books/readingEditService', () => ({ readingEditService: mocks }));
vi.mock('../../../api/Books/bookService', () => ({ bookService: { getSeries: mocks.getSeries, getPeople: mocks.getBookPeople } }));
vi.mock('../../../api/Comics/comicService', () => ({ comicService: { getAllSeries: mocks.getAllSeries, getPeople: mocks.getComicPeople } }));
vi.mock('../../../api/Media/libraryService', () => ({ libraryService: { getLibraries: mocks.getLibraries } }));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm }) }));

const onChanged = vi.fn();
function Harness({ target }: { target: NamedTarget }) {
    const { entriesFor, dialogs } = useNameActions({ serverId: 's1', onChanged });
    return (
        <>
            {entriesFor(target).flatMap(entry => ('onSelect' in entry ? [<button key={entry.key} onClick={() => entry.onSelect()}>{entry.label}</button>] : []))}
            {dialogs}
        </>
    );
}

beforeEach(() => {
    Object.values(mocks).forEach(mock => mock.mockReset());
    onChanged.mockReset();
    localStorage.setItem(StorageKeys.isServerAdmin, 'true');
    mocks.getLibraries.mockResolvedValue([{ id: 'l1', type: 'EBook' }, { id: 'l2', type: 'Audiobook' }, { id: 'l3', type: 'Movie' }]);
    mocks.merge.mockResolvedValue(undefined);
    mocks.getNames.mockResolvedValue({ id: 'p1', name: 'Ada Example', otherNames: [{ id: 'n1', name: 'A. Example' }] });
    mocks.confirm.mockResolvedValue(true);
});

describe('useNameActions', () => {
    it('offers nothing to someone who is not an admin', () => {
        localStorage.setItem(StorageKeys.isServerAdmin, 'false');
        render(<Harness target={{ kind: 'person', id: 'p1', name: 'Ada Example' }} />);
        expect(screen.queryByRole('button')).not.toBeInTheDocument();
    });

    it('merges the series that was picked into the one it was opened on', async () => {
        mocks.getSeries.mockImplementation((library: string) => Promise.resolve(library === 'l1'
            ? [{ id: 's1', name: 'The Lights', books: 3 }, { id: 's2', name: 'Lights Saga', books: 1 }]
            : [{ id: 's2', name: 'Lights Saga', books: 1 }, { id: 's3', name: 'Élan', books: 2 }]));
        render(<Harness target={{ kind: 'bookSeries', id: 's1', name: 'The Lights' }} />);
        await userEvent.click(screen.getByRole('button', { name: 'Merge with…' }));

        await waitFor(() => expect(screen.getAllByRole('radio')).toHaveLength(2));
        expect(mocks.getSeries).toHaveBeenCalledTimes(2);
        await userEvent.type(screen.getByRole('searchbox'), 'elan');
        expect(screen.getAllByRole('radio')).toHaveLength(1);
        await userEvent.clear(screen.getByRole('searchbox'));
        await userEvent.click(screen.getByRole('radio', { name: /Lights Saga/ }));
        expect(screen.getByText('Lights Saga becomes part of The Lights')).toBeInTheDocument();
        await userEvent.click(screen.getByRole('button', { name: 'Merge' }));

        await waitFor(() => expect(mocks.merge).toHaveBeenCalledWith('bookSeries', 's1', 's2', 's1'));
        expect(onChanged).toHaveBeenCalled();
        await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    });

    it('offers comic series of the same library only', async () => {
        mocks.getAllSeries.mockResolvedValue([{ id: 'c1', title: 'Harbor Watch', issues: 2, collectedEditions: 0 }, { id: 'c2', title: 'Harbour Watch', issues: 1, collectedEditions: 0 }]);
        render(<Harness target={{ kind: 'comicSeries', id: 'c1', name: 'Harbor Watch', libraryId: 'l9' }} />);
        await userEvent.click(screen.getByRole('button', { name: 'Merge with…' }));
        expect(await screen.findByRole('radio', { name: /Harbour Watch/ })).toBeInTheDocument();
        expect(mocks.getAllSeries).toHaveBeenCalledWith({ libraryId: 'l9', sort: 'Title' }, 's1');
    });

    it('renames, adds a pen name and removes one after asking', async () => {
        render(<Harness target={{ kind: 'person', id: 'p1', name: 'Ada Example' }} />);
        await userEvent.click(screen.getByRole('button', { name: 'Rename and other names' }));
        await screen.findByText('A. Example');

        await userEvent.type(screen.getByRole('textbox', { name: 'Shown as' }), ' Jr.');
        await userEvent.click(screen.getByRole('button', { name: 'Rename' }));
        await waitFor(() => expect(onChanged).toHaveBeenCalledWith('Ada Example Jr.'));
        expect(mocks.rename).toHaveBeenCalledWith('person', 'p1', 'Ada Example Jr.', 's1');

        await userEvent.type(screen.getByRole('textbox', { name: 'Add a pen name' }), 'Night Writer{Enter}');
        await waitFor(() => expect(mocks.addPersonName).toHaveBeenCalledWith('p1', 'Night Writer', 's1'));

        await userEvent.click(await screen.findByRole('button', { name: 'Remove A. Example' }));
        await waitFor(() => expect(mocks.forgetName).toHaveBeenCalledWith('person', 'p1', 'n1', 's1'));
    });

    it('says why a name was refused', async () => {
        mocks.addPersonName.mockRejectedValue({ isAxiosError: true, response: { status: 409, data: { detail: 'Merge the two instead.' } } });
        render(<Harness target={{ kind: 'person', id: 'p1', name: 'Ada Example' }} />);
        await userEvent.click(screen.getByRole('button', { name: 'Rename and other names' }));
        await userEvent.type(await screen.findByRole('textbox', { name: 'Add a pen name' }), 'Bo Second{Enter}');
        expect(await screen.findByRole('alert')).toHaveTextContent('Merge the two instead.');
    });
});
