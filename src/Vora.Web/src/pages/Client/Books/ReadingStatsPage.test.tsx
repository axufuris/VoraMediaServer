import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import type { ReadingStats } from '../../../api/Books/readingStatsService';
import ReadingStatsPage from './ReadingStatsPage';

const mocks = vi.hoisted(() => ({ get: vi.fn() }));
vi.mock('../../../api/Books/readingStatsService', () => ({ readingStatsService: { get: mocks.get } }));
vi.mock('../../../hooks/useSignalREvent', () => ({ useSignalREvent: vi.fn() }));

const stats = (changes: Partial<ReadingStats> = {}): ReadingStats => ({
    year: 2025, years: [2025, 2023], books: 2, audiobooks: 1, comics: 0, audiobookSeconds: 5400, pages: 640, withoutDate: 0,
    periods: Array.from({ length: 12 }, (_, index) => ({ year: 2025, month: index + 1, books: index === 2 ? 2 : 0, audiobooks: index === 2 ? 1 : 0, comics: 0 })),
    authors: [{ name: 'Ada Writer', titles: 2 }], genres: [], comicSeries: [], totalTitles: 3,
    titles: [{ id: 'read-1', mediaItemId: 'salt', kind: 'EBook', title: 'Salt', finishedAt: '2025-03-05T12:00:00Z' }],
    ...changes,
});

const Address = () => <output>{useLocation().pathname}</output>;
const renderPage = (path: string) => render(
    <MemoryRouter initialEntries={[path]}>
        <Address />
        <Routes>
            <Route path="/reading-stats" element={<ReadingStatsPage />} />
            <Route path="/server/:serverId/reading-stats" element={<ReadingStatsPage />} />
            <Route path="*" element={null} />
        </Routes>
    </MemoryRouter>,
);

beforeEach(() => {
    vi.clearAllMocks();
    mocks.get.mockResolvedValue(stats());
});

describe('ReadingStatsPage', () => {
    it('shows the year in the address from the server in the address', async () => {
        renderPage('/server/second/reading-stats?year=2025');

        expect(await screen.findByText('Books read')).toBeInTheDocument();
        expect(screen.getByText('1.5')).toBeInTheDocument();
        expect(screen.queryByText('Comics read')).not.toBeInTheDocument();
        expect(screen.getByText('March 2025: 2 books, 1 audiobook')).toBeInTheDocument();
        expect(mocks.get).toHaveBeenCalledWith(2025, 'second');
    });

    it('starts on this year and changes to all time', async () => {
        renderPage('/reading-stats');
        await screen.findByText('Books read');
        expect(mocks.get).toHaveBeenCalledWith(new Date().getFullYear(), undefined);

        fireEvent.click(screen.getByRole('button', { name: 'All time' }));

        await waitFor(() => expect(mocks.get).toHaveBeenCalledWith(null, undefined));
    });

    it('opens on the last year with a finished title when this year has none', async () => {
        mocks.get.mockResolvedValueOnce(stats({ year: new Date().getFullYear(), totalTitles: 0, titles: [] }));
        renderPage('/reading-stats');

        expect(await screen.findByText('Finished each month of 2025')).toBeInTheDocument();
        expect(mocks.get).toHaveBeenLastCalledWith(2025, undefined);
        expect(screen.getByRole('button', { name: '2025' })).toHaveAttribute('aria-pressed', 'true');
    });

    it('opens a finished book on its server', async () => {
        renderPage('/server/second/reading-stats?year=2025');

        fireEvent.click(await screen.findByText('Salt'));

        expect(screen.getByText('/server/second/book/salt')).toBeInTheDocument();
    });

    it('says when a year is empty and how many have no date', async () => {
        mocks.get.mockResolvedValue(stats({ totalTitles: 0, titles: [], withoutDate: 1 }));
        renderPage('/reading-stats?year=2024');

        expect(await screen.findByText('Nothing finished in 2024')).toBeInTheDocument();
        expect(screen.getByText("1 more title is marked as read without a date, so it isn't counted.")).toBeInTheDocument();
    });

    it('offers another try when loading fails', async () => {
        mocks.get.mockRejectedValueOnce(new Error('offline'));
        renderPage('/reading-stats');

        fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));

        expect(await screen.findByText('Books read')).toBeInTheDocument();
    });
});
