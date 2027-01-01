import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { LogEntryVM } from '../../api/System/logsService';
import LogsPage from './LogsPage';

const mocks = vi.hoisted(() => ({ query: vi.fn(), live: { current: null as ((batch: LogEntryVM[]) => void) | null } }));

vi.mock('../../api/System/logsService', async original => ({
    ...await original<typeof import('../../api/System/logsService')>(),
    logsService: { query: mocks.query, getCategories: () => Promise.resolve([]), getLevels: () => Promise.resolve({ defaultLevel: 'Information', overrides: {} }) },
}));
vi.mock('../../hooks/useSignalREvent', () => ({ useSignalREvent: (_name: string, handler: (batch: LogEntryVM[]) => void) => { mocks.live.current = handler; } }));
vi.mock('../../dialogs', () => ({ useDialog: () => ({ alert: vi.fn(), confirm: vi.fn() }) }));

const line = (id: number, message: string, scope?: LogEntryVM['scope']): LogEntryVM => ({
    id, timestampUtc: new Date().toISOString(), level: 'Warning', category: 'Vora.Scan', eventId: 0, message, hasException: false, scope,
});
const salt = { item: 'Salt', itemId: 'b1', library: 'Shelf', libraryId: 'l1', job: 'Scan' };

const open = (address = '/admin/tasks/logs') => render(<MemoryRouter initialEntries={[address]}><LogsPage /></MemoryRouter>);

describe('LogsPage', () => {
    beforeEach(() => {
        mocks.query.mockReset().mockResolvedValue({ entries: [line(1, 'Torn page', salt)], nextBeforeId: null, totalBuffered: 1 });
    });

    it('shows what a line is about and keeps only its book when that is picked', async () => {
        open();
        fireEvent.click(await screen.findByText('Torn page'));
        expect(screen.getByText('Job: Scan')).toBeInTheDocument();

        fireEvent.click(screen.getByTitle('Show only lines about Salt'));
        await waitFor(() => expect(mocks.query).toHaveBeenLastCalledWith(expect.objectContaining({ itemId: 'b1' }), undefined));

        fireEvent.click(screen.getByRole('button', { name: 'Stop showing only Salt' }));
        await waitFor(() => expect(mocks.query).toHaveBeenLastCalledWith(expect.objectContaining({ itemId: undefined }), undefined));
    });

    it('opens on one book from a link, over all time, also for lines that come in later', async () => {
        open('/admin/tasks/logs?itemId=b1&item=Salt');
        await screen.findByText('Torn page');
        expect(mocks.query).toHaveBeenLastCalledWith(expect.objectContaining({ itemId: 'b1', sinceUtc: undefined }), undefined);

        act(() => {
            mocks.live.current?.([line(2, 'About another', { ...salt, itemId: 'b2' }), line(3, 'Also Salt', salt)]);
        });
        expect(await screen.findByText('Also Salt')).toBeInTheDocument();
        expect(screen.queryByText('About another')).toBeNull();
    });

    it('says that older lines are in the files when it has none about the book', async () => {
        mocks.query.mockResolvedValue({ entries: [], nextBeforeId: null, totalBuffered: 0 });
        open('/admin/tasks/logs?itemId=b1&item=Salt');
        expect(await screen.findByText(/Nothing about Salt in the lines kept here/)).toBeInTheDocument();
    });
});
