import type { ReaderEngine, ReaderEngineEvents } from './ReaderEngine';
import { ReaderCore, type ReaderCoreEvents } from './ReaderCore';
import { READER_THEMES } from './readerThemes';
import type { ReaderLook, ReadingBook, ReadingLocator, SpokenPart } from './readingTypes';

const at = (href: string, progression: number, totalProgression: number, position: number): ReadingLocator =>
    ({ href, type: 'application/xhtml+xml', locations: { progression, totalProgression, position } });

const book: ReadingBook = {
    base: 'http://vora/api/books/read/t/',
    manifest: {
        metadata: { title: 'A book' },
        readingOrder: [{ href: 'cover' }, { href: 'one' }, { href: 'two' }],
        toc: [{ href: 'one#top', title: 'One', children: [{ href: 'one#part', title: 'Part' }] }, { href: 'two', title: 'Two' }],
    },
    positions: [at('cover', 0, 0, 1), at('one', 0, 0.1, 2), at('one', 0.5, 0.3, 3), at('two', 0, 0.5, 4), at('two', 0.5, 0.75, 5)],
    spoken: [
        { href: 'one', fragment: 's1', begin: 0, end: 2 },
        { href: 'one', fragment: 's2', begin: 2, end: 5 },
        { href: 'two', fragment: 's3', begin: 5, end: 9 },
    ],
};

const look: ReaderLook = {
    font: 'literata', textScale: 1, bold: false, lineHeight: null, wordSpacing: null, margins: 'normal',
    justify: null, hyphens: null, layout: 'pages', spreads: true, colors: READER_THEMES.sepia,
};

function setUp(events: ReaderCoreEvents = {}, changed: Partial<ReadingBook> = {}) {
    let told!: ReaderEngineEvents;
    const shown = new Set<string>();
    const engine = {
        open: vi.fn(async () => 'exact' as const),
        next: vi.fn(async () => true),
        previous: vi.fn(async () => true),
        goTo: vi.fn(async () => 'exact' as const),
        setLook: vi.fn(async () => undefined),
        setMarks: vi.fn(async () => []),
        clearSelection: vi.fn(),
        place: vi.fn(() => at('one', 0, 0.1, 2)),
        chapter: vi.fn(async () => new DOMParser().parseFromString('<p>a whale, a Whale</p>', 'text/html')),
        hasReached: vi.fn((): boolean | undefined => undefined),
        shows: vi.fn((_: string, fragment: string) => shown.has(fragment)),
        close: vi.fn(async () => undefined),
    } satisfies ReaderEngine;
    const core = new ReaderCore({
        container: document.createElement('div'), book: { ...book, ...changed }, look, events,
        createEngine: (_container, _book, _look, engineEvents) => {
            told = engineEvents;
            return engine;
        },
    });
    return { core, engine, shown, tell: () => told };
}

describe('opening', () => {
    beforeEach(() => {
        vi.useFakeTimers();
        vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    });
    afterEach(() => {
        vi.useRealTimers();
        vi.restoreAllMocks();
    });

    it('opens the book again at the same place when the first try gets stuck', async () => {
        const moved = vi.fn();
        const chapterFailed = vi.fn();
        const savePlace = vi.fn();
        const { core, engine, tell } = setUp({ moved, chapterFailed, savePlace });
        engine.open.mockReturnValueOnce(new Promise(() => undefined));
        const opened = core.open();
        tell().moved(at('cover', 0, 0, 1), false);
        tell().chapterFailed(at('cover', 0, 0, 1));
        await vi.advanceTimersByTimeAsync(10000);
        expect((await opened).arrival).toBe('exact');
        expect(engine.close).toHaveBeenCalledTimes(1);
        expect(engine.open).toHaveBeenCalledTimes(2);
        expect(moved).not.toHaveBeenCalled();
        expect(chapterFailed).not.toHaveBeenCalled();
        tell().moved(at('two', 0, 0.5, 4), false);
        expect(moved).toHaveBeenCalledTimes(1);
        expect(savePlace).not.toHaveBeenCalled();
    });

    it('gives up when the second try gets stuck too', async () => {
        const { core, engine } = setUp();
        engine.open.mockReturnValue(new Promise(() => undefined));
        const failed = expect(core.open()).rejects.toThrow('too long');
        await vi.advanceTimersByTimeAsync(40000);
        await failed;
        expect(engine.open).toHaveBeenCalledTimes(2);
    });

    it('does not count the time the page is hidden, or try again once closed', async () => {
        const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
        const { core, engine } = setUp();
        engine.open.mockReturnValue(new Promise(() => undefined));
        const failed = expect(core.open()).rejects.toThrow('too long');
        await vi.advanceTimersByTimeAsync(60000);
        expect(engine.open).toHaveBeenCalledTimes(1);
        hidden.mockReturnValue(false);
        await core.close();
        await vi.advanceTimersByTimeAsync(10000);
        await failed;
        expect(engine.open).toHaveBeenCalledTimes(1);
    });
});

describe("a book's own recording", () => {
    const parts = book.spoken;

    it('opens before the recording is ready, and says when it is', async () => {
        let arrive = (all: SpokenPart[]): void => void all;
        const narrationReady = vi.fn();
        const { core, engine } = setUp({ narrationReady }, { spoken: [], ownNarration: { audio: 'sound.m3u8', parts: new Promise(resolve => { arrive = resolve; }) } });
        expect((await core.open()).canReadAlong).toBe(false);
        expect(narrationReady).not.toHaveBeenCalled();

        arrive(parts);

        await vi.waitFor(() => expect(narrationReady).toHaveBeenCalledWith('sound.m3u8'));
        await core.speakAt(6);
        expect(engine.goTo).toHaveBeenCalled();
    });

    it('stays quiet when the recording could not be read', async () => {
        const narrationReady = vi.fn();
        const { core } = setUp({ narrationReady }, { spoken: [], ownNarration: { audio: 'sound.m3u8', parts: Promise.resolve([]) } });
        await core.open();
        await Promise.resolve();
        expect(narrationReady).not.toHaveBeenCalled();
    });
});

describe('saving the place', () => {
    beforeEach(() => void vi.useFakeTimers());
    afterEach(() => void vi.useRealTimers());

    it('saves a turned page at once, then at most every five seconds', () => {
        const savePlace = vi.fn();
        const { tell } = setUp({ savePlace });
        tell().moved(at('one', 0, 0.1, 2), false);
        expect(savePlace).not.toHaveBeenCalled();
        tell().moved(at('one', 0.5, 0.3, 3), false);
        expect(savePlace).toHaveBeenCalledTimes(1);
        tell().moved(at('two', 0, 0.5, 4), false);
        tell().moved(at('two', 0.5, 0.75, 5), false);
        expect(savePlace).toHaveBeenCalledTimes(1);
        vi.advanceTimersByTime(5000);
        expect(savePlace).toHaveBeenCalledTimes(2);
        expect(savePlace).toHaveBeenLastCalledWith(at('two', 0.5, 0.75, 5), 0.75);
    });

    it('saves what is waiting on closing, once', async () => {
        const savePlace = vi.fn();
        const { core, tell } = setUp({ savePlace });
        for (const place of [at('cover', 0, 0, 1), at('one', 0, 0.1, 2), at('two', 0, 0.5, 4)]) tell().moved(place, false);
        await core.close();
        await core.close();
        vi.advanceTimersByTime(10000);
        expect(savePlace.mock.calls.map(call => (call[0] as ReadingLocator).href)).toEqual(['one', 'two']);
    });

    it('keeps the saved place through a peek at the first page', () => {
        const savePlace = vi.fn();
        const { core, tell } = setUp({ savePlace });
        tell().moved(at('two', 0, 0.5, 4), false);
        tell().moved(at('cover', 0, 0, 1), false);
        core.savePlaceNow();
        expect(savePlace).not.toHaveBeenCalled();
    });

    it('calls the last page the end of the book', () => {
        const savePlace = vi.fn();
        const moved = vi.fn();
        const { tell } = setUp({ savePlace, moved });
        tell().moved(at('one', 0, 0.1, 2), false);
        tell().moved(at('two', 0.5, 0.75, 5), true);
        expect(savePlace).toHaveBeenLastCalledWith(expect.anything(), 1);
        expect(moved).toHaveBeenLastCalledWith(expect.objectContaining({ progress: 1, atEnd: true }));
    });
});

describe('where the reader is', () => {
    it('names the chapter, its contents entry and what is left of it', () => {
        const moved = vi.fn();
        const { tell } = setUp({ moved });
        tell().moved(at('one', 0, 0.1, 2), false);
        expect(moved).toHaveBeenLastCalledWith(expect.objectContaining({ chapterTitle: 'One', contentsIndex: 0, page: 2, pages: 5, pagesLeftInChapter: 1 }));
        tell().moved(at('cover', 0, 0, 1), false);
        expect(moved).toHaveBeenLastCalledWith(expect.objectContaining({ chapterTitle: undefined, contentsIndex: -1, pagesLeftInChapter: 0 }));
    });

    it('tells apart the chapters that share one file, by what is on the page or else by where the server found them', async () => {
        const moved = vi.fn();
        const toc = [{ href: 'one#a', title: 'A', properties: { progression: 0 } }, { href: 'one#b', title: 'B', properties: { progression: 0.5 } }, { href: 'two', title: 'C' }];
        const { core, engine, tell } = setUp({ moved }, { manifest: { ...book.manifest, toc } });
        expect(core.contents.map(entry => entry.start)).toEqual([0.1, 0.3, 0.5].map(start => expect.closeTo(start, 5)));
        tell().moved(at('one', 0.4, 0.26, 2), false);
        expect(moved).toHaveBeenLastCalledWith(expect.objectContaining({ chapterTitle: 'A', contentsIndex: 0, pagesLeftInChapter: 0, place: expect.objectContaining({ title: 'A' }) }));
        engine.hasReached.mockReturnValue(true);
        tell().moved(at('one', 0.45, 0.28, 2), false);
        expect(moved).toHaveBeenLastCalledWith(expect.objectContaining({ chapterTitle: 'B', contentsIndex: 1, pagesLeftInChapter: 1 }));

        engine.hasReached.mockReturnValue(undefined);
        await core.turnChapter(1);
        expect(engine.goTo).toHaveBeenLastCalledWith(expect.objectContaining({ href: 'one#b' }));
        engine.place.mockReturnValue(at('two', 0, 0.5, 4));
        await core.turnChapter(-1);
        expect(engine.goTo).toHaveBeenLastCalledWith(expect.objectContaining({ href: 'one#b' }));
    });

    it('names the right one of several chapters in a file for a search match', async () => {
        const toc = [{ href: 'one#a', title: 'A' }, { href: 'one#b', title: 'B' }];
        const { core, engine } = setUp({}, { manifest: { ...book.manifest, readingOrder: [{ href: 'one' }], toc } });
        engine.chapter.mockResolvedValue(new DOMParser().parseFromString('<h2 id="a">A</h2><p>the first whale</p><h2 id="b">B</h2><p>the second whale</p>', 'text/html'));
        const titles = [];
        for await (const match of core.search('whale')) titles.push(match.chapterTitle);
        expect(titles).toEqual(['A', 'B']);
    });

    it('turns towards the side that was asked in both reading directions', async () => {
        const left = setUp();
        await left.core.turnTowards('right');
        expect(left.engine.next).toHaveBeenCalled();
        const right = setUp({}, { manifest: { ...book.manifest, metadata: { title: 'A book', readingProgression: 'rtl' } } });
        await right.core.turnTowards('right');
        expect(right.engine.previous).toHaveBeenCalled();
        right.tell().swiped('left');
        expect(right.engine.next).toHaveBeenCalled();
    });

    it('turns pages at the edges, opens the controls in the middle', () => {
        const menuTapped = vi.fn();
        const { engine, tell } = setUp({ menuTapped });
        tell().tapped({ x: 0.9, y: 0.5, elementIds: [] });
        tell().tapped({ x: 0.1, y: 0.5, elementIds: [] });
        tell().tapped({ x: 0.5, y: 0.5, elementIds: ['s1'] });
        expect([engine.next, engine.previous, menuTapped].map(call => call.mock.calls.length)).toEqual([1, 1, 1]);
    });

    it('tells when a tap, a swipe or a button has no page to go to', async () => {
        const bookEnd = vi.fn();
        const { core, engine, tell } = setUp({ bookEnd });
        await core.next();
        expect(bookEnd).not.toHaveBeenCalled();
        engine.next.mockResolvedValue(false);
        engine.previous.mockResolvedValue(false);
        tell().tapped({ x: 0.9, y: 0.5, elementIds: [] });
        tell().swiped('left');
        await core.next();
        await vi.waitFor(() => expect(bookEnd.mock.calls.flat()).toEqual(['end', 'start', 'end']));
        tell().swipedPastEnd();
        expect(bookEnd.mock.calls.flat()).toEqual(['end', 'start', 'end', 'end']);
        expect(engine.next).toHaveBeenCalledTimes(3);
    });

    it('finishes a book that opened on its last page when it is turned past, once', async () => {
        const savePlace = vi.fn();
        const { core, engine, tell } = setUp({ savePlace });
        const last = at('two', 0.5, 0.75, 5);
        tell().moved(last, true);
        engine.next.mockResolvedValue(false);
        expect(savePlace).not.toHaveBeenCalled();
        await core.next();
        tell().moved(last, true);
        await core.next();
        expect(savePlace.mock.calls).toEqual([[last, 1]]);
    });

    it('saves the page gone back to from the end', async () => {
        const savePlace = vi.fn();
        const { core, tell } = setUp({ savePlace });
        tell().moved(at('one', 0, 0.1, 2), false);
        tell().moved(at('two', 0.5, 0.75, 5), true);
        tell().moved(at('two', 0, 0.5, 4), false);
        core.savePlaceNow();
        expect(savePlace.mock.calls.map(call => call[1])).toEqual([1, 0.5]);
    });

    it('finds words in every chapter with a locator that leads there', async () => {
        const { core } = setUp();
        const found = [];
        for await (const match of core.search('whale')) found.push(`${match.locator.href} ${match.locator.text?.highlight} ${match.chapterTitle}`);
        expect(found).toEqual(['cover whale undefined', 'cover Whale undefined', 'one whale One', 'one Whale One', 'two whale Two', 'two Whale Two']);
    });
});

describe('read-along', () => {
    it('lights the spoken sentence and turns to it only when it is out of sight', async () => {
        const { core, engine, shown } = setUp();
        shown.add('s1');
        await core.speakAt(1);
        expect(engine.goTo).not.toHaveBeenCalled();
        await core.speakAt(3);
        expect(engine.goTo).toHaveBeenCalledWith(expect.objectContaining({ href: 'one', locations: { fragments: ['s2'] } }));
        expect(engine.setMarks).toHaveBeenCalledTimes(2);
        await core.speakAt(4);
        expect(engine.setMarks).toHaveBeenCalledTimes(2);
    });

    it('turns once to the latest sentence after a while in a hidden window, not through every one it missed', async () => {
        const { core, engine } = setUp();
        let arrive!: () => void;
        engine.goTo.mockImplementationOnce(() => new Promise<'exact'>(resolve => { arrive = () => resolve('exact'); }));
        const first = core.speakAt(0);
        await core.speakAt(3);
        await core.speakAt(6);
        expect(engine.goTo).toHaveBeenCalledTimes(1);
        arrive();
        await first;
        expect(engine.goTo).toHaveBeenCalledTimes(2);
        expect(engine.goTo).toHaveBeenLastCalledWith(expect.objectContaining({ href: 'two' }));
    });

    it('stops following when a finger drags the page, and not before the audiobook has started', async () => {
        const followChanged = vi.fn();
        const { core, engine, tell } = setUp({ followChanged });
        tell().dragged();
        expect(followChanged).not.toHaveBeenCalled();
        await core.speakAt(1);
        tell().dragged();
        expect(followChanged).toHaveBeenCalledExactlyOnceWith(false);
        engine.goTo.mockClear();
        await core.speakAt(6);
        expect(engine.goTo).not.toHaveBeenCalled();
    });

    it('starts at the saved sentence when it is on the page, or else at the first one there', async () => {
        const { core, shown } = setUp();
        shown.add('s1').add('s2');
        expect(await core.speakHere(3)).toMatchObject({ fragment: 's2' });
        expect(await core.speakHere(6)).toMatchObject({ fragment: 's1' });
        expect(await core.speakHere()).toMatchObject({ fragment: 's1' });
    });

    it('stays where the reader looks until Follow is pressed', async () => {
        const followChanged = vi.fn();
        const { core, engine } = setUp({ followChanged });
        await core.speakAt(1);
        await core.next();
        expect(followChanged).toHaveBeenLastCalledWith(false);
        engine.goTo.mockClear();
        await core.speakAt(6);
        expect(engine.goTo).not.toHaveBeenCalled();
        await core.setFollowing(true);
        expect(engine.goTo).toHaveBeenCalledWith(expect.objectContaining({ href: 'two' }));
    });

    it('starts from a tapped sentence, and from the page shown on a remote', async () => {
        const spokenChosen = vi.fn();
        const { core, shown, tell } = setUp({ spokenChosen });
        shown.add('s2');
        await core.moveSentence(1);
        expect(spokenChosen).toHaveBeenLastCalledWith(book.spoken[1]);
        await core.moveSentence(1);
        expect(spokenChosen).toHaveBeenLastCalledWith(book.spoken[2]);
        tell().tapped({ x: 0.5, y: 0.5, elementIds: ['s1'] });
        expect(spokenChosen).toHaveBeenLastCalledWith(book.spoken[0]);
    });
});
