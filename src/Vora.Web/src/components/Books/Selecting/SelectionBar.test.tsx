import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { readingEditService, type ReadingEdits } from '../../../api/Books/readingEditService';
import { bookService, type ReadingState } from '../../../api/Books/bookService';
import { DialogProvider } from '../../../dialogs';
import { StorageKeys } from '../../../utils/storageKeys';
import SelectionBar from './SelectionBar';
import { useHeldReload, useSelection } from './useSelection';

const titles = [{ id: 'a', title: 'Ferry' }, { id: 'b', title: 'Salt' }, { id: 'c', title: 'Tide' }];
const edits: ReadingEdits = { title: 'Ferry', authors: ['Ada Example'], narrators: [], genres: ['Mystery'], publisher: 'Small Press', lockedFields: ['Title'] };
const reload = vi.fn();

function Page() {
    const selection = useSelection();
    const { whileHeld } = useHeldReload(reload);
    return selection.isOn
        ? <SelectionBar kind="book" titles={titles} libraryId="lib" selection={selection} whileHeld={whileHeld} serverId="s1" />
        : <button type="button" onClick={() => selection.choose(['c', 'a'])}>Start</button>;
}

const start = () => {
    render(<DialogProvider><Page /></DialogProvider>);
    fireEvent.click(screen.getByRole('button', { name: 'Start' }));
};

describe('SelectionBar', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        reload.mockClear();
        localStorage.setItem(StorageKeys.isServerAdmin, 'true');
    });

    it('marks the picked titles one after the other and reloads once', async () => {
        const mark = vi.spyOn(bookService, 'markFinished').mockResolvedValue({} as ReadingState);
        start();
        expect(screen.getByRole('status')).toHaveTextContent('2 selected');

        fireEvent.click(screen.getByRole('button', { name: 'Mark as read' }));

        await screen.findByRole('button', { name: 'Start' });
        expect(mark.mock.calls).toEqual([['a', 's1'], ['c', 's1']]);
        expect(reload).toHaveBeenCalledTimes(1);
    });

    it('keeps what failed selected and names it', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => undefined);
        vi.spyOn(bookService, 'markFinished').mockResolvedValueOnce({} as ReadingState).mockRejectedValueOnce(new Error('no'));
        start();

        fireEvent.click(screen.getByRole('button', { name: 'Mark as read' }));

        expect(await screen.findByText("1 of 2 couldn't be changed")).toBeInTheDocument();
        expect(screen.getByText('1 selected')).toBeInTheDocument();
    });

    it('changes only what is ticked, locks it, and numbers the series in order', async () => {
        vi.spyOn(readingEditService, 'getEdits').mockResolvedValue(edits);
        const save = vi.spyOn(readingEditService, 'saveEdits').mockResolvedValue();
        start();
        fireEvent.click(screen.getByRole('button', { name: 'Edit details…' }));

        fireEvent.click(screen.getByRole('checkbox', { name: 'Series' }));
        fireEvent.change(screen.getByRole('textbox', { name: 'New value for Series' }), { target: { value: 'Night Roads' } });
        fireEvent.click(screen.getByRole('checkbox', { name: /Number them/ }));
        fireEvent.change(screen.getByRole('spinbutton', { name: 'First number' }), { target: { value: '4' } });
        fireEvent.click(screen.getByRole('button', { name: 'Change 2 books' }));

        await waitFor(() => expect(save).toHaveBeenCalledTimes(2));
        expect(save.mock.calls[0]).toEqual(['book', 'a', expect.objectContaining({ seriesName: 'Night Roads', seriesPosition: 4, publisher: 'Small Press', genres: ['Mystery'], lockedFields: ['Title', 'Series'] }), 's1']);
        expect(save.mock.calls[1]).toEqual(['book', 'c', expect.objectContaining({ seriesPosition: 5 }), 's1']);
    });

    it('offers only the reading marks to someone who is not an admin', () => {
        localStorage.setItem(StorageKeys.isServerAdmin, 'false');
        start();

        expect(screen.queryByRole('button', { name: 'Edit details…' })).not.toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Add to collection…' })).not.toBeInTheDocument();
    });
});
