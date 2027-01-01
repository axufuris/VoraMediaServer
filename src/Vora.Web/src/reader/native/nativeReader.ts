import './oldBrowsers';
import { READER_FORMAT, loadReadingBook, ReaderCore, type ReaderMatch, type ReaderOpened, type ReaderPosition } from '../ReaderCore';
import { createReadiumEngine } from '../ReadiumEngine';
import { DEFAULT_THEME, READER_THEMES, type ReaderThemeId } from '../readerThemes';
import type { Arrival, ReaderColors, ReaderLook, ReaderMark, ReaderSelection, ReadingLocator, SpokenPart } from '../readingTypes';

export interface NativeLook extends Partial<Omit<ReaderLook, 'colors'>> {
    theme?: ReaderThemeId;
    colors?: ReaderColors;
}

export interface NativeOpen {
    baseUrl: string;
    look?: NativeLook;
    place?: ReadingLocator;
}

export type NativeMessage =
    | { type: 'ready'; format: number; themes: typeof READER_THEMES }
    | ({ type: 'opened' } & ReaderOpened)
    | ({ type: 'moved' } & ReaderPosition)
    | { type: 'savePlace'; place: ReadingLocator; progress: number }
    | { type: 'matches'; search: number; matches: ReaderMatch[]; done: boolean }
    | { type: 'arrived'; arrival: Arrival }
    | { type: 'menuTapped' }
    | ({ type: 'selected' } & ReaderSelection)
    | { type: 'selectionCleared' }
    | ({ type: 'spokenChosen' } & SpokenPart)
    | { type: 'chapterFailed'; place: ReadingLocator }
    | { type: 'followChanged'; following: boolean }
    | { type: 'narrationReady'; audio: string }
    | { type: 'linkOpened'; address: string }
    | { type: 'marksMissing'; ids: string[] }
    | { type: 'bookEnd'; side: 'start' | 'end' }
    | { type: 'failed'; message: string };

interface VoraReaderCommands {
    open(options: NativeOpen): void;
    next(): void;
    previous(): void;
    turnTowards(side: 'left' | 'right'): void;
    turnChapter(step: 1 | -1): void;
    goTo(locator: ReadingLocator): void;
    goToProgress(progress: number): void;
    goToStart(): void;
    search(words: string): void;
    setLook(look: NativeLook): void;
    setMarks(marks: ReaderMark[]): void;
    clearSelection(): void;
    speakAt(seconds: number): void;
    speakHere(savedSeconds?: number): void;
    stopSpeaking(): void;
    setFollowing(following: boolean): void;
    moveSentence(step: 1 | -1): void;
    savePlaceNow(): void;
    close(): void;
}

declare global {
    interface Window {
        VoraReader: VoraReaderCommands;
        VoraReaderHost?: { postMessage(message: string): void };
        webkit?: { messageHandlers?: { voraReader?: { postMessage(message: string): void } } };
    }
}

const FIRST_LOOK: ReaderLook = {
    font: 'literata', textScale: 1, bold: false, lineHeight: null, wordSpacing: null, margins: 'normal',
    justify: null, hyphens: null, layout: 'pages', spreads: true, colors: READER_THEMES[DEFAULT_THEME],
};

const MATCHES_AT_ONCE = 20;

let core: ReaderCore | undefined;
let look = FIRST_LOOK;
let opening = 0;
let searching = 0;

function tell(message: NativeMessage): void {
    const text = JSON.stringify(message);
    window.VoraReaderHost?.postMessage(text);
    window.webkit?.messageHandlers?.voraReader?.postMessage(text);
}

function attempt(work: () => Promise<void> | void): void {
    Promise.resolve().then(work).catch((error: Error) => tell({ type: 'failed', message: error.message }));
}

function withCore(work: (reader: ReaderCore) => Promise<void> | void): void {
    attempt(() => core && work(core));
}

function changeLook(change: NativeLook): ReaderLook {
    const { theme, colors, ...rest } = change;
    look = { ...look, ...rest, colors: colors ?? (theme ? READER_THEMES[theme] : look.colors) };
    document.documentElement.style.background = look.colors.background;
    return look;
}

async function open({ baseUrl, look: wanted, place }: NativeOpen): Promise<void> {
    const turn = ++opening;
    const before = core;
    core = undefined;
    await before?.close();
    const book = await loadReadingBook(baseUrl);
    const container = document.getElementById('book');
    if (turn !== opening || !container) return;
    const reader = new ReaderCore({
        container, book, place, look: changeLook(wanted ?? {}), createEngine: createReadiumEngine,
        events: {
            moved: position => tell({ type: 'moved', ...position }),
            savePlace: (saved, progress) => tell({ type: 'savePlace', place: saved, progress }),
            menuTapped: () => tell({ type: 'menuTapped' }),
            selected: selection => tell(selection ? { type: 'selected', ...selection } : { type: 'selectionCleared' }),
            spokenChosen: part => tell({ type: 'spokenChosen', ...part }),
            chapterFailed: failed => tell({ type: 'chapterFailed', place: failed }),
            followChanged: following => tell({ type: 'followChanged', following }),
            narrationReady: audio => tell({ type: 'narrationReady', audio }),
            linkOpened: address => tell({ type: 'linkOpened', address }),
        },
    });
    core = reader;
    try {
        tell({ type: 'opened', ...await reader.open() });
    } catch (error) {
        if (turn === opening) throw error;
    }
}

async function search(reader: ReaderCore, words: string): Promise<void> {
    const turn = ++searching;
    let matches: ReaderMatch[] = [];
    for await (const match of reader.search(words)) {
        if (turn !== searching) return;
        matches.push(match);
        if (matches.length < MATCHES_AT_ONCE) continue;
        tell({ type: 'matches', search: turn, matches, done: false });
        matches = [];
    }
    if (turn === searching) tell({ type: 'matches', search: turn, matches, done: true });
}

window.VoraReader = {
    open: options => attempt(() => open(options)),
    next: () => withCore(async reader => { if (!await reader.next()) tell({ type: 'bookEnd', side: 'end' }); }),
    previous: () => withCore(async reader => { if (!await reader.previous()) tell({ type: 'bookEnd', side: 'start' }); }),
    turnTowards: side => withCore(async reader => { await reader.turnTowards(side); }),
    turnChapter: step => withCore(async reader => tell({ type: 'arrived', arrival: await reader.turnChapter(step) })),
    goTo: locator => withCore(async reader => tell({ type: 'arrived', arrival: await reader.goTo(locator) })),
    goToProgress: progress => withCore(async reader => tell({ type: 'arrived', arrival: await reader.goToProgress(progress) })),
    goToStart: () => withCore(async reader => tell({ type: 'arrived', arrival: await reader.goToStart() })),
    search: words => withCore(reader => search(reader, words)),
    setLook: change => {
        const next = changeLook(change);
        withCore(reader => reader.setLook(next));
    },
    setMarks: marks => withCore(async reader => tell({ type: 'marksMissing', ids: await reader.setMarks(marks) })),
    clearSelection: () => withCore(reader => reader.clearSelection()),
    speakAt: seconds => withCore(reader => reader.speakAt(seconds)),
    speakHere: savedSeconds => withCore(async reader => {
        const part = await reader.speakHere(savedSeconds);
        if (part) tell({ type: 'spokenChosen', ...part });
    }),
    stopSpeaking: () => withCore(reader => reader.stopSpeaking()),
    setFollowing: following => withCore(reader => reader.setFollowing(following)),
    moveSentence: step => withCore(reader => reader.moveSentence(step)),
    savePlaceNow: () => withCore(reader => reader.savePlaceNow()),
    close: () => {
        opening++;
        const reader = core;
        core = undefined;
        attempt(() => reader?.close());
    },
};

document.addEventListener('visibilitychange', () => { if (document.hidden) core?.savePlaceNow(); });
tell({ type: 'ready', format: READER_FORMAT, themes: READER_THEMES });
