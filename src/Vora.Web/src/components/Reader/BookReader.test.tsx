import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import type { ReaderEngine, ReaderEngineEvents, ReaderEngineFactory } from '../../reader/ReaderEngine';
import type { ReaderLook, ReadingLocator } from '../../reader/readingTypes';
import BookReader from './BookReader';

const at = (position: number): ReadingLocator =>
    ({ href: 'one', type: 'application/xhtml+xml', locations: { progression: position / 10, totalProgression: position / 10, position } });

const state = vi.hoisted(() => ({
    events: undefined as ReaderEngineEvents | undefined,
    engine: undefined as ReaderEngine | undefined,
    openedAt: [] as (ReadingLocator | undefined)[],
}));

vi.mock('../../reader/ReadiumEngine', () => ({
    createReadiumEngine: ((_container, _book, _look, events) => {
        state.events = events;
        state.engine = {
            open: async place => {
                state.openedAt.push(place);
                return 'exact';
            },
            next: vi.fn(async () => true), previous: vi.fn(async () => true), goTo: vi.fn(async () => 'exact' as const),
            setLook: vi.fn(async () => undefined), setMarks: vi.fn(async () => []), place: () => at(1),
            chapter: async () => undefined, shows: () => true, close: vi.fn(async () => undefined),
        };
        return state.engine;
    }) satisfies ReaderEngineFactory,
}));

const answers: Record<string, object> = {
    'manifest.json': { metadata: { title: 'Moby-Dick' }, readingOrder: [{ href: 'one' }], toc: [{ href: 'one', title: 'Loomings' }] },
    'positions.json': { positions: [at(1), at(2)] },
    'narration.json': [{ href: 'one', items: [{ fragment: 's1', begin: 0, end: 4 }] }],
};

const props = { title: 'Moby-Dick', baseUrl: '/api/books/read/t/', startLocator: null, onProgress: vi.fn(), onClose: vi.fn() };

async function openBook(extra: Partial<Parameters<typeof BookReader>[0]> = {}) {
    const view = render(<BookReader {...props} {...extra} />);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Contents' })).toBeEnabled());
    act(() => state.events!.moved(at(1), false));
    return view;
}

describe('BookReader', () => {
    beforeEach(() => {
        localStorage.clear();
        localStorage.setItem('reader_settings', '{"tipsSeen":true}');
        state.openedAt = [];
        vi.clearAllMocks();
        vi.stubGlobal('fetch', vi.fn(async (address: string) => Response.json(answers[address.split('/').pop() ?? ''])));
    });
    afterEach(() => void vi.unstubAllGlobals());

    it('shows the tips once', async () => {
        localStorage.clear();
        const { unmount } = await openBook();
        fireEvent.click(await screen.findByRole('button', { name: 'Got it' }));
        unmount();
        await openBook();
        expect(screen.queryByRole('dialog')).toBeNull();
    });

    it('turns pages with the keys, but not while a panel is open', async () => {
        await openBook();
        fireEvent.keyDown(window, { key: 'ArrowRight' });
        fireEvent.keyDown(window, { key: 'PageUp' });
        expect(state.engine!.next).toHaveBeenCalledTimes(1);
        expect(state.engine!.previous).toHaveBeenCalledTimes(1);
        fireEvent.click(screen.getByRole('button', { name: 'Contents' }));
        fireEvent.keyDown(window, { key: 'ArrowRight' });
        expect(state.engine!.next).toHaveBeenCalledTimes(1);
        fireEvent.click(screen.getByRole('button', { name: 'Loomings' }));
        expect(state.engine!.goTo).toHaveBeenCalledWith(expect.objectContaining({ href: 'one' }));
        expect(screen.queryByRole('dialog')).toBeNull();
    });

    it('changes the look and keeps it for the next book', async () => {
        const { unmount } = await openBook();
        fireEvent.click(screen.getByRole('button', { name: 'Text and pages' }));
        fireEvent.click(screen.getByRole('button', { name: 'Larger text' }));
        fireEvent.click(screen.getByRole('button', { name: /Black/ }));
        await waitFor(() => expect(state.engine!.setLook).toHaveBeenLastCalledWith(
            expect.objectContaining<Partial<ReaderLook>>({ textScale: 1.15, colors: expect.objectContaining({ background: '#000000' }) as ReaderLook['colors'] })));
        unmount();
        await openBook();
        fireEvent.click(screen.getByRole('button', { name: 'Text and pages' }));
        expect(screen.getByText('115%')).toBeInTheDocument();
    });

    it('saves the place, also when the book is closed', async () => {
        const onProgress = vi.fn();
        const { unmount } = await openBook({ onProgress });
        act(() => state.events!.moved(at(2), false));
        act(() => state.events!.moved(at(3), false));
        unmount();
        expect(onProgress.mock.calls.map(call => (JSON.parse(call[0] as string) as ReadingLocator).locations.position)).toEqual([2, 3]);
    });

    it('starts at the saved place, and at the start when it cannot be read', async () => {
        const { unmount } = await openBook({ startLocator: JSON.stringify(at(4)) });
        unmount();
        await openBook({ startLocator: 'not a place' });
        expect(state.openedAt).toEqual([at(4), undefined]);
    });

    it('goes to a chapter picked outside the reader', async () => {
        const { rerender } = await openBook();
        rerender(<BookReader {...props} chapter="two" />);
        await waitFor(() => expect(state.engine!.goTo).toHaveBeenCalledWith(expect.objectContaining({ href: 'two' })));
    });

    it('asks before opening a website, and Escape closes the question before the book', async () => {
        const opened = vi.spyOn(window, 'open').mockReturnValue(null);
        const onClose = vi.fn();
        await openBook({ onClose });
        act(() => state.events!.linkOpened('https://example.com/'));
        expect(opened).not.toHaveBeenCalled();
        fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' });
        await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
        expect(onClose).not.toHaveBeenCalled();
        act(() => state.events!.linkOpened('https://example.com/'));
        fireEvent.click(screen.getByRole('button', { name: 'Open' }));
        expect(opened).toHaveBeenCalledWith('https://example.com/', '_blank', 'noopener,noreferrer');
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onClose).toHaveBeenCalledTimes(1);
    });

    it('opens again at the chapter that would not load', async () => {
        await openBook();
        act(() => state.events!.chapterFailed(at(2)));
        fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
        await waitFor(() => expect(state.openedAt).toHaveLength(2));
        expect(state.openedAt[1]).toEqual(at(2));
    });

    it('offers read-along only for a narrated book, and Follow once the reader looks away', async () => {
        const readAlong = { seconds: 1, playing: true, onToggle: vi.fn(), onSeek: vi.fn() };
        await openBook({ readAlong });
        expect(screen.queryByRole('button', { name: 'Follow' })).toBeNull();
        fireEvent.keyDown(window, { key: 'ArrowRight' });
        fireEvent.click(await screen.findByRole('button', { name: 'Follow' }));
        await waitFor(() => expect(screen.queryByRole('button', { name: 'Follow' })).toBeNull());
        fireEvent.click(screen.getByRole('button', { name: 'Pause' }));
        expect(readAlong.onToggle).toHaveBeenCalled();
    });
});
