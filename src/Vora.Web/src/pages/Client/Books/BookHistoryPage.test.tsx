import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import BookHistoryPage from './BookHistoryPage';

const mocks = vi.hoisted(() => ({ getHistory: vi.fn(), removeHistory: vi.fn(), confirm: vi.fn() }));

vi.mock('../../../api/Books/bookService', () => ({ bookService: { getHistory: mocks.getHistory, removeHistory: mocks.removeHistory } }));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: vi.fn() }) }));

const entry = (id: string, title: string, finishedAt: string | null = null) => ({
    id, bookId: `book-${id}`, title, authors: 'Ada Writer', startedAt: '2026-12-01T10:00:00Z', lastListenedAt: '2026-12-02T10:00:00Z', finishedAt, progress: 0.34, deviceName: 'Web Browser',
});

const renderPage = (path = '/listening-history') => render(
    <MemoryRouter initialEntries={[path]}>
        <Routes>
            <Route path="/listening-history" element={<BookHistoryPage format="Audiobook" />} />
            <Route path="/server/:serverId/listening-history" element={<BookHistoryPage format="Audiobook" />} />
            <Route path="/reading-history" element={<BookHistoryPage format="EBook" />} />
        </Routes>
    </MemoryRouter>,
);

beforeEach(() => {
    vi.clearAllMocks();
    mocks.getHistory.mockResolvedValue({ total: 2, canRemove: true, items: [entry('1', 'Long Walk'), entry('2', 'Night Train', '2026-12-02T10:00:00Z')] });
    mocks.removeHistory.mockResolvedValue({ removed: 1, stillPlaying: 0 });
    mocks.confirm.mockResolvedValue(true);
});

describe('BookHistoryPage', () => {
    it('shows how far each book got, from the server in the address', async () => {
        renderPage('/server/second/listening-history');

        expect(await screen.findByText('34%')).toBeInTheDocument();
        expect(screen.getByText('Finished')).toBeInTheDocument();
        expect(mocks.getHistory).toHaveBeenCalledWith('Audiobook', 0, 25, 'second');
    });

    it('lists only e-books, in reading words', async () => {
        renderPage('/reading-history');

        expect(await screen.findByRole('heading', { name: 'Reading history' })).toBeInTheDocument();
        expect(screen.getByText('Last read')).toBeInTheDocument();
        expect(mocks.getHistory).toHaveBeenCalledWith('EBook', 0, 25, undefined);
    });

    it('removes one entry after asking, then loads the list again', async () => {
        renderPage();
        await screen.findByText('Long Walk');

        fireEvent.click(screen.getAllByRole('button', { name: /remove/i })[0]);

        await waitFor(() => expect(mocks.removeHistory).toHaveBeenCalledWith(['1'], undefined));
        expect(mocks.confirm).toHaveBeenCalled();
        await waitFor(() => expect(mocks.getHistory).toHaveBeenCalledTimes(2));
    });

    it.each([
        ['/reading-history', 'This entry is deleted from the history and stops counting in your reading history.'],
        ['/listening-history', 'This play is deleted from the history and stops counting in your listening history.'],
    ])('asks in the words of %s', async (path, words) => {
        renderPage(path);
        await screen.findByText('Long Walk');

        fireEvent.click(screen.getAllByRole('button', { name: /remove/i })[0]);

        await waitFor(() => expect(mocks.confirm).toHaveBeenCalledWith(expect.objectContaining({ message: expect.stringContaining(words) })));
    });

    it('offers no removal when the server says this profile may not', async () => {
        mocks.getHistory.mockResolvedValue({ total: 1, canRemove: false, items: [entry('1', 'Long Walk')] });
        renderPage();

        await screen.findByText('Long Walk');
        expect(screen.queryByRole('button', { name: /remove/i })).toBeNull();
    });
});
