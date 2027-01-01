import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import HistoryRow from './HistoryRow';
import { useHistoryRemoval } from './useHistoryRemoval';
import { confirmationText, type HistoryEntry } from './historyRemoval';
import type { RemovedHistoryVM } from '../../api/Media/historyService';

const dialog = vi.hoisted(() => ({ confirm: vi.fn(), alert: vi.fn() }));
vi.mock('../../dialogs', () => ({ useDialog: () => dialog }));

const send = vi.fn<(ids: string[]) => Promise<RemovedHistoryVM>>();
const onChanged = vi.fn();
const sitting: HistoryEntry = { title: 'Armageddon', ids: ['a', 'b'] };

function Table() {
    const removal = useHistoryRemoval('watch', send, onChanged);
    return (
        <>
            <table><tbody><HistoryRow entry={sitting} removal={removal}><td>Armageddon</td></HistoryRow></tbody></table>
            {removal.menu}
        </>
    );
}

describe('removing a row from the history', () => {
    beforeEach(() => {
        vi.clearAllMocks();
        dialog.confirm.mockResolvedValue(true);
        dialog.alert.mockResolvedValue(undefined);
        send.mockResolvedValue({ removed: 2, stillPlaying: 0 });
    });

    it('offers it on right-click, and sends every play of a group once confirmed', async () => {
        render(<Table />);
        fireEvent.contextMenu(screen.getByText('Armageddon'), { clientX: 20, clientY: 20 });
        fireEvent.click(screen.getByRole('menuitem', { name: 'Remove from history' }));

        await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
        expect(send).toHaveBeenCalledWith(['a', 'b']);
        const message = dialog.confirm.mock.calls[0][0].message as string;
        expect(message).toContain('These 2 plays');
        expect(message).toContain('Most Watched and Popular');
        expect(message).toContain('Watched marks, resume points and Continue Watching stay as they are');
    });

    it('sends nothing when the confirmation is cancelled', async () => {
        dialog.confirm.mockResolvedValue(false);
        render(<Table />);
        fireEvent.click(screen.getByRole('button', { name: 'Remove Armageddon from history' }));

        await waitFor(() => expect(dialog.confirm).toHaveBeenCalled());
        expect(send).not.toHaveBeenCalled();
        expect(onChanged).not.toHaveBeenCalled();
    });

    it('says so when a play is still going', async () => {
        send.mockResolvedValue({ removed: 1, stillPlaying: 1 });
        render(<Table />);
        fireEvent.click(screen.getByRole('button', { name: 'Remove Armageddon from history' }));

        await waitFor(() => expect(dialog.alert).toHaveBeenCalledWith(expect.objectContaining({ title: 'Still playing' })));
        expect(onChanged).toHaveBeenCalled();
    });

    it('says a refused profile needs an admin, and loads the page again', async () => {
        send.mockRejectedValue(Object.assign(new Error('403'), { isAxiosError: true, response: { status: 403 } }));
        render(<Table />);
        fireEvent.click(screen.getByRole('button', { name: 'Remove Armageddon from history' }));

        await waitFor(() => expect(dialog.alert).toHaveBeenCalledWith(expect.objectContaining({ message: "This profile can't remove plays from the history. Ask an admin to do it." })));
        await waitFor(() => expect(onChanged).toHaveBeenCalled());
    });

    it('explains a server that does not know the option yet', async () => {
        send.mockRejectedValue(Object.assign(new Error('404'), { isAxiosError: true, response: { status: 404 } }));
        render(<Table />);
        fireEvent.click(screen.getByRole('button', { name: 'Remove Armageddon from history' }));

        await waitFor(() => expect(dialog.alert).toHaveBeenCalledWith(expect.objectContaining({ title: 'Could not remove it' })));
        expect(onChanged).not.toHaveBeenCalled();
    });

    it('calls a reading of a comic an entry, not a play', () => {
        expect(confirmationText({ title: 'Tin Harbor #1', ids: ['1'] }, 'comics')).toContain('This entry is deleted');
        expect(confirmationText({ title: 'Tin Harbor #1', ids: ['1', '2'] }, 'comics')).toContain('These 2 entries are deleted');
    });
});
