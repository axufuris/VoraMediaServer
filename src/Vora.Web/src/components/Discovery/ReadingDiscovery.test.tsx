import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { DialogProvider } from '../../dialogs/Dialog';
import AdminDiscoveryPage from '../../pages/Admin/Discovery/DiscoveryPage';
import DiscoveryDetailsPage from '../../pages/Client/Discovery/DiscoveryDetailsPage';
import DiscoveryPage from '../../pages/Client/Discovery/DiscoveryPage';
import ReadingSearchRows from './ReadingSearchRows';

const mocks = vi.hoisted(() => ({
    getAdminConfigs: vi.fn(), updateAdminConfigs: vi.fn(), getRowItems: vi.fn(), getItemDetails: vi.fn(), searchReading: vi.fn(),
    getTypes: vi.fn(), match: vi.fn(), check: vi.fn(), toggle: vi.fn(), saveLayout: vi.fn(),
}));

vi.mock('../../api/Discovery/discoveryService', () => ({ discoveryService: {
    getAdminConfigs: mocks.getAdminConfigs, updateAdminConfigs: mocks.updateAdminConfigs, getRowItems: mocks.getRowItems,
    getItemDetails: mocks.getItemDetails, searchReading: mocks.searchReading,
} }));
vi.mock('../../api/Discovery/readingRequestService', () => ({ readingRequestService: { getTypes: mocks.getTypes, match: mocks.match } }));
vi.mock('../../api/Watchlist/watchlistService', () => ({ watchlistService: { getWatchlist: () => Promise.resolve([]), check: mocks.check, toggle: mocks.toggle } }));
vi.mock('../../api/Users/profileDeviceSettingsService', () => ({ profileDeviceSettingsService: { getDiscoveryLayout: () => Promise.resolve(null), saveDiscoveryLayout: mocks.saveLayout } }));
vi.mock('../../api/client', async importOriginal => ({ ...await importOriginal<object>(), profileIdForServer: () => 'profile-1' }));
vi.mock('../../hooks/useSignalREvent', () => ({ useSignalREvent: () => { } }));
vi.mock('../Admin/Features/FeatureToggle', () => ({ default: () => null }));

const row = (providerId: string, rowId: string, name: string, section: string, orderIndex: number) => ({ id: rowId, providerId, rowId, name, section, orderIndex, isEnabled: true });
const ROWS = [
    row('tmdb_discovery', 'popular', 'Popular films', 'Screen', 0),
    row('openlibrary_discovery', 'new', 'New books', 'EBook', 1),
    row('openlibrary_discovery', 'fantasy', 'Fantasy books', 'EBook', 2),
    row('librivox_discovery', 'librivox_new', 'New recordings', 'Audiobook', 3),
];
const BOOK = { externalId: 'OL1W', providerId: 'openlibrary_discovery', type: 'EBook', title: 'A Made-up Book', year: 1999, authors: [{ name: 'Ann Writer', externalId: 'OL1A' }], cast: [], trailers: [], sourceName: 'Open Library', sourceUrl: 'https://openlibrary.org/works/OL1W' };

function Address() {
    const { pathname, search } = useLocation();
    return <output data-testid="address">{pathname + search}</output>;
}

const open = (path: string) => render(
    <DialogProvider><MemoryRouter initialEntries={[path]}>
        <Address />
        <Routes>
            <Route path="/discovery" element={<DiscoveryPage />} />
            <Route path="/discovery/:providerId/:type/:externalId" element={<DiscoveryDetailsPage />} />
            <Route path="/discovery/:providerId/actor/:externalId" element={null} />
            <Route path="/admin" element={<AdminDiscoveryPage />} />
            <Route path="*" element={null} />
        </Routes>
    </MemoryRouter></DialogProvider>,
);
const address = () => screen.getByTestId('address').textContent;

beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
    sessionStorage.clear();
    localStorage.setItem('device_id', 'device-1');
    mocks.getAdminConfigs.mockResolvedValue(ROWS);
    mocks.updateAdminConfigs.mockResolvedValue(undefined);
    mocks.getRowItems.mockResolvedValue([]);
    mocks.searchReading.mockResolvedValue([]);
    mocks.getItemDetails.mockResolvedValue(BOOK);
    mocks.getTypes.mockResolvedValue([]);
    mocks.check.mockResolvedValue(false);
});

describe('Discover with books', () => {
    it('gives each kind its own tab and remembers the one picked', async () => {
        const page = open('/discovery');
        expect(await screen.findByText('Popular films')).toBeInTheDocument();
        expect(screen.queryByText('New books')).not.toBeInTheDocument();
        expect(screen.queryByRole('tab', { name: 'Comics' })).not.toBeInTheDocument();

        await userEvent.click(screen.getByRole('tab', { name: 'Books' }));
        expect(await screen.findByText('New books')).toBeInTheDocument();
        expect(screen.queryByText('Popular films')).not.toBeInTheDocument();

        page.unmount();
        open('/discovery');
        expect(await screen.findByText('New books')).toBeInTheDocument();
    });

    it('has no tabs on a server with only films and shows', async () => {
        mocks.getAdminConfigs.mockResolvedValue([ROWS[0]]);
        open('/discovery');
        expect(await screen.findByText('Popular films')).toBeInTheDocument();
        expect(screen.queryByRole('tab')).not.toBeInTheDocument();
    });

    it('leaves out a row of the server’s own that is empty', async () => {
        mocks.getAdminConfigs.mockResolvedValue([...ROWS, row('vora_reading', 'next_in_series_ebook', 'Next in your series', 'EBook', 4)]);
        open('/discovery?kind=EBook');
        expect(await screen.findAllByText('No items right now.')).toHaveLength(2);
        expect(screen.queryByText('Next in your series')).not.toBeInTheDocument();
    });

    it('opens a book in the library on its own page', async () => {
        mocks.getRowItems.mockResolvedValue([{ ...BOOK, inLibrary: true, mediaItemId: 'book-1' }]);
        open('/discovery?kind=EBook');
        await userEvent.click((await screen.findAllByText('A Made-up Book'))[0]);
        expect(address()).toBe('/book/book-1');
    });

    it('searches the kind that is open', async () => {
        mocks.searchReading.mockResolvedValue([BOOK]);
        open('/discovery?kind=Audiobook');
        await userEvent.type(await screen.findByRole('searchbox'), 'made-up{Enter}');
        expect(await screen.findByText('A Made-up Book')).toBeInTheDocument();
        expect(mocks.searchReading).toHaveBeenCalledWith('Audiobook', 'made-up', undefined);
        expect(screen.queryByText('New recordings')).not.toBeInTheDocument();
    });

    it('keeps the other tabs’ layout when one is customized', async () => {
        localStorage.setItem('client_discovery_layout_profile-1_device-1', JSON.stringify([{ uniqueId: 'tmdb_discovery_popular', isEnabled: false, orderIndex: 4, name: 'Popular films', providerName: 'TMDB' }]));
        open('/discovery?kind=EBook');
        await screen.findByText('New books');
        await userEvent.click(screen.getByRole('button', { name: 'Customize' }));
        await userEvent.click(await screen.findByRole('button', { name: /^Save/ }));
        await waitFor(() => expect(mocks.saveLayout).toHaveBeenCalled());
        const saved: { uniqueId: string; isEnabled: boolean }[] = JSON.parse(mocks.saveLayout.mock.calls[0][2]);
        expect(saved).toHaveLength(3);
        expect(saved.find(item => item.uniqueId === 'tmdb_discovery_popular')?.isEnabled).toBe(false);
    });
});

describe('a book found in Discover', () => {
    const at = '/discovery/openlibrary_discovery/EBook/OL1W';

    it('opens its author', async () => {
        open(at);
        await userEvent.click(await screen.findByRole('button', { name: 'Ann Writer' }));
        expect(address()).toBe('/discovery/openlibrary_discovery/actor/OL1A');
    });

    it('goes on the Want to Read list', async () => {
        mocks.toggle.mockResolvedValue(true);
        open(at);
        await userEvent.click(await screen.findByRole('button', { name: /want to read/i }));
        expect(mocks.toggle).toHaveBeenCalledWith({ externalId: 'OL1W', providerId: 'openlibrary_discovery' }, expect.objectContaining({ type: 'EBook', title: 'A Made-up Book', author: 'Ann Writer' }), undefined);
        await waitFor(() => expect(screen.getByRole('button', { name: /want to read/i })).toHaveAttribute('aria-pressed', 'true'));
    });

    it('has no Request where books can’t be requested', async () => {
        open(at);
        await screen.findByRole('heading', { name: 'A Made-up Book' });
        expect(screen.queryByRole('button', { name: 'Request' })).not.toBeInTheDocument();
    });

    it('asks for the same title on the request server', async () => {
        mocks.getTypes.mockResolvedValue([{ type: 'EBook', letsPersonChoose: false, startsOnBoth: false }]);
        mocks.match.mockResolvedValue({ title: { externalId: '77', title: 'A Made-up Book', hasBothFormats: false } });
        open(at);
        await userEvent.click(await screen.findByRole('button', { name: 'Request' }));
        expect(await screen.findByRole('dialog')).toBeInTheDocument();
        expect(mocks.match).toHaveBeenCalledWith('EBook', 'A Made-up Book', 'Ann Writer', undefined);
    });

    it('offers a search when the request server lists it differently', async () => {
        mocks.getTypes.mockResolvedValue([{ type: 'EBook', letsPersonChoose: false, startsOnBoth: false }]);
        mocks.match.mockResolvedValue({});
        open(at);
        await userEvent.click(await screen.findByRole('button', { name: 'Request' }));
        await userEvent.click(await screen.findByRole('button', { name: 'Search for it' }));
        expect(address()).toBe('/discovery/books?type=EBook&q=A+Made-up+Book');
    });

    it('offers the audiobook the library has', async () => {
        mocks.getItemDetails.mockResolvedValue({ ...BOOK, otherEditionId: 'audio-1' });
        open(at);
        await userEvent.click(await screen.findByRole('button', { name: 'Open the audiobook' }));
        expect(address()).toBe('/book/audio-1');
    });
});

describe('the search page’s books', () => {
    it('searches each kind the server has and survives one that fails', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => { });
        mocks.searchReading.mockImplementation((type: string) => (type === 'EBook' ? Promise.reject(new Error('offline')) : Promise.resolve([{ ...BOOK, type: 'Audiobook' }])));
        const onFound = vi.fn();
        render(<MemoryRouter><ReadingSearchRows query="made-up" onFound={onFound} /></MemoryRouter>);
        expect(await screen.findByText('Audiobooks in Discover')).toBeInTheDocument();
        expect(mocks.searchReading).toHaveBeenCalledTimes(2);
        expect(onFound).toHaveBeenLastCalledWith(true);
    });
});

describe('the Discover rows in the admin pages', () => {
    it('lists one kind at a time and saves them all', async () => {
        open('/admin');
        await userEvent.click(await screen.findByRole('tab', { name: 'Books' }));
        expect(screen.queryByText('Popular films')).not.toBeInTheDocument();
        await userEvent.click(screen.getByRole('switch', { name: 'Show Fantasy books' }));
        await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));
        const saved: { rowId: string; isEnabled: boolean }[] = mocks.updateAdminConfigs.mock.calls[0][0];
        expect(saved.map(known => [known.rowId, known.isEnabled])).toEqual([['popular', true], ['new', true], ['fantasy', false], ['librivox_new', true]]);
    });
});
