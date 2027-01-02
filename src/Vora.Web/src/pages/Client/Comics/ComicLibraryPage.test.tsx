import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useParams } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { madeUpIssue, madeUpSeries, madeUpSeriesDetails } from '../../../components/Comics/madeUpComics';
import { DialogProvider } from '../../../dialogs';
import LibraryPage from '../LibraryPage';

const mocks = vi.hoisted(() => ({
    getLibraryById: vi.fn(), getLibraryMedia: vi.fn(),
    getSeriesList: vi.fn(), getAllSeries: vi.fn(), getSeries: vi.fn(), getAllIssues: vi.fn(), getTopics: vi.fn(), getPeople: vi.fn(), getPublishers: vi.fn(), getPictureCredits: vi.fn(), markSeries: vi.fn(),
}));

vi.mock('../../../api/Media/libraryService', () => ({ libraryService: { getLibraryById: mocks.getLibraryById, getLibraryMedia: mocks.getLibraryMedia } }));
const favorites = vi.hoisted(() => ({ getFavorites: vi.fn(), addFavorite: vi.fn(), removeFavorite: vi.fn() }));

vi.mock('../../../api/Favorites/favoriteService', () => ({ favoriteService: favorites }));
vi.mock('../../../api/Comics/comicService', () => ({ comicService: mocks }));
const getLibraryReading = vi.hoisted(() => vi.fn());
vi.mock('../../../api/Discovery/recommendationService', () => ({ recommendationService: { getLibraryReading } }));
vi.mock('../../../hooks/useFeatureFlags', () => ({ useFeatureFlags: () => ({ forYou: true }) }));
vi.mock('../../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));

const Reader = () => <p>Reading {useParams().id}</p>;
const lastQuery = () => mocks.getAllSeries.mock.calls.at(-1)?.[0];

const show = (search = '') => render(
    <DialogProvider>
        <MemoryRouter initialEntries={[`/library/lib-1${search}`]}>
            <Routes>
                <Route path="/library/:id" element={<LibraryPage />} />
                <Route path="/comic-series/:id" element={<p>Series page</p>} />
                <Route path="/read-comic/:id" element={<Reader />} />
                <Route path="/comic-history" element={<p>History page</p>} />
            </Routes>
        </MemoryRouter>
    </DialogProvider>,
);

beforeEach(() => {
    vi.clearAllMocks();
    favorites.getFavorites.mockResolvedValue({ titles: ['s2'], series: [], people: [] });
    favorites.addFavorite.mockResolvedValue(undefined);
    localStorage.clear();
    const series = [madeUpSeries({ unread: 7 }), madeUpSeries({ id: 's2', title: 'Tin Orchard', issues: 3, unread: 0 })];
    mocks.getLibraryById.mockResolvedValue({ id: 'lib-1', name: 'Shelf', type: 'Comic', folderPaths: [] });
    mocks.getSeriesList.mockResolvedValue({ total: 2, items: series });
    mocks.getAllSeries.mockResolvedValue(series);
    mocks.getAllIssues.mockResolvedValue([madeUpIssue(1)]);
    mocks.getSeries.mockResolvedValue(madeUpSeriesDetails({ upNext: { kind: 'Next', issue: madeUpIssue(8) } }));
    mocks.getTopics.mockResolvedValue([{ id: 't1', kind: 'StoryArc', name: 'The Long Fog', issues: 6, series: 2 }]);
    mocks.getPublishers.mockResolvedValue([{ name: 'Gull Press', series: 2 }]);
    mocks.getPictureCredits.mockResolvedValue(null);
    mocks.markSeries.mockResolvedValue(undefined);
});

describe('ComicLibraryPage', () => {
    it('lists the series with what is left to read', async () => {
        show();

        expect(await screen.findByText('Harbor Watch')).toBeInTheDocument();
        expect(screen.getByText('2016 · 42 issues')).toBeInTheDocument();
        expect(screen.getByText('7')).toBeInTheDocument();
        expect(mocks.getLibraryMedia).not.toHaveBeenCalled();
        expect(lastQuery()).toMatchObject({ libraryId: 'lib-1', sort: 'Title', descending: false });
    });

    it('names the source of the pictures only on the tab that shows them', async () => {
        const source = { text: 'Pictures from Example', url: 'https://example.org/' };
        mocks.getPictureCredits.mockResolvedValue({ storyArcs: [], characters: [source], teams: [], creators: [] });
        show('?tab=arcs');
        expect(await screen.findByText('The Long Fog')).toBeInTheDocument();
        expect(screen.queryByText(source.text)).not.toBeInTheDocument();

        fireEvent.click(screen.getByRole('tab', { name: 'Characters' }));

        expect(await screen.findByRole('link', { name: source.text })).toHaveAttribute('href', source.url);
    });

    it('lists the issues of a story arc under their series', async () => {
        show();
        await screen.findByText('Harbor Watch');

        fireEvent.click(screen.getByRole('tab', { name: 'Story arcs' }));
        fireEvent.click(await screen.findByText('The Long Fog'));

        expect(await screen.findByText('#1')).toBeInTheDocument();
        expect(mocks.getAllIssues).toHaveBeenCalledWith({ topicId: 't1' }, undefined);
        fireEvent.click(screen.getByRole('button', { name: 'Show all series' }));
        expect(await screen.findByText('Tin Orchard')).toBeInTheDocument();
    });

    it('lists the series of a publisher', async () => {
        show('?tab=publishers');

        fireEvent.click(await screen.findByText('Gull Press'));

        await waitFor(() => expect(lastQuery()).toMatchObject({ publisher: 'Gull Press' }));
        expect(await screen.findByRole('heading', { name: 'Gull Press' })).toBeInTheDocument();
    });

    it('reads the issue the server picks, and marks a series from its menu', async () => {
        show();

        fireEvent.contextMenu(await screen.findByText('Harbor Watch'));
        fireEvent.click(await screen.findByRole('menuitem', { name: 'Mark all as read' }));
        expect(mocks.markSeries).toHaveBeenCalledWith('s1', true, undefined, undefined);

        fireEvent.click(screen.getByRole('button', { name: 'Read Harbor Watch' }));
        expect(await screen.findByText('Reading i8')).toBeInTheDocument();
    });

    it('keeps the marked series, issues and creators under Favorites', async () => {
        favorites.getFavorites.mockResolvedValue({ titles: ['s2', 'i1'], series: [], people: ['p1'] });
        mocks.getPeople.mockResolvedValue([{ id: 'p1', name: 'Cy Example', roles: ['Writer'], issues: 3, series: 1 }]);
        show('?tab=favorites');

        expect(await screen.findByText('Tin Orchard')).toBeInTheDocument();
        expect(screen.queryByText('2016 · 42 issues')).toBeNull();
        expect(screen.getByText('#1')).toBeInTheDocument();
        expect(screen.getByText('Cy Example')).toBeInTheDocument();
        expect(mocks.getAllIssues).toHaveBeenCalledWith({ libraryId: 'lib-1', favorite: true }, undefined);
    });

    it('suggests series under For You', async () => {
        getLibraryReading.mockResolvedValue([
            { title: 'Because you read Tin Orchard', type: 'ComicSeries', weight: 0, isAi: false, entries: [{ kind: 'ComicSeries', id: 's1', title: 'Harbor Watch', comicSeries: madeUpSeries() }] },
        ]);
        show('?tab=for-you');

        expect(await screen.findByText('Because you read Tin Orchard')).toBeInTheDocument();
        expect(screen.getByText('Harbor Watch')).toBeInTheDocument();
        expect(getLibraryReading).toHaveBeenCalledWith('lib-1', undefined);
    });

    it('offers only what would change something', async () => {
        show();

        fireEvent.contextMenu(await screen.findByText('Tin Orchard'));

        expect(await screen.findByRole('menuitem', { name: 'Mark all as unread' })).toBeInTheDocument();
        expect(screen.queryByRole('menuitem', { name: 'Mark all as read' })).toBeNull();
    });
});
