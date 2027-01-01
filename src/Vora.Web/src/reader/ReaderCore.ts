import { findQuote, findWords } from './chapterText';
import { contentsOf, currentEntry, pagesLeftInChapter, placeAtProgress, spokenAt, type ContentsEntry } from './bookMap';
import type { ReaderEngine, ReaderEngineFactory } from './ReaderEngine';
import type { Arrival, NarratedChapter, ReaderLook, ReaderMark, ReaderSelection, ReaderTap, ReadingBook, ReadingLocator, SpokenPart } from './readingTypes';
import { fragmentOf, withoutFragment } from './readingTypes';
import { TOO_LONG, within } from './within';

export const READER_FORMAT = 1;
const SAVE_EVERY_MS = 5000;
const FIRST_TRY_MS = 10000;
const LAST_TRY_MS = 30000;
const READ_ALONG = 'read-along';
const EDGE = 0.25;

export interface ReaderPosition {
    place: ReadingLocator;
    contentsIndex: number;
    chapterTitle: string | undefined;
    progress: number;
    page: number | undefined;
    pages: number;
    pagesLeftInChapter: number;
    atEnd: boolean;
}

export interface ReaderMatch {
    locator: ReadingLocator;
    chapterTitle: string | undefined;
}

export interface ReaderOpened {
    language?: string;
    title: string;
    contents: ContentsEntry[];
    pages: number;
    fixed: boolean;
    rightToLeft: boolean;
    canReadAlong: boolean;
    arrival: Arrival;
}

export interface ReaderCoreEvents {
    moved?(position: ReaderPosition): void;
    savePlace?(place: ReadingLocator, progress: number): void;
    menuTapped?(): void;
    /** A turn, by button, tap or swipe, that had no page to go to. */
    bookEnd?(side: 'start' | 'end'): void;
    selected?(selection: ReaderSelection | undefined): void;
    spokenChosen?(part: SpokenPart): void;
    chapterFailed?(place: ReadingLocator): void;
    followChanged?(following: boolean): void;
    narrationReady?(audio: string): void;
    linkOpened?(address: string): void;
    keyPressed?(event: KeyboardEvent): void;
    pointerMoved?(): void;
}

interface ReaderCoreOptions {
    container: HTMLElement;
    book: ReadingBook;
    look: ReaderLook;
    place?: ReadingLocator;
    events: ReaderCoreEvents;
    createEngine: ReaderEngineFactory;
}

async function read<T>(address: string): Promise<T> {
    const response = await fetch(address);
    if (!response.ok) throw new Error(`The book could not be loaded (${response.status})`);
    return await response.json() as T;
}

async function readNarration(address: string): Promise<SpokenPart[]> {
    const response = await fetch(address);
    if (response.status === 404) return [];
    if (!response.ok) throw new Error(`The read-along times could not be loaded (${response.status})`);
    const chapters = await response.json() as NarratedChapter[];
    return chapters.reduce<SpokenPart[]>(
        (all, { href, items }) => all.concat(items.map(item => ({ href, ...item }))), []);
}

export async function loadReadingBook(baseUrl: string): Promise<ReadingBook> {
    const base = new URL(baseUrl, window.location.href).href;
    const narration = readNarration(`${base}narration.json`);
    narration.catch(() => undefined);
    const load = async (): Promise<ReadingBook> => {
        const [manifest, { positions }] = await Promise.all([
            read<ReadingBook['manifest']>(`${base}manifest.json`),
            read<{ positions: ReadingLocator[] }>(`${base}positions.json`),
        ]);
        const sound = manifest.links?.find(link => link.rel === 'narration-audio');
        return sound
            ? { base, manifest, positions, spoken: [], ownNarration: { audio: base + sound.href, parts: narration } }
            : { base, manifest, positions, spoken: await narration };
    };
    const book = await within(load(), LAST_TRY_MS);
    if (book === TOO_LONG) throw new Error('The book took too long to load');
    return book;
}

export class ReaderCore {
    readonly contents: ContentsEntry[];
    private readonly book: ReadingBook;
    private readonly events: ReaderCoreEvents;
    private readonly startEngine: () => ReaderEngine;
    private engine: ReaderEngine;
    private readonly startPlace: ReadingLocator | undefined;
    private look: ReaderLook;
    private unsaved: { place: ReadingLocator; progress: number } | undefined;
    private savedSpot = '';
    private openedAtEnd: ReadingLocator | undefined;
    private lastSave = 0;
    private saveTimer = 0;
    private moves = 0;
    private speaking = -1;
    private following = true;
    private turningToSpoken = false;
    private opening = false;
    private closed = false;

    constructor({ container, book, look, place, events, createEngine }: ReaderCoreOptions) {
        this.book = book;
        this.look = look;
        this.events = events;
        this.startPlace = place;
        this.contents = contentsOf(book);
        this.startEngine = () => createEngine(container, book, this.look, {
            moved: (locator, atEnd) => this.moved(locator, atEnd),
            tapped: tap => this.tapped(tap),
            dragged: () => this.leaveSpoken(),
            swiped: side => void this.turnTowards(side),
            swipedPastEnd: () => this.reached('end'),
            selected: selection => events.selected?.(selection && { ...selection, locator: this.named(selection.locator) }),
            linkOpened: address => events.linkOpened?.(address),
            chapterFailed: failed => { if (!this.opening) events.chapterFailed?.(failed); },
            keyPressed: event => events.keyPressed?.(event),
            pointerMoved: () => events.pointerMoved?.(),
        });
        this.engine = this.startEngine();
    }

    get rightToLeft(): boolean {
        return this.book.manifest.metadata.readingProgression === 'rtl';
    }

    async open(): Promise<ReaderOpened> {
        this.opening = true;
        const arrival = await this.arriveInTime();
        this.opening = false;
        void this.waitForNarration();
        return {
            title: this.book.manifest.metadata.title,
            language: [this.book.manifest.metadata.language].flat()[0],
            contents: this.contents,
            pages: this.book.positions.length,
            fixed: this.book.manifest.metadata.layout === 'fixed',
            rightToLeft: this.rightToLeft,
            canReadAlong: this.book.spoken.length > 0,
            arrival,
        };
    }

    private async waitForNarration(): Promise<void> {
        const narration = this.book.ownNarration;
        if (!narration) return;
        try {
            const spoken = await narration.parts;
            if (this.closed || spoken.length === 0) return;
            this.book.spoken = spoken;
            this.events.narrationReady?.(narration.audio);
        } catch (error) {
            console.warn("The book's own narration could not be loaded", error);
        }
    }

    next(): Promise<boolean> {
        return this.turn('next');
    }

    previous(): Promise<boolean> {
        return this.turn('previous');
    }

    turnTowards(side: 'left' | 'right'): Promise<boolean> {
        return (side === 'right') === this.rightToLeft ? this.previous() : this.next();
    }

    goTo(locator: ReadingLocator): Promise<Arrival> {
        this.leaveSpoken();
        return this.engine.goTo(locator);
    }

    goToEntry(entry: ContentsEntry): Promise<Arrival> {
        return this.goTo({ href: entry.href, type: '', locations: {} });
    }

    async goToProgress(progress: number): Promise<Arrival> {
        const place = placeAtProgress(this.book, progress);
        return place ? this.goTo(place) : 'missing';
    }

    async turnChapter(step: 1 | -1): Promise<Arrival> {
        const here = this.entryAt(this.engine.place());
        const from = here ? this.contents.indexOf(here) : -1;
        const inFile = (entry: ContentsEntry | undefined) => entry && entry.chapter === here?.chapter ? entry : undefined;
        const neighbour = inFile(this.contents[from + step]);
        if (here && neighbour) return this.goToEntry(neighbour);
        const chapter = this.chapterOf(this.engine.place()) + step;
        const last = this.contents.filter(entry => entry.chapter === chapter);
        if (step < 0 && last.length > 1) return this.goToEntry(last[last.length - 1]);
        const link = this.book.manifest.readingOrder[chapter];
        return link ? this.goTo({ href: link.href, type: link.type ?? '', locations: { progression: 0 } }) : 'missing';
    }

    async setLook(look: ReaderLook): Promise<void> {
        const recolor = look.colors.highlight !== this.look.colors.highlight;
        this.look = look;
        await this.engine.setLook(look);
        if (recolor) this.markSpoken();
    }

    goToStart(): Promise<Arrival> {
        return this.goToProgress(0);
    }

    async *search(words: string): AsyncGenerator<ReaderMatch> {
        if (!words.trim()) return;
        for (const [chapter, link] of this.book.manifest.readingOrder.entries()) {
            if (this.closed) return;
            const document = await this.engine.chapter(link.href);
            const manyHere = this.contents.filter(entry => entry.chapter === chapter).length > 1;
            for (const text of document ? findWords(document, words.trim()) : []) {
                const found = document && manyHere ? findQuote(document, text) : undefined;
                yield {
                    locator: { href: link.href, type: link.type ?? '', locations: {}, text },
                    chapterTitle: currentEntry(this.contents, chapter, entry => {
                        const fragment = fragmentOf(entry.href);
                        const heading = fragment && found ? document?.getElementById(decodeURIComponent(fragment)) : undefined;
                        return heading && found ? found.comparePoint(heading, 0) <= 0 : entry.at === 0;
                    })?.title,
                };
            }
        }
    }

    setMarks(marks: ReaderMark[]): Promise<string[]> {
        return this.engine.setMarks('marks', marks);
    }

    clearSelection(): void {
        this.engine.clearSelection();
    }

    async speakAt(seconds: number): Promise<void> {
        await this.speak(spokenAt(this.book.spoken, seconds));
    }

    stopSpeaking(): void {
        this.speaking = -1;
        void this.engine.setMarks(READ_ALONG, []);
    }

    async speakHere(savedSeconds?: number): Promise<SpokenPart | undefined> {
        const { spoken } = this.book;
        if (!spoken.length) return undefined;
        const saved = savedSeconds === undefined ? -1 : spokenAt(spoken, savedSeconds);
        this.speaking = saved >= 0 && this.engine.shows(spoken[saved].href, spoken[saved].fragment) ? saved : this.firstSpokenHere();
        this.markSpoken();
        await this.setFollowing(true);
        return spoken[this.speaking];
    }

    async setFollowing(following: boolean): Promise<void> {
        if (following !== this.following) {
            this.following = following;
            this.events.followChanged?.(following);
        }
        if (following) await this.showSpoken();
    }

    async moveSentence(step: 1 | -1): Promise<void> {
        const { spoken } = this.book;
        if (!spoken.length) return;
        const from = this.speaking >= 0 ? this.speaking + step : this.firstSpokenHere();
        const index = Math.max(0, Math.min(spoken.length - 1, from));
        await this.setFollowing(true);
        await this.speak(index);
        this.events.spokenChosen?.(spoken[index]);
    }

    savePlaceNow(): void {
        window.clearTimeout(this.saveTimer);
        this.saveTimer = 0;
        const next = this.unsaved;
        this.unsaved = undefined;
        if (!next) return;
        this.openedAtEnd = undefined;
        this.lastSave = Date.now();
        this.savedSpot = JSON.stringify(next.place);
        this.events.savePlace?.(next.place, next.progress);
    }

    async close(): Promise<void> {
        if (this.closed) return;
        this.closed = true;
        this.savePlaceNow();
        await this.engine.close();
    }

    private async arriveInTime(): Promise<Arrival> {
        let arrival = await within(this.engine.open(this.startPlace), FIRST_TRY_MS);
        if (arrival === TOO_LONG && !this.closed) {
            console.warn('The book took too long to open, so it is being opened again');
            await this.engine.close();
            if (!this.closed) {
                this.engine = this.startEngine();
                arrival = await within(this.engine.open(this.startPlace), LAST_TRY_MS);
            }
        }
        if (arrival === TOO_LONG) throw new Error('The book took too long to open');
        return arrival;
    }

    private async turn(direction: 'next' | 'previous'): Promise<boolean> {
        this.leaveSpoken();
        const turned = await this.engine[direction]();
        if (turned || this.closed) return turned;
        this.reached(direction === 'next' ? 'end' : 'start');
        return turned;
    }

    private reached(side: 'start' | 'end'): void {
        if (side === 'end' && this.openedAtEnd) {
            this.unsaved = { place: this.openedAtEnd, progress: 1 };
            this.savePlaceNow();
        }
        this.events.bookEnd?.(side);
    }

    private leaveSpoken(): void {
        if (this.speaking >= 0) void this.setFollowing(false);
    }

    private entryAt(place: ReadingLocator | undefined): ContentsEntry | undefined {
        const progression = place?.locations.progression ?? 0;
        return currentEntry(this.contents, this.chapterOf(place), entry => {
            const fragment = fragmentOf(entry.href);
            return (fragment ? this.engine.hasReached(decodeURIComponent(fragment)) : true) ?? (entry.at !== undefined && entry.at <= progression);
        });
    }

    private named(place: ReadingLocator): ReadingLocator {
        return { ...place, title: this.entryAt(place)?.title ?? place.title };
    }

    private chapterOf(place: ReadingLocator | undefined): number {
        return this.book.manifest.readingOrder.findIndex(link => link.href === withoutFragment(place?.href ?? ''));
    }

    private firstSpokenHere(): number {
        const { spoken } = this.book;
        const shown = spoken.findIndex(part => this.engine.shows(part.href, part.fragment));
        if (shown >= 0) return shown;
        const chapter = this.chapterOf(this.engine.place());
        return Math.max(0, spoken.findIndex(part => this.chapterOf({ href: part.href, type: '', locations: {} }) >= chapter));
    }

    private async speak(index: number): Promise<void> {
        if (index === this.speaking) return;
        this.speaking = index;
        this.markSpoken();
        if (this.following) await this.showSpoken();
    }

    private markSpoken(): void {
        const part = this.book.spoken[this.speaking];
        void this.engine.setMarks(READ_ALONG, part ? [{
            id: 'spoken',
            kind: 'highlight',
            color: this.look.colors.highlight,
            locator: { href: part.href, type: '', locations: { fragments: [part.fragment] } },
        }] : []);
    }

    private async showSpoken(): Promise<void> {
        if (this.turningToSpoken) return;
        this.turningToSpoken = true;
        try {
            let turnedTo = -1;
            while (this.following && !this.closed && this.speaking >= 0 && this.speaking !== turnedTo) {
                turnedTo = this.speaking;
                const { href, fragment } = this.book.spoken[turnedTo];
                if (!this.engine.shows(href, fragment)) await this.engine.goTo({ href, type: '', locations: { fragments: [fragment] } });
            }
        } finally {
            this.turningToSpoken = false;
        }
    }

    private moved(place: ReadingLocator, atEnd: boolean): void {
        if (this.closed || this.opening) return;
        const progress = atEnd ? 1 : place.locations.totalProgression ?? 0;
        const entry = this.entryAt(place);
        this.events.moved?.({
            place: this.named(place),
            contentsIndex: entry ? this.contents.indexOf(entry) : -1,
            chapterTitle: entry?.title,
            progress,
            page: place.locations.position,
            pages: this.book.positions.length,
            pagesLeftInChapter: pagesLeftInChapter(this.book, this.contents, place, entry),
            atEnd,
        });
        this.moves++;
        const spot = JSON.stringify(place);
        if (this.moves === 1) {
            this.savedSpot = spot;
            // Opening saves nothing, so a book opened on its last page is finished by turning past it.
            if (atEnd) this.openedAtEnd = place;
            return;
        }
        if (spot === this.savedSpot || !progress) {
            this.unsaved = undefined;
            return;
        }
        this.unsaved = { place, progress };
        const wait = this.lastSave + SAVE_EVERY_MS - Date.now();
        if (wait <= 0) this.savePlaceNow();
        else if (!this.saveTimer) this.saveTimer = window.setTimeout(() => this.savePlaceNow(), wait);
    }

    private tapped(tap: ReaderTap): void {
        if (this.look.layout === 'pages' && tap.x < EDGE) return void this.turnTowards('left');
        if (this.look.layout === 'pages' && tap.x > 1 - EDGE) return void this.turnTowards('right');
        const index = this.speaking >= 0
            ? this.book.spoken.findIndex(part => tap.elementIds.includes(part.fragment) && part.href === this.engine.place()?.href)
            : -1;
        if (index < 0) return void this.events.menuTapped?.();
        void this.setFollowing(true);
        void this.speak(index);
        this.events.spokenChosen?.(this.book.spoken[index]);
    }
}
