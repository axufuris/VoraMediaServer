import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import type { ReaderEngine, ReaderEngineEvents, ReaderEngineFactory } from '../../reader/ReaderEngine';
import type { ReaderLook, ReadingLocator } from '../../reader/readingTypes';
import BookReader, { type ReadAlongPlayer } from './BookReader';
import type { ReaderNotes } from './useReaderNotes';

const at = (position: number): ReadingLocator =>
    ({ href: 'one', type: 'application/xhtml+xml', locations: { progression: position / 10, totalProgression: position / 10, position } });

const state = vi.hoisted(() => ({
    events: undefined as ReaderEngineEvents | undefined,
    engine: undefined as ReaderEngine | undefined,
    openedAt: [] as (ReadingLocator | undefined)[],
    dialog: { prompt: vi.fn(async (): Promise<string | null> => 'A good start'), alert: vi.fn(), confirm: vi.fn() },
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
            chapter: async () => undefined, shows: () => true, clearSelection: vi.fn(), close: vi.fn(async () => undefined),
        };
        return state.engine;
    }) satisfies ReaderEngineFactory,
}));

const answers: Record<string, object> = {
    'manifest.json': { metadata: { title: 'Moby-Dick' }, readingOrder: [{ href: 'one' }], toc: [{ href: 'one', title: 'Loomings' }] },
    'positions.json': { positions: [at(1), at(2)] },
    'narration.json': [{ href: 'one', items: [{ fragment: 's1', begin: 0, end: 4 }] }],
};

vi.mock('../../dialogs', () => ({ useDialog: () => state.dialog }));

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

    it('offers what comes next in a playlist on the last page only', async () => {
        const onRead = vi.fn();
        await openBook({ next: { title: 'Kim', onRead } });
        expect(screen.queryByRole('button', { name: /Next: Kim/ })).toBeNull();

        act(() => state.events!.moved(at(2), true));
        fireEvent.click(screen.getByRole('button', { name: /Next: Kim/ }));

        expect(onRead).toHaveBeenCalled();
    });

    it('keeps the bars while the place slider is dragged', async () => {
        await openBook();
        vi.useFakeTimers();
        try {
            const slider = screen.getByRole('slider', { name: 'Place in the book' });
            const bar = slider.closest('footer')!;
            fireEvent.pointerMove(bar, { pointerType: 'mouse' });
            fireEvent.change(slider, { target: { value: '500' } });
            act(() => void vi.advanceTimersByTime(10_000));
            expect(bar).not.toHaveAttribute('inert');

            await act(async () => void fireEvent.pointerUp(slider));
            expect(state.engine!.goTo).toHaveBeenCalled();
            act(() => void vi.advanceTimersByTime(10_000));
            expect(bar).toHaveAttribute('inert');
        } finally {
            vi.useRealTimers();
        }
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

    it('shows what comes next once the last page is turned', async () => {
        await openBook({ ending: <p>Up next</p> });
        fireEvent.keyDown(window, { key: 'ArrowRight' });
        expect(screen.queryByText('Up next')).not.toBeInTheDocument();

        vi.mocked(state.engine!.next).mockResolvedValue(false);
        fireEvent.keyDown(window, { key: 'ArrowRight' });
        expect(await screen.findByText('Up next')).toBeInTheDocument();

        fireEvent.keyDown(window, { key: 'ArrowLeft' });
        expect(screen.queryByText('Up next')).not.toBeInTheDocument();
        expect(state.engine!.previous).not.toHaveBeenCalled();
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
        const readAlong = { seconds: 1, playing: true, started: true, onToggle: vi.fn(), onSeek: vi.fn() };
        await openBook({ readAlong });
        expect(screen.queryByRole('button', { name: 'Follow' })).toBeNull();
        fireEvent.keyDown(window, { key: 'ArrowRight' });
        fireEvent.click(await screen.findByRole('button', { name: 'Follow' }));
        await waitFor(() => expect(screen.queryByRole('button', { name: 'Follow' })).toBeNull());
        fireEvent.click(screen.getByRole('button', { name: 'Pause' }));
        expect(readAlong.onToggle).toHaveBeenCalled();
    });
});

describe('BookReader read-along', () => {
    const along = (change: Partial<ReadAlongPlayer> = {}): ReadAlongPlayer => ({ seconds: 0, playing: false, started: false, onToggle: vi.fn(), onSeek: vi.fn(), ...change });

    beforeEach(() => {
        localStorage.clear();
        localStorage.setItem('reader_settings', '{"tipsSeen":true}');
        vi.stubGlobal('fetch', vi.fn(async (address: string) => Response.json(address.endsWith('narration.json')
            ? [{ href: 'one', items: [{ fragment: 's1', begin: 3, end: 4 }, { fragment: 's2', begin: 4, end: 9 }] }]
            : answers[address.split('/').pop() ?? ''])));
    });
    afterEach(() => void vi.unstubAllGlobals());

    it('opens without waiting for a recording that is part of the book', async () => {
        let arrive = (times: Response): void => void times;
        const times = new Promise<Response>(resolve => { arrive = resolve; });
        const links = [{ href: 'narration.json', rel: 'narration' }, { href: 'narration/index.m3u8', rel: 'narration-audio' }];
        vi.stubGlobal('fetch', vi.fn((address: string) => address.endsWith('narration.json')
            ? times
            : Promise.resolve(Response.json(address.endsWith('manifest.json') ? { ...answers['manifest.json'], links } : answers['positions.json']))));
        const onNarration = vi.fn();
        await openBook({ readAlong: along(), onNarration });
        expect(screen.queryByRole('button', { name: 'Read along' })).not.toBeInTheDocument();

        await act(async () => arrive(Response.json([{ href: 'one', items: [{ fragment: 's1', begin: 0, end: 4 }] }])));

        expect(await screen.findByRole('button', { name: 'Read along' })).toBeInTheDocument();
        expect(onNarration).toHaveBeenCalledWith(expect.stringMatching(/\/api\/books\/read\/t\/narration\/index\.m3u8$/));
    });

    it('starts at the first sentence on the page, or where the audiobook stopped when that is on it', async () => {
        const first = along();
        const { unmount } = await openBook({ readAlong: first });
        await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Read along' })); });
        expect(first.onToggle).toHaveBeenCalledWith(3);
        unmount();
        const second = along({ savedSeconds: 6 });
        await openBook({ readAlong: second });
        await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Read along' })); });
        expect(second.onToggle).toHaveBeenCalledWith(4);
    });

    it('goes on with a paused audiobook, and starts by itself when asked to', async () => {
        const paused = along({ started: true });
        const { unmount } = await openBook({ readAlong: paused });
        await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Read along' })); });
        expect(paused.onToggle).toHaveBeenCalledWith();
        unmount();
        const asked = along();
        await openBook({ readAlong: asked, startReadingAlong: true });
        await waitFor(() => expect(asked.onToggle).toHaveBeenCalledExactlyOnceWith(3));
    });

    it('turns past the last page when a voice has read the book to its end, and lets go of the sentence', async () => {
        const { rerender } = await openBook({ readAlong: along({ seconds: 4, playing: true, started: true }) });
        act(() => state.events!.moved(at(2), true));
        vi.mocked(state.engine!.setMarks).mockClear();

        await act(async () => rerender(<BookReader {...props} readAlong={along({ seconds: 4, finished: true })} />));

        expect(state.engine!.next).toHaveBeenCalledTimes(1);
        expect(state.engine!.setMarks).toHaveBeenLastCalledWith(expect.anything(), []);
        expect(screen.queryByRole('button', { name: 'Follow' })).not.toBeInTheDocument();
    });
});

describe('BookReader notes', () => {
    const passage = { href: 'one', type: '', locations: { progression: 0.1, totalProgression: 0.1 }, text: { highlight: 'Call me Ishmael' } };
    const titled = (place: object) => JSON.stringify({ ...place, title: 'Loomings' });
    const selection = { text: 'Call me Ishmael', locator: passage, box: { left: 10, top: 10, width: 80, height: 20 } };
    const saved = { id: 'n1', kind: 'Highlight' as const, locator: JSON.stringify(passage), quotedText: 'Call me Ishmael', note: null, color: 'Green' as const, createdAt: '' };
    const notesWith = (items: ReaderNotes['items'] = []): ReaderNotes => ({ items, add: vi.fn(async () => true), update: vi.fn(async () => undefined), remove: vi.fn(async () => undefined), saveAsFile: vi.fn(async () => true) });

    beforeEach(() => {
        localStorage.clear();
        localStorage.setItem('reader_settings', '{"tipsSeen":true}');
        vi.clearAllMocks();
        vi.stubGlobal('fetch', vi.fn(async (address: string) => Response.json(answers[address.split('/').pop() ?? ''])));
    });
    afterEach(() => void vi.unstubAllGlobals());

    it('highlights the selected text and lets go of it', async () => {
        const notes = notesWith();
        await openBook({ notes });
        act(() => state.events!.selected(selection));
        fireEvent.click(screen.getByRole('button', { name: 'Highlight in blue' }));
        expect(notes.add).toHaveBeenCalledWith({ kind: 'Highlight', locator: titled(passage), quotedText: 'Call me Ishmael', color: 'Blue' });
        await waitFor(() => expect(state.engine!.clearSelection).toHaveBeenCalled());
    });

    it('looks a selected word up in the book\'s dictionary, and offers nothing for a long passage', async () => {
        const onLookUp = vi.fn(async () => ({ word: 'whale', creditText: 'From here', creditUrl: 'https://example.com', meanings: [{ word: 'whale', definitions: [{ text: 'A large cetacean.' }] }] }));
        await openBook({ notes: notesWith(), onLookUp });
        act(() => state.events!.selected({ ...selection, text: 'Call me Ishmael, whoever you are' }));
        expect(screen.queryByRole('button', { name: 'Look up' })).not.toBeInTheDocument();
        act(() => state.events!.selected({ ...selection, text: 'whale ' }));
        fireEvent.click(screen.getByRole('button', { name: 'Look up' }));
        expect(await screen.findByText('A large cetacean.')).toBeInTheDocument();
        expect(onLookUp).toHaveBeenCalledWith('whale', undefined);
    });

    it('translates the selected words, and offers nothing for more than the server takes', async () => {
        const translate = vi.fn(async () => 'La baleine');
        await openBook({ notes: notesWith(), translation: { translate, options: { isAvailable: true, isSentToOpenAi: false, longestText: 20, languages: [{ code: 'fr', name: 'French' }] } } });
        act(() => state.events!.selected({ ...selection, text: 'Call me Ishmael, whoever you are' }));
        expect(screen.queryByRole('button', { name: 'Translate' })).not.toBeInTheDocument();
        act(() => state.events!.selected({ ...selection, text: 'The whale ' }));
        fireEvent.click(screen.getByRole('button', { name: 'Translate' }));
        expect(await screen.findByText('La baleine')).toBeInTheDocument();
        expect(translate).toHaveBeenCalledWith('The whale', 'fr');
    });

    it('adds a note to the selected text, and one about the page without any text', async () => {
        const notes = notesWith();
        await openBook({ notes });
        act(() => state.events!.selected(selection));
        await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Note' })); });
        expect(notes.add).toHaveBeenCalledWith({ kind: 'Note', locator: titled(passage), quotedText: 'Call me Ishmael', note: 'A good start', color: 'Yellow' });
        fireEvent.click(screen.getByRole('button', { name: 'Notes and bookmarks' }));
        await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Add a note to this page' })); });
        expect(notes.add).toHaveBeenLastCalledWith({ kind: 'Note', locator: titled(at(1)), quotedText: null, note: 'A good start', color: null });
    });

    it('keeps the selection when saving fails', async () => {
        const notes = { ...notesWith(), add: vi.fn(async () => false) };
        await openBook({ notes });
        act(() => state.events!.selected(selection));
        await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Highlight in blue' })); });
        expect(state.engine!.clearSelection).not.toHaveBeenCalled();
    });

    it('Escape lets go of the text before it closes the book', async () => {
        const onClose = vi.fn();
        await openBook({ notes: notesWith(), onClose });
        act(() => state.events!.selected(selection));
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(state.engine!.clearSelection).toHaveBeenCalled();
        expect(onClose).not.toHaveBeenCalled();
    });

    it('draws saved passages, but not bookmarks or notes about a page', async () => {
        const page = JSON.stringify(at(1));
        await openBook({ notes: notesWith([saved, { ...saved, id: 'b', kind: 'Bookmark', quotedText: null, locator: page }, { ...saved, id: 'p', kind: 'Note', quotedText: null, locator: page }]) });
        await waitFor(() => expect(state.engine!.setMarks).toHaveBeenLastCalledWith('marks', [expect.objectContaining({ id: 'n1', kind: 'highlight' })]));
    });

    it('bookmarks the page with B, and takes the bookmark away again', async () => {
        const notes = notesWith();
        const { rerender } = await openBook({ notes });
        await act(async () => { fireEvent.keyDown(window, { key: 'b' }); });
        expect(notes.add).toHaveBeenCalledWith({ kind: 'Bookmark', locator: titled(at(1)) });
        const bookmark = { ...saved, id: 'b', kind: 'Bookmark' as const, quotedText: null, locator: JSON.stringify(at(1)) };
        const marked = notesWith([bookmark]);
        rerender(<BookReader {...props} notes={marked} />);
        await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Remove the bookmark from this page' })); });
        expect(marked.remove).toHaveBeenCalledWith(bookmark);
    });

    it('lists the notes, recolours one and goes to its passage', async () => {
        const notes = notesWith([saved]);
        render(<BookReader {...props} notes={notes} />);
        await waitFor(() => expect(screen.getByRole('button', { name: 'Contents' })).toBeEnabled());
        fireEvent.click(screen.getByRole('button', { name: 'Notes and bookmarks' }));
        fireEvent.click(screen.getByRole('button', { name: 'Change to pink' }));
        expect(notes.update).toHaveBeenCalledWith(saved, { color: 'Pink' });
        fireEvent.click(screen.getByRole('button', { name: 'Save as file' }));
        expect(notes.saveAsFile).toHaveBeenCalled();
        fireEvent.click(screen.getByRole('button', { name: /Loomings/ }));
        expect(state.engine!.goTo).toHaveBeenCalledWith(passage);
    });
});
