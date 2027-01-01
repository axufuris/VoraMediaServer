import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import type { ReadingRequestType, RequestableTitle } from '../../../api/Discovery/readingRequestService';
import BookRequestsPage from './BookRequestsPage';

const mocks = vi.hoisted(() => ({ getTypes: vi.fn(), search: vi.fn(), request: vi.fn() }));

vi.mock('../../../api/Discovery/readingRequestService', () => ({ readingRequestService: mocks }));

const type = (name: 'EBook' | 'Audiobook' | 'Comic', change: Partial<ReadingRequestType> = {}): ReadingRequestType => ({ type: name, letsPersonChoose: false, startsOnBoth: false, ...change });
const title = (change: Partial<RequestableTitle> = {}): RequestableTitle => ({ externalId: 'hc:1', title: 'The Paper Lighthouse', author: 'Ada Example', year: 2026, hasBothFormats: true, ...change });

const renderAt = (path: string) => render(
    <MemoryRouter initialEntries={[path]}>
        <Routes>
            <Route path="/discovery/books" element={<BookRequestsPage />} />
            <Route path="/server/:serverId/discovery/books" element={<BookRequestsPage />} />
            <Route path="/server/:serverId/book/:id" element={<p>The book page</p>} />
            <Route path="/comic-series/:id" element={<p>The series page</p>} />
        </Routes>
    </MemoryRouter>
);

const open = async () => fireEvent.click(await screen.findByRole('button', { name: /The Paper Lighthouse/ }));

beforeEach(() => {
    mocks.getTypes.mockReset().mockResolvedValue([type('EBook'), type('Audiobook')]);
    mocks.search.mockReset().mockResolvedValue({ titles: [title()] });
    mocks.request.mockReset().mockResolvedValue({ requestStatus: 'Pending', autoApproved: false, messages: [] });
});

describe('requesting a book', () => {
    it('searches the picked format and sends the request to the server in the address', async () => {
        renderAt('/server/s1/discovery/books');
        fireEvent.click(await screen.findByRole('button', { name: 'Audiobooks' }));
        fireEvent.change(screen.getByLabelText('Title or author'), { target: { value: ' paper ' } });
        fireEvent.click(screen.getByRole('button', { name: 'Search' }));
        await open();

        expect(mocks.search).toHaveBeenCalledWith('Audiobook', 'paper', 's1');
        expect(screen.queryByRole('button', { name: 'Request both formats' })).not.toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Request audiobook' }));

        expect(await screen.findByText(/waiting for an administrator/)).toBeInTheDocument();
        expect(mocks.request).toHaveBeenCalledWith('Audiobook', title(), false, 's1');
        await open();
        expect(screen.queryByRole('button', { name: 'Request audiobook' })).not.toBeInTheDocument();
    });

    it('offers both formats when the server lets people choose', async () => {
        mocks.getTypes.mockResolvedValue([type('EBook', { letsPersonChoose: true })]);
        renderAt('/discovery/books?q=paper');
        await open();
        fireEvent.click(screen.getByRole('button', { name: 'Request both formats' }));

        await waitFor(() => expect(mocks.request).toHaveBeenCalledWith('EBook', title(), true, undefined));
    });

    it('opens the series page of a comic that is already in the library', async () => {
        mocks.getTypes.mockResolvedValue([type('Comic')]);
        mocks.search.mockResolvedValue({ titles: [title({ mediaItemId: 'b1' })] });
        renderAt('/discovery/books?q=paper');
        await open();

        fireEvent.click(screen.getByRole('button', { name: 'Open in the library' }));

        expect(await screen.findByText('The series page')).toBeInTheDocument();
    });

    it.each(['Audiobook', 'EBook'] as const)('opens a book of type %s that is already in the library', async format => {
        mocks.getTypes.mockResolvedValue([type(format)]);
        mocks.search.mockResolvedValue({ titles: [title({ mediaItemId: 'b1' })] });
        renderAt('/server/s1/discovery/books?q=paper');
        await open();
        fireEvent.click(screen.getByRole('button', { name: 'Open in the library' }));

        expect(await screen.findByText('The book page')).toBeInTheDocument();
    });

    it('says why a search failed, and when nothing can be requested', async () => {
        mocks.search.mockResolvedValue({ titles: [], message: 'Chaptarr didn’t answer.' });
        const { unmount } = renderAt('/discovery/books?q=paper');
        expect(await screen.findByText('Chaptarr didn’t answer.')).toBeInTheDocument();
        unmount();

        mocks.getTypes.mockResolvedValue([]);
        renderAt('/discovery/books');
        expect(await screen.findByText('Nothing to request here')).toBeInTheDocument();
    });
});
