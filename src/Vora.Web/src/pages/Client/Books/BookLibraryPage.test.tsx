import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import LibraryPage from '../LibraryPage';
import { DialogProvider } from '../../../dialogs';
import type { BookListItem } from '../../../api/Books/bookService';

const mocks = vi.hoisted(() => ({
    getLibraryById: vi.fn(),
    getLibraryMedia: vi.fn(),
    getBooks: vi.fn(),
    getAllBooks: vi.fn(),
    getSeries: vi.fn(),
    getPeople: vi.fn(), markSeries: vi.fn(),
    playMedia: vi.fn(),
    getFavorites: vi.fn(),
    addFavorite: vi.fn(),
    removeFavorite: vi.fn(),
    getLibraryReading: vi.fn(),
    getLibraryCollections: vi.fn(),
    forYou: true,
}));

vi.mock('../../../api/Media/libraryService', () => ({
    libraryService: { getLibraryById: mocks.getLibraryById, getLibraryMedia: mocks.getLibraryMedia },
}));
vi.mock('../../../api/Collections/collectionService', () => ({ collectionService: { getLibraryCollections: mocks.getLibraryCollections } }));
vi.mock('../../../api/Books/bookService', () => ({
    bookService: { getBooks: mocks.getBooks, getAllBooks: mocks.getAllBooks, getSeries: mocks.getSeries, getPeople: mocks.getPeople, markSeries: mocks.markSeries },
}));
vi.mock('../../../api/Favorites/favoriteService', () => ({
    favoriteService: { getFavorites: mocks.getFavorites, addFavorite: mocks.addFavorite, removeFavorite: mocks.removeFavorite },
}));
vi.mock('../../../api/Discovery/recommendationService', () => ({ recommendationService: { getLibraryReading: mocks.getLibraryReading } }));
vi.mock('../../../hooks/useFeatureFlags', () => ({ useFeatureFlags: () => ({ forYou: mocks.forYou }) }));
vi.mock('../../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));
vi.mock('../../../contexts/usePlayer', () => ({
    usePlayer: () => ({ currentMedia: null, isPlaying: false, playMedia: mocks.playMedia, seek: vi.fn(), setMinimized: vi.fn(), togglePlayPause: vi.fn() }),
}));

const book = (id: string, title: string, change: Partial<BookListItem> = {}): BookListItem => ({
    id, title, libraryId: 'lib-1', format: 'Audiobook', authors: 'Ada Writer', lengthSeconds: 1200, editions: 1,
    positionSeconds: 0, progress: 0, isFinished: false, addedAt: '2026-12-01T00:00:00Z', ...change,
});

const lastQuery = () => mocks.getAllBooks.mock.calls.at(-1)?.[0];

const renderPage = (search = '') => render(
    <DialogProvider>
        <MemoryRouter initialEntries={[`/library/lib-1${search}`]}>
            <Routes>
                <Route path="/library/:id" element={<LibraryPage />} />
                <Route path="/collection/:id" element={<p>Collection page</p>} />
                <Route path="/book/:id" element={<p>Book page</p>} />
                <Route path="/listening-history" element={<p>History page</p>} />
            </Routes>
        </MemoryRouter>
    </DialogProvider>,
);

beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
    mocks.forYou = true;
    const books = [book('a', 'Night Train'), book('b', 'Long Walk', { positionSeconds: 300, progress: 0.25 })];
    mocks.getLibraryById.mockResolvedValue({ id: 'lib-1', name: 'Spoken', type: 'Audiobook', folderPaths: [] });
    mocks.getBooks.mockResolvedValue({ total: 2, items: books });
    mocks.getAllBooks.mockResolvedValue({ total: 2, items: books });
    mocks.getFavorites.mockResolvedValue({ titles: ['a'], series: ['s-1'], people: ['p-1'] });
    mocks.removeFavorite.mockResolvedValue(undefined);
    mocks.getSeries.mockResolvedValue([{ id: 's-1', name: 'Rails', books: 3 }]);
    mocks.getPeople.mockResolvedValue([{ id: 'p-1', name: 'Nora Voice', isAuthor: false, isNarrator: true, books: 1 }]);
});

describe('BookLibraryPage', () => {
    it('opens for an audiobook library and never asks for its titles as media', async () => {
        renderPage();

        expect(await screen.findByText('Night Train')).toBeInTheDocument();
        expect(screen.getAllByText('2 books').length).toBeGreaterThan(0);
        expect(mocks.getLibraryMedia).not.toHaveBeenCalled();
        expect(lastQuery()).toMatchObject({ libraryId: 'lib-1', sort: 'Title', descending: false });
    });

    it('lists the books of the series that was picked, in series order', async () => {
        renderPage();
        await screen.findByText('Night Train');

        fireEvent.click(screen.getByRole('tab', { name: 'Series' }));
        fireEvent.click(await screen.findByText('Rails'));

        await waitFor(() => expect(lastQuery()).toMatchObject({ seriesId: 's-1', sort: 'Series' }));
        expect(await screen.findByRole('heading', { name: 'Rails' })).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'More' }));
        fireEvent.click(await screen.findByRole('menuitem', { name: 'Mark all as read' }));
        await waitFor(() => expect(mocks.markSeries).toHaveBeenCalledWith('s-1', true, { format: 'Audiobook' }, undefined));
        fireEvent.click(screen.getByRole('button', { name: 'Show all books' }));
        await waitFor(() => expect(lastQuery()?.seriesId).toBeUndefined());
    });

    it('shows the rows picked for the profile on its For You tab', async () => {
        mocks.getLibraryReading.mockResolvedValue([
            { title: 'Because you listened to Night Train', type: 'Audiobook', weight: 2, isAi: false, entries: [{ kind: 'Book', id: 'b', title: 'Long Walk', book: book('b', 'Long Walk') }] },
            { title: 'Salt and Fog', type: 'Audiobook', weight: 1, isAi: true, entries: [{ kind: 'Book', id: 'c', title: 'Harbor', book: book('c', 'Harbor') }] },
        ]);
        renderPage('?tab=for-you');

        expect(await screen.findByText('Harbor')).toBeInTheDocument();
        expect(screen.getAllByRole('heading', { level: 2 }).map(heading => heading.textContent)).toEqual(expect.arrayContaining([expect.stringContaining('Salt and Fog'), 'Because you listened to Night Train']));
        expect(mocks.getLibraryReading).toHaveBeenCalledWith('lib-1', undefined);
    });

    it('says how to get suggestions when there are none, and has no tab where For You is off', async () => {
        mocks.getLibraryReading.mockResolvedValue([]);
        const page = renderPage('?tab=for-you');
        expect(await screen.findByText('Nothing to suggest yet')).toBeInTheDocument();
        page.unmount();

        mocks.forYou = false;
        renderPage();
        await screen.findByText('Night Train');
        expect(screen.queryByRole('tab', { name: 'For You' })).toBeNull();
    });

    it('lists the collections that hold its books', async () => {
        mocks.getLibraryCollections.mockResolvedValue([{ id: 'c-1', title: 'Trains', itemCount: 3, systemGenerated: false }]);
        renderPage('?tab=collections');

        fireEvent.click(await screen.findByText('Trains'));

        expect(await screen.findByText('Collection page')).toBeInTheDocument();
        expect(mocks.getLibraryCollections).toHaveBeenCalledWith('lib-1', undefined, false);
    });

    it('asks for narrators on their own tab', async () => {
        renderPage('?tab=narrators');

        expect(await screen.findByText('Nora Voice')).toBeInTheDocument();
        expect(screen.getByText('1 book')).toBeInTheDocument();
        expect(mocks.getPeople).toHaveBeenCalledWith('lib-1', 'Narrator', undefined);
    });

    it('offers to try again when the books cannot be loaded', async () => {
        mocks.getAllBooks.mockRejectedValueOnce(new Error('offline'));
        renderPage();

        fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));

        expect(await screen.findByText('Night Train')).toBeInTheDocument();
    });

    it('opens the listening history', async () => {
        renderPage();
        await screen.findByText('Night Train');

        fireEvent.click(screen.getAllByRole('button', { name: 'Listening history' })[0]);

        expect(await screen.findByText('History page')).toBeInTheDocument();
    });

    it('starts a book from its menu', async () => {
        renderPage();

        fireEvent.contextMenu(await screen.findByText('Long Walk'));
        fireEvent.click(await screen.findByRole('menuitem', { name: 'Continue' }));

        expect(mocks.playMedia).toHaveBeenCalledWith(expect.objectContaining({ id: 'b', playbackContextType: 'Audiobook' }));
    });

    it('keeps favorite books, series and people on a tab of their own', async () => {
        renderPage();
        fireEvent.click(await screen.findByRole('tab', { name: 'Favorites' }));

        expect(await screen.findByText('Rails')).toBeInTheDocument();
        expect(screen.getByText('Night Train')).toBeInTheDocument();
        expect(screen.queryByText('Long Walk')).not.toBeInTheDocument();
        expect(screen.getAllByText('Nora Voice')).toHaveLength(1);
        expect(lastQuery()).toMatchObject({ libraryId: 'lib-1', favorite: true });

        fireEvent.contextMenu(screen.getByText('Rails'));
        fireEvent.click(await screen.findByText('Remove from favorites'));

        await waitFor(() => expect(screen.queryByText('Rails')).not.toBeInTheDocument());
        expect(mocks.removeFavorite).toHaveBeenCalledWith('series', 's-1', undefined);
    });
});
