import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, useLocation } from 'react-router-dom';
import type { WatchlistItem } from '../../api/Watchlist/watchlistService';
import { DialogProvider } from '../../dialogs';
import WatchlistPage from '../../pages/Client/WatchlistPage';

const mocks = vi.hoisted(() => ({ getWatchlist: vi.fn(), toggle: vi.fn(), getTypes: vi.fn() }));

vi.mock('../../api/Watchlist/watchlistService', () => ({ watchlistService: { getWatchlist: mocks.getWatchlist, toggle: mocks.toggle } }));
vi.mock('../../api/Discovery/readingRequestService', () => ({ readingRequestService: { getTypes: mocks.getTypes } }));
vi.mock('../../hooks/useFeatureFlags', () => ({ useFeatureFlags: () => ({ discover: true }) }));
vi.mock('../../api/client', () => ({ apiClient: {}, profileIdForServer: () => 'p' }));
vi.mock('../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));

const entry = (id: string, changes: Partial<WatchlistItem>): WatchlistItem => ({
    id, profileId: 'p', externalId: id, providerId: 'isbn', type: 'EBook', title: id, addedAt: '2026-12-31T00:00:00Z', ...changes,
});

const Address = () => {
    const { pathname, search } = useLocation();
    return <output data-testid="address">{pathname + search}</output>;
};

const show = () => render(<DialogProvider><MemoryRouter><WatchlistPage /><Address /></MemoryRouter></DialogProvider>);

beforeEach(() => {
    window.sessionStorage.clear();
    mocks.getTypes.mockResolvedValue([{ type: 'EBook', letsPersonChoose: false, startsOnBoth: false }]);
    mocks.toggle.mockReset().mockResolvedValue(false);
    mocks.getWatchlist.mockResolvedValue([
        entry('Heat', { type: 'Movie' }),
        entry('Salt', { mediaItemId: 'b1', author: 'Ada Example' }),
        entry('Stone', { author: 'Bo Sample, Cy Other' }),
        entry('Sand', { isRequested: true }),
        entry('Harbor Watch', { type: 'Comic', mediaItemId: 's1', releaseDate: '2016-01-01' }),
        entry('Night Train', { type: 'Audiobook', mediaItemId: 'b2' }),
    ]);
});

describe('the watchlist with books on it', () => {
    it('keeps books off the movies tab and gives each format its own', async () => {
        show();
        expect(await screen.findByText('Heat')).toBeInTheDocument();
        expect(screen.queryByText('Salt')).not.toBeInTheDocument();

        fireEvent.click(screen.getByRole('button', { name: 'E-books' }));

        expect(screen.queryByText('Heat')).not.toBeInTheDocument();
        expect(screen.getAllByRole('heading', { level: 2 }).map(heading => heading.textContent)).toEqual(['In Library', 'Not Yet in Library']);
        expect(screen.getByText('Ada Example')).toBeInTheDocument();

        fireEvent.click(screen.getByRole('button', { name: 'Audiobooks' }));
        expect(screen.getByText('Night Train')).toBeInTheDocument();
    });

    it('finds a missing book to request by its title and first author', async () => {
        show();
        fireEvent.click(await screen.findByRole('button', { name: 'E-books' }));
        await waitFor(() => expect(mocks.getTypes).toHaveBeenCalled());
        fireEvent.contextMenu(screen.getByText('Stone'));
        fireEvent.click(await screen.findByText('Find it to request'));

        expect(screen.getByTestId('address')).toHaveTextContent('/discovery/books?type=EBook&q=Stone+Bo+Sample');
    });

    it('gives comics a tab whose tiles open the series', async () => {
        show();
        fireEvent.click(await screen.findByRole('button', { name: 'Comics' }));
        expect(screen.getByText('2016')).toBeInTheDocument();

        fireEvent.contextMenu(screen.getByText('Harbor Watch'));
        expect(await screen.findByText('Remove from Want to Read')).toBeInTheDocument();
        fireEvent.click(screen.getByText('Go to series'));

        expect(screen.getByTestId('address')).toHaveTextContent('/comic-series/s1');
    });

    it('takes a book off and never offers to request one that is already requested', async () => {
        show();
        fireEvent.click(await screen.findByRole('button', { name: 'E-books' }));
        fireEvent.contextMenu(screen.getByText('Sand'));
        expect(screen.queryByText('Find it to request')).not.toBeInTheDocument();
        fireEvent.click(await screen.findByText('Remove from Want to Read'));

        await waitFor(() => expect(mocks.toggle).toHaveBeenCalledWith({ externalId: 'Sand', providerId: 'isbn' }, expect.objectContaining({ type: 'EBook', title: 'Sand' }), undefined));
    });
});
