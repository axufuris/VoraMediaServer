import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type ComicReader from '../../../components/ComicReader/ComicReader';
import { madeUpIssue, madeUpIssueDetails, madeUpSeriesDetails, madeUpState } from '../../../components/Comics/madeUpComics';
import ReadComicPage from './ReadComicPage';

type ReaderProps = Parameters<typeof ComicReader>[0];

const mocks = vi.hoisted(() => ({
    getIssue: vi.fn(), getPages: vi.fn(), getSeries: vi.fn(), getState: vi.fn(), savePlace: vi.fn(), savePlaceWhileLeaving: vi.fn(), markSeries: vi.fn(), getPlaylist: vi.fn(), report: vi.fn(),
    dialog: { confirm: vi.fn(), alert: vi.fn() },
    reader: { current: null as unknown as ReaderProps },
}));

vi.mock('../../../api/Books/readingActivityService', () => ({ readingActivityService: { report: mocks.report } }));
vi.mock('../../../api/Comics/comicService', () => ({ comicService: mocks }));
vi.mock('../../../components/Voices/useVoraVoices', () => ({ useVoraVoices: () => undefined }));
vi.mock('../../../api/Collections/playlistService', () => ({ playlistService: { getPlaylist: mocks.getPlaylist } }));
vi.mock('../../../dialogs', () => ({ useDialog: () => mocks.dialog }));
vi.mock('../../../components/ComicReader/ComicReader', () => ({
    default: (props: ReaderProps) => {
        mocks.reader.current = props;
        return <p>{props.title} from page {(props.startPage ?? 0) + 1}, {props.pages[0].address}</p>;
    },
}));

const pagesOf = (name: string, startPage = 0) => ({
    issueId: 'i1', versionId: 'v1', direction: 'LeftToRight', startPage, expiresAt: '',
    pages: [0, 1, 2].map(index => ({ index, width: 800, height: 1200, isDoublePage: false, smallUrl: `/${name}/${index}s`, mediumUrl: `/${name}/${index}m`, largeUrl: `/${name}/${index}` })),
});

const show = (id = 'i1') => render(
    <MemoryRouter initialEntries={[`/read-comic/${id}`]}>
        <Routes>
            <Route path="/read-comic/:id" element={<ReadComicPage />} />
            <Route path="/comic/:id" element={<p>The issue page</p>} />
        </Routes>
    </MemoryRouter>,
);

const setHidden = (hidden: boolean) => {
    Object.defineProperty(document, 'hidden', { configurable: true, value: hidden });
    document.dispatchEvent(new Event('visibilitychange'));
};
const later = (ms: number) => act(async () => { await vi.advanceTimersByTimeAsync(ms); });

beforeEach(() => {
    vi.resetAllMocks();
    vi.useFakeTimers({ shouldAdvanceTime: true });
    Object.defineProperty(document, 'hidden', { configurable: true, value: false });
    mocks.getIssue.mockImplementation((id: string) => Promise.resolve(madeUpIssueDetails(Number(id.slice(1)))));
    mocks.getPages.mockResolvedValue(pagesOf('one'));
    mocks.getSeries.mockResolvedValue(madeUpSeriesDetails());
    mocks.getState.mockResolvedValue(madeUpState());
    mocks.savePlace.mockResolvedValue(madeUpState({ pageIndex: 1 }));
    mocks.markSeries.mockResolvedValue(undefined);
});

afterEach(() => { vi.useRealTimers(); });

describe('the next issue under the spoiler guard', () => {
    it('shows its cover once this one is finished', async () => {
        const next = madeUpIssue(2);
        mocks.getIssue.mockResolvedValueOnce({ ...madeUpIssueDetails(1), next: { ...next, coverUrl: null, hidesSpoilers: true } });
        mocks.savePlace.mockResolvedValue(madeUpState({ pageIndex: 2, isFinished: true }));
        show();
        await screen.findByText(/from page 1/);
        expect(mocks.reader.current.next?.hidesSpoilers).toBe(true);

        mocks.getIssue.mockResolvedValue({ ...madeUpIssueDetails(1), next: { ...next, coverUrl: '/two.jpg', hidesSpoilers: false } });
        act(() => mocks.reader.current.onProgress(2, 1));
        await later(5_000);
        expect(mocks.reader.current.next).toMatchObject({ coverUrl: '/two.jpg', hidesSpoilers: false });
    });
});

describe('a comic of tall strips', () => {
    it('opens as a webtoon until another view is picked for its series', async () => {
        const tall = pagesOf('one');
        mocks.getPages.mockResolvedValue({ ...tall, pages: tall.pages.map(page => ({ ...page, height: 9000 })) });
        show();
        await screen.findByText(/from page 1/);
        expect(mocks.reader.current.ownView).toBe('webtoon');
        act(() => mocks.reader.current.onOwnView('single'));
        expect(localStorage.getItem('comic_strip_views')).toContain('single');
    });

    it('leaves an ordinary comic to the usual view', async () => {
        show();
        await screen.findByText(/from page 1/);
        expect(mocks.reader.current.ownView).toBeUndefined();
    });
});

describe('saving the page', () => {
    it('opens where the server says and saves at most every five seconds', async () => {
        mocks.getPages.mockResolvedValue(pagesOf('one', 1));
        show();
        expect(await screen.findByText('Harbor Watch #1 from page 2, /one/0')).toBeInTheDocument();

        act(() => mocks.reader.current.onProgress(1, 0.6));
        await later(10);
        act(() => mocks.reader.current.onProgress(2, 0.9));
        act(() => mocks.reader.current.onProgress(1, 0.6));
        act(() => mocks.reader.current.onProgress(2, 0.9));
        await later(1000);
        expect(mocks.savePlace.mock.calls.map(call => call[1].pageIndex)).toEqual([1]);

        await later(4500);
        expect(mocks.savePlace.mock.calls.map(call => call[1].pageIndex)).toEqual([1, 2]);
    });

    it('saves the last page when the reader closes', async () => {
        const { unmount } = show();
        await screen.findByText(/from page 1/);
        await later(0);
        act(() => mocks.reader.current.onProgress(1, 0.6));
        await later(10);
        act(() => mocks.reader.current.onProgress(2, 1));

        unmount();

        expect(mocks.savePlace).toHaveBeenLastCalledWith('i1', { pageIndex: 2 }, undefined);
    });

    it('sends the page while the browser page is being left', async () => {
        show();
        await screen.findByText(/from page 1/);
        await later(0);
        act(() => mocks.reader.current.onProgress(1, 0.6));

        act(() => setHidden(true));

        expect(mocks.savePlaceWhileLeaving).toHaveBeenCalledWith('i1', { pageIndex: 1 }, undefined);
    });

    it('sends the page once when another address is loaded, even during a save', async () => {
        show();
        await screen.findByText(/from page 1/);
        await later(0);
        mocks.savePlace.mockReturnValue(new Promise(() => undefined));
        act(() => mocks.reader.current.onProgress(1, 0.6));
        await later(10);
        act(() => mocks.reader.current.onProgress(2, 0.9));

        act(() => { window.dispatchEvent(new Event('pagehide')); });
        act(() => setHidden(true));

        expect(mocks.savePlaceWhileLeaving.mock.calls).toEqual([['i1', { pageIndex: 2 }, undefined]]);
    });

    it('tries again with the age of the page when a save fails', async () => {
        vi.spyOn(console, 'warn').mockImplementation(() => undefined);
        mocks.savePlace.mockRejectedValueOnce(new Error('offline'));
        show();
        await screen.findByText(/from page 1/);
        await later(0);
        act(() => mocks.reader.current.onProgress(1, 0.6));

        await later(15_100);

        expect(mocks.savePlace).toHaveBeenCalledTimes(2);
        expect(mocks.savePlace.mock.calls[1][1]).toEqual({ pageIndex: 1, secondsAgo: 15 });
    });

    it('offers the page another device got to', async () => {
        mocks.dialog.confirm.mockResolvedValue(true);
        mocks.getState.mockResolvedValue(madeUpState({ pageIndex: 2, deviceName: 'Living room', lastReadAt: '2026-12-31T10:00:00Z' }));
        show();
        await screen.findByText(/from page 1/);
        await later(0);

        act(() => setHidden(true));
        await act(async () => setHidden(false));

        await waitFor(() => expect(mocks.dialog.confirm).toHaveBeenCalledWith(expect.objectContaining({ message: 'You were on page 3 on Living room.' })));
        expect(await screen.findByText(/from page 3/)).toBeInTheDocument();
    });
});

describe('opening', () => {
    it('says why a comic cannot be opened', async () => {
        mocks.getPages.mockRejectedValue({ isAxiosError: true, response: { status: 409, data: { detail: 'The file is damaged.' } } });
        show();

        expect(await screen.findByText(/The file is damaged\./)).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Go to issue' }));
        expect(screen.getByText('The issue page')).toBeInTheDocument();
    });

    it('asks for new addresses once for each page that fails', async () => {
        show();
        await screen.findByText(/one/);
        mocks.getPages.mockResolvedValue(pagesOf('two'));

        await act(async () => mocks.reader.current.onPageFailed?.(1));
        expect(screen.getByText(/\/two\/0/)).toBeInTheDocument();
        expect(mocks.report).not.toHaveBeenCalled();
        await act(async () => mocks.reader.current.onPageFailed?.(1));
        await act(async () => mocks.reader.current.onPageFailed?.(1));

        expect(mocks.report).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({ kind: 'page', itemId: 'i1', position: 'page 2' }), undefined);
        expect(mocks.getPages.mock.calls).toEqual([['i1', undefined, undefined], ['i1', 'v1', undefined]]);
    });

    it('says with a saved page which voice reads it aloud', async () => {
        show();
        await screen.findByText(/one/);
        act(() => mocks.reader.current.onAloudChange?.('Iris'));
        act(() => mocks.reader.current.onProgress(1));
        setHidden(true);
        await later(6000);
        expect([...mocks.savePlace.mock.calls, ...mocks.savePlaceWhileLeaving.mock.calls][0][1]).toMatchObject({ pageIndex: 1, voice: 'Iris' });
    });

    it('follows the playlist it was opened from instead of the series', async () => {
        mocks.getIssue.mockImplementation((id: string) => Promise.resolve(madeUpIssueDetails(Number(id.slice(1)), id === 'i1' ? { next: madeUpIssue(2) } : {})));
        mocks.getPlaylist.mockResolvedValue({ items: [1, 7].map(number => ({ id: `p${number}`, mediaItemId: `i${number}`, title: '', isPlayed: false, comicIssue: madeUpIssue(number) })) });
        show('i1?playlist=pl');
        await waitFor(() => expect(mocks.reader.current?.next?.title).toBe(madeUpIssue(7).seriesTitle));

        act(() => mocks.reader.current.next?.onRead());

        await waitFor(() => expect(mocks.getIssue).toHaveBeenCalledWith('i7', undefined));
        expect(mocks.getIssue).not.toHaveBeenCalledWith('i2', undefined);
    });

    it('goes on to the next issue', async () => {
        mocks.getIssue.mockImplementation((id: string) => Promise.resolve(madeUpIssueDetails(Number(id.slice(1)), id === 'i1' ? { next: madeUpIssue(2) } : {})));
        show();
        await screen.findByText(/Harbor Watch #1/);

        act(() => mocks.reader.current.next?.onRead());

        expect(await screen.findByText(/Harbor Watch #2/)).toBeInTheDocument();
        expect(mocks.reader.current.next).toBeUndefined();
    });
});

describe('starting far into a series', () => {
    beforeEach(() => {
        mocks.getIssue.mockResolvedValue(madeUpIssueDetails(120, { previous: madeUpIssue(119) }));
    });

    it('offers to mark the earlier issues as read', async () => {
        mocks.dialog.confirm.mockResolvedValue(true);
        show('i120');

        expect(await screen.findByText(/Harbor Watch #120/)).toBeInTheDocument();
        expect(mocks.dialog.confirm).toHaveBeenCalledWith(expect.objectContaining({ title: 'Mark issues 1–119 as read?' }));
        expect(mocks.markSeries).toHaveBeenCalledWith('s1', true, 'i119', undefined);
    });

    it('does not ask once the series was started', async () => {
        mocks.getSeries.mockResolvedValue(madeUpSeriesDetails({ upNext: { kind: 'Next', issue: madeUpIssue(4) } }));
        show('i120');

        await waitFor(() => expect(screen.getByText(/Harbor Watch #120/)).toBeInTheDocument());
        expect(mocks.dialog.confirm).not.toHaveBeenCalled();
    });
});
