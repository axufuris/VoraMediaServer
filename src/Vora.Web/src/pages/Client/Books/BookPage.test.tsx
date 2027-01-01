import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { announceSavedPlace } from '../../../components/Books/savedPlace';
import { DialogProvider } from '../../../dialogs';
import BookPage from './BookPage';

const mocks = vi.hoisted(() => ({ getBook: vi.fn(), getUpNext: vi.fn(), getBooks: vi.fn(), getBookmarks: vi.fn(), markSeries: vi.fn() }));
const downloads = vi.hoisted(() => ({ isAllowed: vi.fn(), get: vi.fn() }));
const media = vi.hoisted(() => ({ setRating: vi.fn() }));
const watchlist = vi.hoisted(() => ({ check: vi.fn(), toggle: vi.fn() }));
const favorites = vi.hoisted(() => ({ getFavorites: vi.fn(), addFavorite: vi.fn(), removeFavorite: vi.fn() }));

vi.mock('../../../api/Books/bookService', () => ({ bookService: mocks }));
vi.mock('../../../api/Books/bookDownloadService', () => ({ bookDownloadService: downloads }));
vi.mock('../../../api/Media/mediaService', () => ({ mediaService: media }));
vi.mock('../../../api/Watchlist/watchlistService', () => ({ watchlistService: watchlist }));
vi.mock('../../../api/Favorites/favoriteService', () => ({ favoriteService: favorites }));
vi.mock('../../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));
vi.mock('../../../contexts/usePlayer', () => ({
    usePlayer: () => ({ currentMedia: null, isPlaying: false, playMedia: vi.fn(), seek: vi.fn(), setMinimized: vi.fn(), togglePlayPause: vi.fn() }),
}));

const state = { bookId: 'b1', positionSeconds: 0, progress: 0, isFinished: false, timesFinished: 0 };

class NoopResizeObserver {
    observe() {}
    unobserve() {}
    disconnect() {}
}

function Arrived() {
    const { pathname, state: sent } = useLocation();
    return <p>{`${pathname} ${JSON.stringify(sent)}`}</p>;
}

const renderPage = () => render(
    <DialogProvider>
        <MemoryRouter initialEntries={['/server/s1/book/b1']}>
            <Routes><Route path="/server/:serverId/book/:id" element={<BookPage />} /><Route path="*" element={<Arrived />} /></Routes>
        </MemoryRouter>
    </DialogProvider>,
);

beforeEach(() => {
    vi.clearAllMocks();
    vi.stubGlobal('ResizeObserver', NoopResizeObserver);
    watchlist.check.mockResolvedValue(false);
    watchlist.toggle.mockResolvedValue(true);
    mocks.getBookmarks.mockResolvedValue([]);
    mocks.getUpNext.mockResolvedValue({ kind: 'None', hasMissingBooks: false });
    favorites.getFavorites.mockResolvedValue({ titles: [], series: [], people: [] });
    favorites.addFavorite.mockResolvedValue(undefined);
    mocks.getBook.mockResolvedValue({
        id: 'b1', libraryId: 'lib', format: 'Audiobook', title: 'Night Train', lengthSeconds: 1200, editions: 1, positionSeconds: 0, progress: 0, isFinished: false,
        addedAt: '2026-12-01T00:00:00Z', isAbridged: false, people: [], otherEditions: [], chapters: [], state,
    });
});

describe('BookPage', () => {
    it('follows the place as the player saves it', async () => {
        renderPage();
        expect(await screen.findByRole('button', { name: 'Listen' })).toBeInTheDocument();

        act(() => announceSavedPlace({ state: { ...state, positionSeconds: 600, progress: 0.5 }, serverId: 's1' }));

        expect(screen.getByRole('button', { name: 'Continue' })).toBeInTheDocument();
        expect(screen.getByText('10 min left')).toBeInTheDocument();
    });

    it('hides the cover and description of a book the reader has not reached', async () => {
        const book = await mocks.getBook();
        mocks.getBook.mockResolvedValue({ ...book, hidesSpoilers: true, coverUrl: null, overview: null });
        const { container } = renderPage();
        expect(await screen.findByText(/hidden until you reach this one/)).toBeInTheDocument();
        expect(container.querySelector('path[d^="M9.9 4.24"]')).toBeInTheDocument();
        expect(mocks.getUpNext).not.toHaveBeenCalled();
    });

    it('offers the next series, with a link when this server does not have it', async () => {
        const book = await mocks.getBook();
        mocks.getBook.mockResolvedValue({ ...book, isFinished: true });
        mocks.getUpNext.mockResolvedValue({
            kind: 'NextSeries', seriesName: 'Harbor Nights', hasMissingBooks: true, pageUrl: 'https://example.org/series', credit: { text: 'Wikidata', url: 'https://example.org' },
        });
        renderPage();
        expect(await screen.findByRole('heading', { name: 'Harbor Nights' })).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'About this series' })).toHaveAttribute('href', 'https://example.org/series');
        expect(screen.getByText(/later books that aren't on this server/)).toBeInTheDocument();
        expect(mocks.getUpNext).toHaveBeenCalledWith('b1', 's1');
    });

    it('starts the next book from the end of this one', async () => {
        const book = await mocks.getBook();
        mocks.getBook.mockResolvedValue({ ...book, isFinished: true });
        mocks.getUpNext.mockResolvedValue({
            kind: 'NextBook', seriesName: 'Harbor', hasMissingBooks: false, book: { ...book, id: 'b2', format: 'EBook', title: 'Day Train', seriesPosition: 2 },
        });
        renderPage();
        expect(await screen.findByText('Harbor, book 2')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Read' }));
        expect(await screen.findByText(/\/server\/s1\/read\/b2/)).toBeInTheDocument();
    });

    it('ignores the same book on another server', async () => {
        renderPage();
        await screen.findByRole('button', { name: 'Listen' });

        act(() => announceSavedPlace({ state: { ...state, positionSeconds: 600, progress: 0.5 }, serverId: 's2' }));

        expect(screen.getByRole('button', { name: 'Listen' })).toBeInTheDocument();
    });

    const ebook = { id: 'b1', libraryId: 'lib', format: 'EBook', title: 'Paper Boats', lengthSeconds: 0, editions: 1, positionSeconds: 0, progress: 0.42, isFinished: false, addedAt: '2026-12-01T00:00:00Z', isAbridged: false, isProtected: false, fileFormats: ['epub', 'azw3'], people: [], otherEditions: [], chapters: [], state: { ...state, progress: 0.42 } };

    it('offers an e-book to read, with how far it has been read and no length', async () => {
        mocks.getBook.mockResolvedValue(ebook);
        renderPage();

        expect(await screen.findByRole('button', { name: 'Continue reading' })).toBeInTheDocument();
        expect(screen.getByText('42% read')).toBeInTheDocument();
        expect(screen.getByText('AZW3')).toBeInTheDocument();
        expect(screen.queryByText(/min left/)).toBeNull();
    });

    it('opens the e-book to read along from either edition, once the timings are ready', async () => {
        const other = { id: 'a1', format: 'Audiobook', title: 'Paper Boats', lengthSeconds: 600, isAbridged: false, progress: 0, readAlong: { status: 'Ready' } };
        mocks.getBook.mockResolvedValue({ ...ebook, otherEditions: [other] });
        const { unmount } = renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'Read along' }));
        expect(await screen.findByText('/server/s1/read/b1 {"readAlong":"a1"}')).toBeInTheDocument();
        unmount();

        mocks.getBook.mockResolvedValue({ ...ebook, otherEditions: [{ ...other, readAlong: { status: 'Making' } }] });
        renderPage();
        await screen.findByRole('button', { name: 'Continue reading' });
        expect(screen.queryByRole('button', { name: 'Read along' })).toBeNull();
    });

    it('says why a copy protected book has no Read button', async () => {
        mocks.getBook.mockResolvedValue({ ...ebook, isProtected: true });
        renderPage();

        expect(await screen.findByText(/copy protected/)).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Continue reading' })).toBeNull();
    });

    it('puts an audiobook on Want to Listen and shows that it is there', async () => {
        renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'Add to Want to Listen' }));

        expect(await screen.findByRole('button', { name: 'Remove from Want to Listen' })).toBeInTheDocument();
        expect(watchlist.toggle).toHaveBeenCalledWith({ mediaItemId: 'b1' }, expect.objectContaining({ type: 'Audiobook', title: 'Night Train' }), 's1');
    });

    it('says so when the book cannot be found', async () => {
        mocks.getBook.mockRejectedValue({ isAxiosError: true, response: { status: 404 } });
        renderPage();

        expect(await screen.findByText('Book not found')).toBeInTheDocument();
    });

    it('shows what the online sources gave and links to them', async () => {
        const plain = await mocks.getBook();
        mocks.getBook.mockResolvedValue({ ...plain, genres: ['Mystery', 'Travel'], rating: 8.25, ratingSource: 'Open Library', credits: [{ text: 'Data from Open Library', url: 'https://openlibrary.org/works/OL1W' }] });
        renderPage();

        expect(await screen.findByText('Mystery, Travel')).toBeInTheDocument();
        expect(screen.getByText(/^★ 8\.\d Open Library$/)).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Data from Open Library' })).toHaveAttribute('href', 'https://openlibrary.org/works/OL1W');
    });

    it('offers Fix match and Refresh details to an admin only', async () => {
        renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'More' }));
        expect(screen.queryByText('Fix match')).not.toBeInTheDocument();
        cleanup();

        localStorage.setItem('is_server_admin', 'true');
        renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'More' }));
        expect(screen.getByText('Fix match')).toBeInTheDocument();
        expect(screen.getByText('Refresh details')).toBeInTheDocument();
        localStorage.removeItem('is_server_admin');
    });

    it('offers Download for an unprotected e-book to an account that may', async () => {
        const entry = async (book: object, allowed: boolean) => {
            cleanup();
            mocks.getBook.mockResolvedValue({ ...await mocks.getBook(), format: 'EBook', lengthSeconds: null, ...book });
            downloads.isAllowed.mockReturnValue(allowed);
            renderPage();
            fireEvent.click(await screen.findByRole('button', { name: /^More/ }));
            return screen.queryByRole('menuitem', { name: 'Save file' });
        };
        downloads.get.mockResolvedValue({ title: 'Night Train', files: [], eReader: { isEmailReady: false, address: null, sentFrom: null } });

        expect(await entry({}, false)).toBeNull();
        expect(await entry({ isProtected: true }, true)).toBeNull();
        expect(await entry({ isProtected: false, format: 'Audiobook' }, true)).toBeNull();
        const offered = await entry({ isProtected: false }, true);
        expect(offered).not.toBeNull();
        if (offered) fireEvent.click(offered);

        await waitFor(() => expect(downloads.get).toHaveBeenCalledWith('b1', 's1'));
    });

    it('marks a favorite with the heart', async () => {
        renderPage();

        fireEvent.click(await screen.findByRole('button', { name: 'Add to favorites' }));

        expect(await screen.findByRole('button', { name: 'Remove from favorites' })).toBeInTheDocument();
        expect(favorites.addFavorite).toHaveBeenCalledWith('titles', 'b1', 's1');
    });

    it('keeps your own rating on the page and lets you change it', async () => {
        mocks.getBook.mockResolvedValue({ ...ebook, myRating: 8, serverAdminRating: 6 });
        renderPage();

        expect(await screen.findByLabelText(/Your rating/)).toBeInTheDocument();
        expect(screen.getByLabelText(/Server admin's rating/)).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Change your rating' }));
        fireEvent.click(await screen.findByRole('button', { name: 'Rate 10 of 10' }));
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(media.setRating).toHaveBeenCalledWith('b1', 10, 's1'));
        await waitFor(() => expect(mocks.getBook).toHaveBeenCalledTimes(2));
    });

    it('marks a book and the ones before it in its series', async () => {
        mocks.getBooks.mockResolvedValue({ total: 0, items: [] });
        mocks.getBook.mockResolvedValue({ ...ebook, seriesId: 's-1', seriesName: 'Harbour Lights', seriesPosition: 3 });
        renderPage();

        fireEvent.click(await screen.findByRole('button', { name: 'More' }));
        fireEvent.click(await screen.findByRole('menuitem', { name: 'Mark this and earlier as read' }));

        await waitFor(() => expect(mocks.markSeries).toHaveBeenCalledWith('s-1', true, { throughBookId: 'b1' }, 's1'));
    });
});
