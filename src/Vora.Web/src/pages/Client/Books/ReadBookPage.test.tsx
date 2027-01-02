import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import ReadBookPage from './ReadBookPage';

interface ReaderProps {
    baseUrl: string;
    startLocator: string | null;
    onProgress: (locator: string, progress: number) => void;
    onClose: () => void;
    onRetry: () => void;
    readAlong?: object;
    aloudOptions?: object;
    onAloudMissing?: () => void;
    next?: { title: string; onRead: () => void };
}

const mocks = vi.hoisted(() => ({
    getBook: vi.fn(), getEbookAddress: vi.fn(), getPages: vi.fn(), savePlace: vi.fn(), savePlaceWhileLeaving: vi.fn(), getState: vi.fn(), getPlaylist: vi.fn(), confirm: vi.fn(), placeFrom: vi.fn(), listVoices: vi.fn(), tell: vi.fn(),
    reader: { current: null as unknown as ReaderProps },
}));

vi.mock('../../../api/Books/bookService', () => ({
    bookService: { getBook: mocks.getBook, getEbookAddress: mocks.getEbookAddress, getPages: mocks.getPages, savePlace: mocks.savePlace, savePlaceWhileLeaving: mocks.savePlaceWhileLeaving, getState: mocks.getState },
}));
vi.mock('../../../api/Books/recapService', () => ({ recapService: { get: vi.fn(() => new Promise(() => undefined)) } }));
vi.mock('../../../api/Books/translationService', () => ({ translationService: { getOptions: vi.fn(() => new Promise(() => undefined)) } }));
vi.mock('../../../api/Books/annotationService', () => ({ annotationService: { list: vi.fn(async () => []) } }));
const dialog = { confirm: mocks.confirm, alert: vi.fn() };
vi.mock('../../../dialogs', () => ({ useDialog: () => dialog }));
const player = { currentMedia: null, isPlaying: false, isMinimized: false };
vi.mock('../../../contexts/usePlayer', () => ({ usePlayer: () => player, usePlayerTime: () => ({ currentTime: 0 }) }));
vi.mock('../../../api/Books/readAlongService', () => ({ readAlongService: { placeFrom: mocks.placeFrom } }));
vi.mock('../../../components/Voices/useAloudHint', () => ({ useAloudHint: () => mocks.tell }));
vi.mock('../../../api/Voices/voiceService', () => ({ voiceService: { list: mocks.listVoices, speak: vi.fn() } }));
vi.mock('../../../api/Collections/playlistService', () => ({ playlistService: { getPlaylist: mocks.getPlaylist } }));
vi.mock('../../../components/Reader/PageBookReader', () => ({ default: ({ startPage }: { startPage: number }) => <p>Pages from {startPage}</p> }));
vi.mock('../../../components/Reader/BookReader', () => ({
    default: (props: ReaderProps) => {
        mocks.reader.current = props;
        return <p>Reading from {props.startLocator ?? 'the start'} at {props.baseUrl}</p>;
    },
}));

const place = (chapter: string) => JSON.stringify({ href: chapter, locations: {} });
const state = (locator: string | null, progress: number, minute: number) => ({
    bookId: 'b1', positionSeconds: 0, progress, isFinished: false, timesFinished: 0, locator, deviceName: 'Living room', lastListenedAt: `2026-12-31T10:${String(minute).padStart(2, '0')}:00Z`,
});
const book = (locator: string | null, isFinished = false) => ({ id: 'b1', title: 'The Paper Lighthouse', format: 'EBook', isFinished, otherEditions: [] as object[], state: state(locator, 0.2, 1) });

const show = (address = '/read/b1') => render(
    <MemoryRouter initialEntries={[address]}>
        <Routes>
            <Route path="/read/:id" element={<ReadBookPage />} />
            <Route path="/book/:id" element={<p>The book page</p>} />
        </Routes>
    </MemoryRouter>,
);

const setHidden = (hidden: boolean) => {
    Object.defineProperty(document, 'hidden', { configurable: true, value: hidden });
    document.dispatchEvent(new Event('visibilitychange'));
};

beforeEach(() => {
    vi.clearAllMocks();
    Object.defineProperty(document, 'hidden', { configurable: true, value: false });
    mocks.listVoices.mockResolvedValue({ areReady: false, voices: [], defaultVoice: '' });
    mocks.getBook.mockResolvedValue(book(place('c2')));
    mocks.getEbookAddress.mockResolvedValue({ baseUrl: '/read/one/', expiresAt: '' });
    mocks.savePlace.mockResolvedValue(state(place('c3'), 0.4, 2));
    mocks.getState.mockResolvedValue(state(place('c3'), 0.4, 2));
});

describe('ReadBookPage', () => {
    it('opens at the saved place and saves where the reader gets to', async () => {
        show();
        expect(await screen.findByText(/Reading from .*c2.* at \/read\/one\//)).toBeInTheDocument();

        await act(async () => mocks.reader.current.onProgress(place('c3'), 0.4));

        expect(mocks.savePlace).toHaveBeenCalledWith('b1', { locator: place('c3'), progress: 0.4 }, undefined);
    });

    describe('with an audiobook', () => {
        const withAudio = () => ({ ...book(place('c2')), otherEditions: [{ id: 'a1', format: 'Audiobook', title: 'The Paper Lighthouse', lastListenedAt: '2026-12-31T10:30:00Z', readAlong: { status: 'Ready' } }] });
        beforeEach(() => {
            mocks.getBook.mockResolvedValue(withAudio());
            mocks.placeFrom.mockResolvedValue({ locator: place('c7'), progress: 0.7, isExact: true });
        });

        it('opens the pages that go with the audiobook, where listening stopped', async () => {
            mocks.confirm.mockResolvedValue(true);
            show();
            expect(await screen.findByText(/Reading from .*c7/)).toBeInTheDocument();
            expect(mocks.getEbookAddress).toHaveBeenCalledWith('b1', undefined, 'a1');
            expect(mocks.reader.current.readAlong).toBeDefined();
            expect(mocks.reader.current.aloudOptions).toBeUndefined();
        });

        it('stays at the page when asked to, and opens the plain book when the timings are gone', async () => {
            mocks.confirm.mockResolvedValue(false);
            mocks.getEbookAddress.mockRejectedValueOnce(new Error('409'));
            show();
            expect(await screen.findByText(/Reading from .*c2/)).toBeInTheDocument();
            expect(mocks.getEbookAddress).toHaveBeenLastCalledWith('b1', undefined, undefined, true);
            expect(mocks.reader.current.readAlong).toBeUndefined();
        });
    });

    it('reads any other book aloud once the voices are ready', async () => {
        mocks.listVoices.mockResolvedValue({ areReady: true, voices: [{ id: 'emma' }], defaultVoice: 'emma' });
        show();
        await screen.findByText(/Reading from/);

        expect(mocks.getEbookAddress).toHaveBeenCalledWith('b1', undefined, undefined, true);
        await waitFor(() => expect(mocks.reader.current.readAlong).toBeDefined());
        expect(mocks.reader.current.aloudOptions).toBeDefined();
    });

    it('tells an admin what to download when nothing can read the book', async () => {
        show();
        await screen.findByText(/Reading from/);
        act(() => mocks.reader.current.onAloudMissing?.());
        expect(mocks.tell).toHaveBeenCalledExactlyOnceWith({ text: false, voice: true });
    });

    it('goes on to the next unfinished book of the playlist it was opened from', async () => {
        const item = (id: string, title: string, isFinished = false) => ({ id: `p${id}`, mediaItemId: id, title, isPlayed: false, book: { id, title, isFinished } });
        mocks.getPlaylist.mockResolvedValue({ items: [item('b1', 'The Paper Lighthouse'), item('b2', 'Kim', true), item('b3', 'Emma')] });
        show('/read/b1?playlist=pl');
        await waitFor(() => expect(mocks.reader.current?.next?.title).toBe('Emma'));
        expect(mocks.reader.current?.ending).toBeUndefined();

        act(() => mocks.reader.current.next?.onRead());

        await waitFor(() => expect(mocks.getBook).toHaveBeenCalledWith('b3', undefined));
        await waitFor(() => expect(mocks.getPlaylist).toHaveBeenCalledTimes(2));
    });

    it('starts a finished book again from the first page', async () => {
        mocks.getBook.mockResolvedValue(book(place('c9'), true));
        show();

        expect(await screen.findByText(/Reading from the start/)).toBeInTheDocument();
    });

    it('says why a book cannot be opened', async () => {
        mocks.getEbookAddress.mockRejectedValue({ isAxiosError: true, response: { status: 409, data: { detail: 'The book is protected.' } } });
        show();

        expect(await screen.findByText(/The book is protected\./)).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Go to book' }));
        expect(await screen.findByText('The book page')).toBeInTheDocument();
    });

    it('asks for a new address at most twice in a row', async () => {
        show();
        await screen.findByText(/Reading from/);
        mocks.getEbookAddress.mockResolvedValue({ baseUrl: '/read/two/', expiresAt: '' });

        await act(async () => mocks.reader.current.onRetry());
        expect(screen.getByText(/at \/read\/two\//)).toBeInTheDocument();
        await act(async () => mocks.reader.current.onRetry());
        await act(async () => mocks.reader.current.onRetry());

        expect(mocks.getEbookAddress).toHaveBeenCalledTimes(3);
        expect(screen.getByText("The server couldn't open this book")).toBeInTheDocument();
    });

    it('offers the place another device got to when the page comes back', async () => {
        mocks.confirm.mockResolvedValue(true);
        mocks.getState.mockResolvedValue(state(place('c7'), 0.7, 30));
        const listening = vi.spyOn(document, 'addEventListener');
        show();
        await screen.findByText(/Reading from/);
        await waitFor(() => expect(listening).toHaveBeenCalledWith('visibilitychange', expect.any(Function)));

        act(() => setHidden(true));
        await act(async () => setHidden(false));

        await waitFor(() => expect(mocks.confirm).toHaveBeenCalledWith(expect.objectContaining({ message: 'You were at 70% on Living room.' })));
        expect(await screen.findByText(/Reading from .*c7/)).toBeInTheDocument();
        expect(mocks.savePlace).not.toHaveBeenCalled();
    });

    it('does not ask when nobody read on elsewhere', async () => {
        show();
        await screen.findByText(/Reading from/);
        await act(async () => mocks.reader.current.onProgress(place('c3'), 0.4));

        act(() => setHidden(true));
        await act(async () => setHidden(false));

        await waitFor(() => expect(mocks.getState).toHaveBeenCalled());
        expect(mocks.confirm).not.toHaveBeenCalled();
    });

    it('sends the last place when another address is loaded during a save', async () => {
        show();
        await screen.findByText(/Reading from/);
        mocks.savePlace.mockReturnValue(new Promise(() => undefined));
        await act(async () => mocks.reader.current.onProgress(place('c3'), 0.4));
        await act(async () => mocks.reader.current.onProgress(place('c4'), 0.5));

        act(() => { window.dispatchEvent(new Event('pagehide')); });

        expect(mocks.savePlaceWhileLeaving.mock.calls).toEqual([['b1', { locator: place('c4'), progress: 0.5 }, undefined]]);
    });

    it('sends the last place while the page is being left', async () => {
        show();
        await screen.findByText(/Reading from/);
        Object.defineProperty(document, 'hidden', { configurable: true, value: true });

        act(() => mocks.reader.current.onProgress(place('c4'), 0.5));

        expect(mocks.savePlaceWhileLeaving).toHaveBeenCalledWith('b1', { locator: place('c4'), progress: 0.5 }, undefined);
    });
});

describe('a PDF', () => {
    it('opens as pages, and from where the audiobook stopped when asked', async () => {
        mocks.getPages.mockResolvedValue({ startPage: 2, pages: Array.from({ length: 11 }, (_, index) => ({ index })), contents: [] });
        mocks.getBook.mockResolvedValue({ ...book(null), opensAsPages: true, otherEditions: [{ id: 'a1', format: 'Audiobook', lastListenedAt: '2026-12-31T11:00:00Z' }] });
        mocks.placeFrom.mockResolvedValue({ progress: 0.5, isExact: false });
        mocks.confirm.mockResolvedValue(true);
        show();
        expect(await screen.findByText('Pages from 5')).toBeInTheDocument();
        expect(mocks.getEbookAddress).not.toHaveBeenCalled();
    });
});
