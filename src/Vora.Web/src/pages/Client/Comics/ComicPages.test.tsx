import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useParams, useSearchParams } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { announceSavedComic } from '../../../components/Comics/savedPlace';
import { madeUpIssue, madeUpIssueDetails, madeUpSeriesDetails, madeUpState } from '../../../components/Comics/madeUpComics';
import { DialogProvider } from '../../../dialogs';
import { StorageKeys } from '../../../utils/storageKeys';
import ComicIssuePage from './ComicIssuePage';
import ComicSeriesPage from './ComicSeriesPage';

const mocks = vi.hoisted(() => ({ getSeries: vi.fn(), getIssue: vi.fn(), getAllIssues: vi.fn(), markFinished: vi.fn(), markSeries: vi.fn(), findMatches: vi.fn(), chooseMatch: vi.fn(), refreshDetails: vi.fn() }));
const requests = vi.hoisted(() => ({ getMissingIssues: vi.fn(), request: vi.fn() }));

const favorites = vi.hoisted(() => ({ getFavorites: vi.fn(), addFavorite: vi.fn(), removeFavorite: vi.fn() }));

vi.mock('../../../api/Favorites/favoriteService', () => ({ favoriteService: favorites }));
vi.mock('../../../api/Comics/comicService', () => ({ comicService: mocks }));
vi.mock('../../../api/Discovery/readingRequestService', () => ({ readingRequestService: requests }));
vi.mock('../../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));

const Reader = () => {
    const version = useSearchParams()[0].get('version');
    return <p>Reading {useParams().id} from {version ?? 'the best file'}</p>;
};

const show = (path: string) => render(
    <DialogProvider>
        <MemoryRouter initialEntries={[path]}>
            <Routes>
                <Route path="/comic-series/:id" element={<ComicSeriesPage />} />
                <Route path="/comic/:id" element={<ComicIssuePage />} />
                <Route path="/read-comic/:id" element={<Reader />} />
                <Route path="/edit-panels/:id" element={<p>Editing the panels</p>} />
            </Routes>
        </MemoryRouter>
    </DialogProvider>,
);

beforeEach(() => {
    vi.clearAllMocks();
    requests.getMissingIssues.mockResolvedValue([]);
    localStorage.clear();
    favorites.getFavorites.mockResolvedValue({ titles: ['s2'], series: [], people: [] });
    favorites.addFavorite.mockResolvedValue(undefined);
    mocks.getSeries.mockResolvedValue(madeUpSeriesDetails());
    mocks.getIssue.mockResolvedValue(madeUpIssueDetails(2));
    mocks.getAllIssues.mockResolvedValue([madeUpIssue(1), madeUpIssue(2)]);
    mocks.markFinished.mockResolvedValue(madeUpState());
    mocks.markSeries.mockResolvedValue(undefined);
});

describe('ComicSeriesPage', () => {
    it('opens the issue that is up next and has no run pills for one run', async () => {
        mocks.getSeries.mockResolvedValue(madeUpSeriesDetails({ upNext: { kind: 'Next', issue: madeUpIssue(8) } }));
        show('/comic-series/s1');

        expect(await screen.findByText('Harbor Watch #8')).toBeInTheDocument();
        expect(screen.queryByRole('navigation', { name: 'Runs' })).toBeNull();
        fireEvent.click(screen.getByRole('button', { name: 'Read next issue' }));
        expect(screen.getByText('Reading i8 from the best file')).toBeInTheDocument();
    });

    it('opens on the run being read and changes runs', async () => {
        const runs = [{ id: 'r1', title: 'Vol. 1 (2016)', issues: 42, unread: 0 }, { id: 'r2', title: 'Vol. 2 (2020)', issues: 9, unread: 9 }];
        mocks.getSeries.mockResolvedValue(madeUpSeriesDetails({ runs, upNext: { kind: 'Continue', issue: madeUpIssue(3, { runId: 'r2', pageIndex: 8, progress: 0.4 }) } }));
        show('/comic-series/s1');

        expect(await screen.findByText('Harbor Watch #3 · Page 9 of 22')).toBeInTheDocument();
        await waitFor(() => expect(mocks.getAllIssues).toHaveBeenCalledWith({ seriesId: 's1', runId: 'r2', collected: false }, undefined));
        fireEvent.click(screen.getByRole('button', { name: 'Vol. 1 (2016)' }));
        await waitFor(() => expect(mocks.getAllIssues).toHaveBeenLastCalledWith({ seriesId: 's1', runId: 'r1', collected: false }, undefined));
    });

    it('marks everything up to an issue as read', async () => {
        show('/comic-series/s1');

        fireEvent.contextMenu(await screen.findByText('#2'));
        fireEvent.click(await screen.findByRole('menuitem', { name: 'Mark this and earlier as read' }));

        expect(mocks.markSeries).toHaveBeenCalledWith('s1', true, 'i2', undefined);
    });

    it('asks for one issue the library is missing', async () => {
        const missing = { externalId: '18166#3', title: 'Harbor Watch #3', issueNumber: '3', hasBothFormats: false };
        requests.getMissingIssues.mockResolvedValue([missing]);
        requests.request.mockResolvedValue({ requestStatus: 'Pending', autoApproved: false });
        show('/comic-series/s1');

        expect(await screen.findByRole('heading', { name: /Missing from this series/ })).toBeInTheDocument();
        fireEvent.click(screen.getByText('#3'));
        fireEvent.click(await screen.findByRole('button', { name: 'Request this issue' }));

        expect(await screen.findByText(/is requested and waiting for an administrator/)).toBeInTheDocument();
        expect(requests.request).toHaveBeenCalledWith('Comic', missing, false, undefined);
    });

    it('has no row of missing issues when none can be asked for', async () => {
        show('/comic-series/s1');
        await screen.findByText('#2');
        expect(screen.queryByText('Missing from this series')).toBeNull();
    });

    it('keeps its collected editions in a row of their own', async () => {
        mocks.getSeries.mockResolvedValue(madeUpSeriesDetails({ collectedEditions: 1 }));
        mocks.getAllIssues.mockImplementation(({ collected }: { collected?: boolean }) =>
            Promise.resolve(collected ? [madeUpIssue(90, { kind: 'TradePaperback', isCollected: true, number: null, volumeNumber: 1 })] : [madeUpIssue(1)]));
        show('/comic-series/s1');

        expect(await screen.findByRole('heading', { name: 'Collected editions' })).toBeInTheDocument();
        expect(screen.getByText('Trade paperback')).toBeInTheDocument();
    });

    it('lets an admin match the run on show to another series', async () => {
        localStorage.setItem(StorageKeys.isServerAdmin, 'true');
        const match = { providerId: 'metron', providerName: 'Metron', externalId: '77', name: 'Harbor Watch', startYear: 2020, publisher: 'Gull Press', issues: 9 };
        mocks.findMatches.mockResolvedValue({ name: 'Harbor Watch', year: 2020, matches: [match], unavailable: [] });
        mocks.chooseMatch.mockResolvedValue(undefined);
        const runs = [{ id: 'r1', title: 'Vol. 1 (2016)', issues: 42, unread: 42, startYear: 2016 }, { id: 'r2', title: 'Vol. 2 (2020)', issues: 9, unread: 9, startYear: 2020 }];
        mocks.getSeries.mockResolvedValue(madeUpSeriesDetails({ runs }));
        show('/comic-series/s1');

        fireEvent.click(await screen.findByRole('button', { name: 'Vol. 2 (2020)' }));
        fireEvent.click(screen.getByRole('button', { name: 'More' }));
        fireEvent.click(screen.getByRole('menuitem', { name: 'Fix match for Vol. 2 (2020)' }));
        fireEvent.click(await screen.findByRole('radio', { name: /Harbor Watch \(2020\).*9 issues/ }));
        fireEvent.click(screen.getByRole('button', { name: 'Apply match' }));

        expect(mocks.findMatches).toHaveBeenCalledWith('r2', 'Harbor Watch', '2020', undefined);
        expect(mocks.chooseMatch).toHaveBeenCalledWith('r2', match, undefined);
        await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    });

    it('asks for the details again and keeps both from other people', async () => {
        show('/comic-series/s1').unmount();
        localStorage.setItem(StorageKeys.isServerAdmin, 'true');
        mocks.refreshDetails.mockResolvedValue(undefined);
        const admin = show('/comic-series/s1');
        fireEvent.click(await screen.findByRole('button', { name: 'More' }));
        fireEvent.click(screen.getByRole('menuitem', { name: 'Refresh details' }));
        expect(await screen.findByText('Looking up details')).toBeInTheDocument();
        expect(mocks.refreshDetails).toHaveBeenCalledWith('s1', undefined);
        admin.unmount();

        localStorage.clear();
        show('/comic-series/s1');
        fireEvent.click(await screen.findByRole('button', { name: 'More' }));
        expect(screen.queryByRole('menuitem', { name: /Fix match|Refresh details/ })).toBeNull();
    });
});

describe('the sources', () => {
    const credits = [{ text: 'Metron', url: 'https://metron.example/series/1' }];

    it('are named on the series and the issue', async () => {
        mocks.getSeries.mockResolvedValue(madeUpSeriesDetails({ credits }));
        mocks.getIssue.mockResolvedValue(madeUpIssueDetails(2, { credits }));
        const series = show('/comic-series/s1');
        expect(await screen.findByRole('link', { name: 'Metron' })).toHaveAttribute('href', credits[0].url);
        series.unmount();
        show('/comic/i2');
        expect(await screen.findByRole('link', { name: 'Metron' })).toHaveAttribute('href', credits[0].url);
    });
});

describe('ComicIssuePage', () => {
    it('loads again once the reader has saved a page', async () => {
        show('/comic/i2');
        fireEvent.click(await screen.findByRole('button', { name: 'Mark as read' }));
        expect(mocks.markFinished).toHaveBeenCalledWith('i2', undefined);

        mocks.getIssue.mockResolvedValue(madeUpIssueDetails(2, { pageIndex: 8, progress: 0.4 }));
        act(() => announceSavedComic(madeUpState()));

        expect(await screen.findByText('Page 9 of 22')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Continue reading' })).toBeInTheDocument();
    });

    it('marks an issue as a favorite from its page', async () => {
        show('/comic/i2');

        fireEvent.click(await screen.findByRole('button', { name: 'Add to favorites' }));

        expect(favorites.addFavorite).toHaveBeenCalledWith('titles', 'i2', undefined);
        expect(await screen.findByRole('button', { name: 'Remove from favorites' })).toBeInTheDocument();
    });

    it('reads the file that was picked', async () => {
        mocks.getIssue.mockResolvedValue(madeUpIssueDetails(2, { versions: [{ id: 'v1', format: 'cbz', sizeBytes: 1000 }, { id: 'v2', format: 'pdf', sizeBytes: 2000 }] }));
        show('/comic/i2');

        fireEvent.click(await screen.findByRole('button', { name: 'More' }));
        fireEvent.click(screen.getByRole('menuitem', { name: 'Version' }));
        fireEvent.click(screen.getByRole('menuitemradio', { name: /PDF/ }));
        fireEvent.click(screen.getByRole('button', { name: 'Read' }));

        expect(screen.getByText('Reading i2 from v2')).toBeInTheDocument();
    });

    it('opens the panel editor for an admin only, on the file that was picked', async () => {
        const first = show('/comic/i2');
        fireEvent.click(await screen.findByRole('button', { name: 'More' }));
        expect(screen.queryByRole('menuitem', { name: 'Edit panels' })).toBeNull();
        first.unmount();

        localStorage.setItem(StorageKeys.isServerAdmin, 'true');
        show('/comic/i2');
        fireEvent.click(await screen.findByRole('button', { name: 'More' }));
        fireEvent.click(screen.getByRole('menuitem', { name: 'Edit panels' }));
        expect(screen.getByText('Editing the panels')).toBeInTheDocument();
    });

    it('says when an issue is not there', async () => {
        mocks.getIssue.mockRejectedValue({ isAxiosError: true, response: { status: 404 } });
        show('/comic/i2');

        expect(await screen.findByText('Issue not found')).toBeInTheDocument();
    });
});
