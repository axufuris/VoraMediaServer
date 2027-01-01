import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { DialogProvider } from '../../../dialogs/Dialog';
import DiscoveryPage from './DiscoveryPage';
import DiscoveryDetailsPage from './DiscoveryDetailsPage';

const mocks = vi.hoisted(() => ({
    getAdminConfigs: vi.fn(),
    getItemDetails: vi.fn(),
    getRequestStatus: vi.fn(),
    getWatchlist: vi.fn(),
    check: vi.fn(),
    getDiscoveryLayout: vi.fn(),
}));

vi.mock('../../../api/Discovery/discoveryService', () => ({
    discoveryService: {
        getAdminConfigs: mocks.getAdminConfigs,
        getItemDetails: mocks.getItemDetails,
        getRequestStatus: mocks.getRequestStatus,
        getRowItems: () => Promise.resolve([]),
        getTheaterAutoLoad: () => Promise.resolve(false),
    },
}));
vi.mock('../../../api/Discovery/readingRequestService', () => ({ readingRequestService: { getTypes: () => Promise.resolve([]) } }));
vi.mock('../../../api/Watchlist/watchlistService', () => ({ watchlistService: { getWatchlist: mocks.getWatchlist, check: mocks.check } }));
vi.mock('../../../api/Users/profileDeviceSettingsService', () => ({ profileDeviceSettingsService: { getDiscoveryLayout: mocks.getDiscoveryLayout } }));
vi.mock('../../../api/client', async importOriginal => ({ ...await importOriginal<object>(), profileIdForServer: () => 'profile-1' }));
vi.mock('../../../hooks/useSignalREvent', () => ({ useSignalREvent: () => { } }));

const never = () => new Promise(() => { });

const renderAt = (path: string) => render(
    <DialogProvider><MemoryRouter initialEntries={[path]}>
        <Routes>
            <Route path="/discovery" element={<DiscoveryPage />} />
            <Route path="/discovery/:providerId/:type/:externalId" element={<DiscoveryDetailsPage />} />
        </Routes>
    </MemoryRouter></DialogProvider>
);

beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
    localStorage.setItem('device_id', 'device-1');
    mocks.getAdminConfigs.mockResolvedValue([{ providerId: 'tmdb', rowId: 'popular', name: 'Popular now', isEnabled: true }]);
    mocks.getWatchlist.mockResolvedValue([]);
    mocks.getDiscoveryLayout.mockResolvedValue(null);
    mocks.getItemDetails.mockResolvedValue({ externalId: '42', providerId: 'tmdb', type: 'Movie', title: 'A Sample Film', cast: [], trailers: [] });
    mocks.check.mockResolvedValue(false);
    mocks.getRequestStatus.mockResolvedValue(null);
});

describe('Discover', () => {
    it('asks for the rows and the watchlist without waiting for the saved layout', async () => {
        mocks.getDiscoveryLayout.mockImplementation(never);
        renderAt('/discovery');

        await waitFor(() => expect(mocks.getAdminConfigs).toHaveBeenCalled());
        expect(mocks.getWatchlist).toHaveBeenCalled();
    });

    it('still shows its rows when the saved layout cannot be read', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => { });
        mocks.getDiscoveryLayout.mockRejectedValue(new Error('offline'));
        renderAt('/discovery');

        expect(await screen.findByText('Popular now')).toBeTruthy();
    });
});

describe('a Discover title', () => {
    it('checks the watchlist and the request while the details load', async () => {
        mocks.getItemDetails.mockImplementation(never);
        renderAt('/discovery/tmdb/Movie/42');

        await waitFor(() => expect(mocks.check).toHaveBeenCalled());
        expect(mocks.getRequestStatus).toHaveBeenCalled();
    });

    it('still opens when the watchlist check fails', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => { });
        mocks.check.mockRejectedValue(new Error('offline'));
        renderAt('/discovery/tmdb/Movie/42');

        expect((await screen.findAllByText('A Sample Film')).length).toBeGreaterThan(0);
    });
});
