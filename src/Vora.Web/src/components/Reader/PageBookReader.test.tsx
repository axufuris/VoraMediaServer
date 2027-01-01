import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { BookDetails, BookPages } from '../../api/Books/bookService';
import { SETTINGS_KEY } from '../ComicReader/comicReaderSettings';
import PageBookReader from './PageBookReader';
import { placeOfPage } from './pagePlaces';

const mocks = vi.hoisted(() => ({ savePlace: vi.fn(), getPages: vi.fn(), add: vi.fn(), remove: vi.fn(), prompt: vi.fn(), report: vi.fn() }));
vi.mock('../../api/Books/readingActivityService', () => ({ readingActivityService: { report: mocks.report } }));
vi.mock('../../api/Books/bookService', () => ({ bookService: { savePlace: mocks.savePlace, getPages: mocks.getPages } }));
vi.mock('../../api/Books/annotationService', () => ({ annotationService: { list: vi.fn(async () => []), add: mocks.add, remove: mocks.remove } }));
const dialog = { confirm: vi.fn(), alert: vi.fn(), prompt: mocks.prompt };
vi.mock('../../dialogs', () => ({ useDialog: () => dialog }));
vi.mock('./FinishedEbook', () => ({ default: () => <p>What comes up next</p> }));

const state = { bookId: 'b1', positionSeconds: 0, progress: 0, isFinished: false, timesFinished: 0 };
const book = { id: 'b1', title: 'The Paper Lighthouse', format: 'EBook', state, otherEditions: [] } as object as BookDetails;
const opened: BookPages = {
    bookId: 'b1', fileId: 'f1', startPage: 0, expiresAt: '2027-01-02T00:00:00Z',
    pages: Array.from({ length: 5 }, (_, index) => ({ index, width: 600, height: 800, isDoublePage: false, smallUrl: `/s/${index}`, mediumUrl: `/m/${index}`, largeUrl: `/l/${index}`, zoomUrl: `/z/${index}` })),
    contents: [{ title: 'One', pageIndex: 0, depth: 0 }, { title: 'Two', pageIndex: 3, depth: 0 }],
};
const show = (startPage = 0) => render(<PageBookReader book={book} opened={opened} startPage={startPage} onClose={vi.fn()} />);
const press = (key: string) => fireEvent.keyDown(document.body, { key });
const shown = () => screen.queryAllByRole('img', { name: /^Page \d+$/ }).filter(image => image.closest('[data-comic-view]')).map(image => image.getAttribute('alt'));

beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
    localStorage.setItem(SETTINGS_KEY, JSON.stringify({ tipsSeen: true, view: 'webtoon' }));
    mocks.savePlace.mockResolvedValue(state);
    mocks.add.mockImplementation(async (_: string, note: object) => ({ id: 'n1', createdAt: '', ...note }));
});

describe('a PDF book', () => {
    it('saves the page as a place and ends with what comes up next', async () => {
        show(3);
        await waitFor(() => expect(mocks.savePlace).toHaveBeenCalledWith('b1', { locator: JSON.stringify(placeOfPage(3, 5)), progress: 0.75 }, undefined));
        press('ArrowRight');
        press('ArrowRight');
        expect(screen.getByText('What comes up next')).toBeInTheDocument();
        await waitFor(() => expect(mocks.savePlace).toHaveBeenLastCalledWith('b1', { locator: JSON.stringify(placeOfPage(4, 5)), progress: 1 }, undefined));
        expect(screen.getByRole('button', { name: 'Close book' })).toBeInTheDocument();
    });

    it('goes to a chapter from its contents', () => {
        show();
        fireEvent.click(screen.getByRole('button', { name: 'Contents' }));
        expect(screen.getByRole('button', { name: 'One' })).toHaveAttribute('aria-current', 'location');
        fireEvent.click(screen.getByRole('button', { name: 'Two' }));
        expect(shown()).toEqual(['Page 4']);
        expect(screen.queryByRole('dialog')).toBeNull();
    });

    it('bookmarks a page and goes back to it', async () => {
        show(2);
        press('b');
        await waitFor(() => expect(screen.getByRole('button', { name: 'Remove the bookmark from this page' })).toBeInTheDocument());
        press('Home');
        expect(screen.getByRole('button', { name: 'Bookmark this page' })).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Notes and bookmarks' }));
        fireEvent.click(screen.getByRole('button', { name: /Bookmark · Page 3/ }));
        expect(shown()).toEqual(['Page 3']);
    });

    it('fetches new addresses when a page no longer loads', async () => {
        mocks.getPages.mockResolvedValue({ ...opened, pages: opened.pages.map(page => ({ ...page, largeUrl: `/fresh/${page.index}` })) });
        show();
        fireEvent.error(screen.getByRole('img', { name: 'Page 1' }));
        await waitFor(() => expect(screen.getByRole('img', { name: 'Page 1' })).toHaveAttribute('src', '/fresh/0'));
        expect(mocks.report).not.toHaveBeenCalled();

        fireEvent.error(screen.getByRole('img', { name: 'Page 1' }));
        await waitFor(() => expect(mocks.report).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({ kind: 'page', position: 'page 1' }), undefined));
    });
});
