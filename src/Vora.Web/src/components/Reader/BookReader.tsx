import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type ReactNode } from 'react';
import { useFullscreen } from '../Player/Controls/useFullscreen';
import type { Annotation } from '../../api/Books/annotationService';
import { canLookUp, type DictionaryEntry } from '../../api/Books/dictionaryService';
import { canTranslate } from '../../api/Books/translationService';
import { useDialog } from '../../dialogs';
import { copyText } from '../../utils/copyText';
import { topModalCard } from '../../hooks/useModalEscape';
import { createReadiumEngine } from '../../reader/ReadiumEngine';
import { loadReadingBook, ReaderCore, type ReaderOpened, type ReaderPosition } from '../../reader/ReaderCore';
import { markColorOn, underlineColorOn, type MarkColor } from '../../reader/markColors';
import type { ReaderLook, ReaderMark, ReaderSelection, ReadingLocator } from '../../reader/readingTypes';
import { PauseIcon, PlayIcon } from '../Client/Primitives/ActionIcons';
import Button from '../Client/Primitives/Button';
import CloseButton from '../Client/Primitives/CloseButton';
import IconButton from '../Client/Primitives/IconButton';
import { BookmarkIcon, ContentsIcon, FullScreenIcon, HelpIcon, LeftIcon, LookIcon, NotesIcon, RecapIcon, RightIcon, SearchIcon } from './ReaderIcons';
import ReaderContentsPanel from './ReaderContentsPanel';
import ReaderDictionaryPanel from './ReaderDictionaryPanel';
import ReaderTranslatePanel from './ReaderTranslatePanel';
import type { TranslationControls } from './useBookTranslation';
import ReaderEnding from './ReaderEnding';
import ReaderLookPanel from './ReaderLookPanel';
import ReaderNotesPanel from './ReaderNotesPanel';
import { bookmarkAt, placedNotes, savedPlace } from './readerNotes';
import ReaderRecapPanel from './ReaderRecapPanel';
import ReaderSearchPanel from './ReaderSearchPanel';
import ReaderSelectionBar from './ReaderSelectionBar';
import ReaderTips from './ReaderTips';
import ReaderWebLink from './ReaderWebLink';
import { colorsFor, useReaderPreferences } from './readerPreferences';
import type { RecapControls } from './useBookRecap';
import type { ReaderNotes } from './useReaderNotes';

export interface ReadAlongPlayer {
    seconds: number;
    playing: boolean;
    started: boolean;
    savedSeconds?: number;
    finished?: boolean;
    onToggle: (from?: number) => void;
    onSeek: (seconds: number) => void;
}

export interface NextBook {
    title: string;
    onRead: () => void;
}

interface BookReaderProps {
    title: string;
    baseUrl: string;
    startLocator: string | null;
    onProgress: (locator: string, progress: number) => void;
    onClose: () => void;
    onRetry?: () => void;
    chapter?: string;
    canSearch?: boolean;
    readAlong?: ReadAlongPlayer;
    aloudOptions?: ReactNode;
    onAloudMissing?: () => void;
    onNarration?: (audio: string) => void;
    onProblem?: (kind: 'chapter' | 'reader', message: string, place?: string) => void;
    notes?: ReaderNotes;
    recap?: RecapControls;
    startReadingAlong?: boolean;
    abovePlayer?: boolean;
    onLookUp?: (word: string, language?: string) => Promise<DictionaryEntry>;
    translation?: TranslationControls;
    ending?: ReactNode;
    next?: NextBook;
}

type Panel = 'contents' | 'notes' | 'search' | 'look' | 'recap';

const HIDE_AFTER_MS = 3000;
const NOTICE_MS = 6000;
const NOTE_PREVIEW = 200;
const CHANGED_FILE = "This book's file has changed, so this is the closest place we could find.";

export default function BookReader({ title, baseUrl, startLocator, onProgress, onClose, onRetry, chapter, canSearch = false, readAlong, aloudOptions, onAloudMissing, onNarration, onProblem, notes, recap, onLookUp, translation, startReadingAlong = false, abovePlayer = false, ending, next }: BookReaderProps) {
    const rootRef = useRef<HTMLDivElement>(null);
    const pageRef = useRef<HTMLDivElement>(null);
    const coreRef = useRef<ReaderCore | null>(null);
    const placeRef = useRef(savedPlace(startLocator));
    const hideTimer = useRef(0);
    const [preferences, changePreferences] = useReaderPreferences();
    const [opened, setOpened] = useState<ReaderOpened | null>(null);
    const [position, setPosition] = useState<ReaderPosition | null>(null);
    const [failure, setFailure] = useState<'book' | 'page' | null>(null);
    const [attempt, setAttempt] = useState(0);
    const [panel, setPanel] = useState<Panel | null>(null);
    const [tips, setTips] = useState(false);
    const [webLink, setWebLink] = useState<string | null>(null);
    const [ended, setEnded] = useState(false);
    const [barsShown, setBarsShown] = useState(true);
    const [following, setFollowing] = useState(true);
    const [narrated, setNarrated] = useState(false);
    const [notice, setNotice] = useState<string | null>(null);
    const [selection, setSelection] = useState<ReaderSelection | undefined>();
    const [lookedUp, setLookedUp] = useState<string | null>(null);
    const [translated, setTranslated] = useState<string | null>(null);
    const [found, setFound] = useState<ReadingLocator | null>(null);
    const [unplaced, setUnplaced] = useState<string[]>([]);
    const dialog = useDialog();
    const [dragged, setDragged] = useState<number | null>(null);
    const toggleFullscreen = useFullscreen(rootRef);

    const busy = panel !== null || lookedUp !== null || translated !== null || tips || webLink !== null || failure !== null || !opened;
    // Hiding a slider while it is dragged would leave it stuck where it was.
    const barsVisible = barsShown || busy || dragged !== null;
    const canReadAlong = opened?.canReadAlong || narrated;

    const showBars = useCallback(() => {
        setBarsShown(true);
        window.clearTimeout(hideTimer.current);
        hideTimer.current = window.setTimeout(() => {
            if (!rootRef.current?.querySelector('[data-reader-bar]:focus-within')) setBarsShown(false);
        }, HIDE_AFTER_MS);
    }, []);
    const toggleBars = useCallback(() => {
        window.clearTimeout(hideTimer.current);
        setBarsShown(shown => !shown);
    }, []);
    useEffect(() => () => window.clearTimeout(hideTimer.current), []);

    const releaseSlider = async () => {
        if (dragged === null) return;
        showBars();
        await coreRef.current?.goToProgress(dragged);
        setDragged(now => (now === dragged ? null : now));
    };

    const items = notes?.items;
    const placed = useMemo(() => placedNotes(items ?? []), [items]);
    const pageBookmark = bookmarkAt(placed, position?.place);
    const changingBookmark = useRef(false);
    const toggleBookmark = async () => {
        if (!notes || !position || changingBookmark.current) return;
        changingBookmark.current = true;
        if (pageBookmark) await notes.remove(pageBookmark);
        else await notes.add({ kind: 'Bookmark', locator: JSON.stringify(position.place) });
        changingBookmark.current = false;
    };

    const toggleReadAlong = async () => {
        if (!readAlong || !canReadAlong) return;
        if (readAlong.playing || (readAlong.started && following)) {
            readAlong.onToggle();
            return;
        }
        const part = await coreRef.current?.speakHere(readAlong.savedSeconds);
        if (part) readAlong.onToggle(part.begin);
    };

    const onKey = (event: KeyboardEvent) => {
        const core = coreRef.current;
        const inFrame = (event.view ?? window) !== window;
        if (!inFrame && topModalCard()) return;
        const onControl = !inFrame && event.target instanceof HTMLElement && event.target.closest('input, button') !== null;
        const key = event.key.toLowerCase();
        const act = (work: () => void) => {
            event.preventDefault();
            event.stopPropagation();
            work();
        };
        if ((event.ctrlKey || event.metaKey) && key === 'f') return canSearch ? act(() => setPanel('search')) : undefined;
        if (event.ctrlKey || event.metaKey || event.altKey) return;
        if (ended && ending) {
            if (['escape', 'arrowleft', 'arrowright', 'pageup'].includes(key)) act(() => setEnded(false));
            return;
        }
        if (key === 'escape') return act(() => (selection ? coreRef.current?.clearSelection() : onClose()));
        if (onControl && ['arrowleft', 'arrowright', ' ', 'enter'].includes(key) && event.target instanceof HTMLInputElement) return;
        if (onControl && [' ', 'enter'].includes(key)) return;
        const turn = (work: () => Promise<boolean> | undefined) => act(() => {
            setBarsShown(false);
            void work();
        });
        if (key === ' ' && event.shiftKey && readAlong) return act(() => void toggleReadAlong());
        if (key === 'arrowleft') turn(() => core?.turnTowards('left'));
        else if (key === 'arrowright') turn(() => core?.turnTowards('right'));
        else if (key === 'pagedown' || (key === ' ' && !event.shiftKey)) turn(() => core?.next());
        else if (key === 'pageup' || key === ' ') turn(() => core?.previous());
        else if (key === 'b' && notes) act(() => void toggleBookmark());
        else if (key === 'f') act(() => void toggleFullscreen());
    };

    const handlers = useRef({ onKey, onProgress, onNarration, onProblem, readAlong, preferences, toggleReadAlong });
    useLayoutEffect(() => {
        handlers.current = { onKey, onProgress, onNarration, onProblem, readAlong, preferences, toggleReadAlong };
    });

    const lookFor = useCallback((): ReaderLook => {
        const { theme, ...rest } = handlers.current.preferences;
        return { ...rest, colors: colorsFor(theme, rootRef.current ?? document.body) };
    }, []);

    useEffect(() => {
        const container = pageRef.current;
        if (!container) return;
        let gone = false;
        let core: ReaderCore | undefined;
        const start = async () => {
            const book = await loadReadingBook(baseUrl);
            if (gone) return;
            core = new ReaderCore({
                container, book, place: placeRef.current, look: lookFor(), createEngine: createReadiumEngine,
                events: {
                    moved: at => {
                        placeRef.current = at.place;
                        setPosition(at);
                        setDragged(null);
                    },
                    savePlace: (at, progress) => handlers.current.onProgress(JSON.stringify(at), progress),
                    menuTapped: toggleBars,
                    selected: setSelection,
                    spokenChosen: part => handlers.current.readAlong?.onSeek(part.begin),
                    followChanged: setFollowing,
                    narrationReady: audio => {
                        setNarrated(true);
                        handlers.current.onNarration?.(audio);
                    },
                    chapterFailed: failed => {
                        placeRef.current = failed;
                        setFailure('page');
                        handlers.current.onProblem?.('chapter', 'The chapter could not be shown.', JSON.stringify(failed));
                    },
                    linkOpened: setWebLink,
                    keyPressed: event => handlers.current.onKey(event),
                    pointerMoved: showBars,
                    bookEnd: side => { if (side === 'end') setEnded(true); },
                },
            });
            coreRef.current = core;
            const result = await core.open();
            if (gone) return;
            setOpened(result);
            if (result.arrival === 'near') setNotice(CHANGED_FILE);
            if (!handlers.current.preferences.tipsSeen) setTips(true);
            showBars();
        };
        start().catch((error: Error) => {
            if (gone) return;
            console.error('The book could not be opened', error);
            setFailure('book');
            handlers.current.onProblem?.('reader', error.message, placeRef.current ? JSON.stringify(placeRef.current) : undefined);
        });
        const save = () => { if (document.hidden) coreRef.current?.savePlaceNow(); };
        document.addEventListener('visibilitychange', save);
        return () => {
            gone = true;
            document.removeEventListener('visibilitychange', save);
            coreRef.current = null;
            void core?.close();
        };
    }, [attempt, baseUrl, lookFor, showBars, toggleBars]);

    useEffect(() => {
        const onKeyDown = (event: KeyboardEvent) => handlers.current.onKey(event);
        window.addEventListener('keydown', onKeyDown, true);
        return () => window.removeEventListener('keydown', onKeyDown, true);
    }, []);

    const lookKey = JSON.stringify({ ...preferences, tipsSeen: true });
    useEffect(() => {
        void coreRef.current?.setLook(lookFor());
    }, [lookKey, lookFor]);

    const shownChapter = useRef(chapter);
    useEffect(() => {
        if (!opened || !chapter || chapter === shownChapter.current) return;
        shownChapter.current = chapter;
        void coreRef.current?.goTo({ href: chapter, type: '', locations: {} });
    }, [chapter, opened]);

    const spokenSeconds = readAlong?.playing ? readAlong.seconds : undefined;
    useEffect(() => {
        if (spokenSeconds !== undefined && opened) void coreRef.current?.speakAt(spokenSeconds);
    }, [spokenSeconds, opened]);

    const readToTheEnd = readAlong?.finished === true;
    const atEnd = useRef(false);
    useEffect(() => { atEnd.current = position?.atEnd === true; }, [position]);
    useEffect(() => {
        if (!readToTheEnd) return;
        coreRef.current?.stopSpeaking();
        if (atEnd.current) void coreRef.current?.next();
    }, [readToTheEnd]);

    const startedAlong = useRef(false);
    useEffect(() => {
        if (!startReadingAlong || !opened || startedAlong.current) return;
        startedAlong.current = true;
        if (!handlers.current.readAlong?.playing) void handlers.current.toggleReadAlong();
    }, [opened, startReadingAlong]);

    useEffect(() => {
        if (!notice) return;
        const timer = window.setTimeout(() => setNotice(null), NOTICE_MS);
        return () => window.clearTimeout(timer);
    }, [notice]);

    const retry = () => {
        setFailure(null);
        setOpened(null);
        setSelection(undefined);
        setAttempt(count => count + 1);
        onRetry?.();
    };
    const language = opened?.language;
    const lookUp = useCallback((word: string) => onLookUp ? onLookUp(word, language) : Promise.reject(new Error('There is no dictionary')), [language, onLookUp]);
    const closePanel = () => setPanel(null);
    const openRecap = () => {
        coreRef.current?.savePlaceNow();
        setPanel('recap');
    };
    const travel = (work: (core: ReaderCore) => Promise<string>) => {
        closePanel();
        if (coreRef.current) void work(coreRef.current);
    };

    const [colors, setColors] = useState<CSSProperties>({});
    useLayoutEffect(() => {
        const { background, text } = colorsFor(preferences.theme, rootRef.current ?? document.body);
        // eslint-disable-next-line react-hooks/set-state-in-effect
        setColors({ '--vora-reader-background': background, '--vora-reader-text': text } as CSSProperties);
    }, [preferences.theme]);

    const background = String(colors['--vora-reader-background' as keyof CSSProperties] ?? '#ffffff');

    useEffect(() => {
        const core = coreRef.current;
        if (!core || !opened) return;
        let current = true;
        const marks: ReaderMark[] = placed
            .filter(({ note }) => note.quotedText)
            .map(({ note, place }) => {
                const color = note.color ?? 'Yellow';
                return note.kind === 'Note'
                    ? { id: note.id, kind: 'underline', color: underlineColorOn(color, background), locator: place }
                    : { id: note.id, kind: 'highlight', color: markColorOn(color, background), locator: place };
            });
        if (found) marks.push({ id: 'found', kind: 'highlight', color: lookFor().colors.highlight, locator: found });
        core.setMarks(marks)
            .then(missing => { if (current) setUnplaced(missing); })
            .catch((error: Error) => console.error('The highlights could not be drawn', error));
        return () => { current = false; };
    }, [background, found, lookFor, opened, placed]);

    const highlight = async (chosen: ReaderSelection, color: MarkColor) => {
        if (await notes?.add({ kind: 'Highlight', locator: JSON.stringify(chosen.locator), quotedText: chosen.text, color })) coreRef.current?.clearSelection();
    };
    const askForNote = async (title: string, message: string, before = ''): Promise<string | null> => {
        const words = await dialog.prompt({ title, message, placeholder: 'Your note', defaultValue: before, multiline: true, confirmText: 'Save' });
        return words === null ? null : words.trim();
    };
    const addNote = async (chosen?: ReaderSelection) => {
        const place = chosen?.locator ?? position?.place;
        if (!place) return;
        const words = await askForNote('Add a note', chosen ? chosen.text.slice(0, NOTE_PREVIEW) : 'About this page.');
        if (!words) return;
        if (await notes?.add({ kind: 'Note', locator: JSON.stringify(place), quotedText: chosen?.text ?? null, note: words, color: chosen ? 'Yellow' : null })) coreRef.current?.clearSelection();
    };
    const editNote = async (note: Annotation) => {
        const words = await askForNote(note.note ? 'Edit note' : 'Add a note', note.quotedText?.slice(0, NOTE_PREVIEW) ?? '', note.note ?? '');
        if (words !== null) await notes?.update(note, { note: words || null });
    };
    const copy = async (chosen: ReaderSelection) => {
        setNotice(await copyText(chosen.text) ? 'Copied.' : "Couldn't copy the text.");
        coreRef.current?.clearSelection();
    };

    const showsNext = next !== undefined && opened !== null && position?.atEnd === true && !notice;
    const progress = dragged ?? position?.progress ?? 0;
    const percent = `${Math.round(progress * 100)}%`;
    const left = position && !opened?.fixed && position.pagesLeftInChapter > 0 ? `${position.pagesLeftInChapter} min left in chapter` : '';
    const where = position?.page ? `Page ${position.page} of ${position.pages}` : '';
    const bar = 'absolute inset-x-0 z-10 flex items-center gap-2 max-md:gap-0.5 border-[var(--vora-border-subtle)] bg-[var(--vora-bg-raised)] px-4 text-[var(--vora-text-primary)] transition-opacity duration-200 motion-reduce:transition-none max-md:px-2';

    return (
        <div
            ref={rootRef}
            data-vora-client=""
            className={`fixed inset-x-0 top-0 z-[200] overflow-hidden ${abovePlayer ? 'bottom-24' : 'bottom-0'}`}
            style={colors}
            onPointerMove={event => { if (event.pointerType === 'mouse') showBars(); }}
        >
            <div className="absolute inset-0 bg-[var(--vora-reader-background)]" />
            <div ref={pageRef} className="absolute inset-x-0 bottom-16 top-14 select-none px-6 max-md:px-1" />

            <p aria-hidden="true" className="pointer-events-none absolute inset-x-0 bottom-0 flex h-12 items-center justify-between px-6 text-xs text-[var(--vora-reader-text)] opacity-70">
                <span>{where}</span><span>{left}</span><span>{opened ? percent : ''}</span>
            </p>

            <header data-reader-bar="" inert={!barsVisible} className={`${bar} top-0 h-14 border-b ${barsVisible ? '' : 'pointer-events-none opacity-0'}`}>
                <CloseButton type="button" aria-label="Close book" onClick={onClose} />
                <div className="min-w-0 flex-1">
                    <p className="truncate text-sm font-semibold">{title}</p>
                    <p className="truncate text-xs text-[var(--vora-text-muted)]">{position?.chapterTitle}</p>
                </div>
                {readAlong && canReadAlong && (
                    <Button type="button" variant="primary" size="sm" aria-label={readAlong.playing ? 'Pause' : 'Read along'} onClick={() => void toggleReadAlong()}>
                        {readAlong.playing ? <PauseIcon size={14} /> : <PlayIcon size={14} />}<span className="max-md:hidden">{readAlong.playing ? 'Pause' : 'Read along'}</span>
                    </Button>
                )}
                {!readAlong && onAloudMissing && <Button type="button" size="sm" aria-label="Read along" onClick={onAloudMissing}><PlayIcon size={14} /><span className="max-md:hidden">Read along</span></Button>}
                <IconButton type="button" className="h-10 w-10" aria-label="Contents" title="Contents" disabled={!opened} onClick={() => setPanel('contents')}><ContentsIcon /></IconButton>
                {notes && (
                    <IconButton type="button" className="h-10 w-10" aria-label={pageBookmark ? 'Remove the bookmark from this page' : 'Bookmark this page'} title={pageBookmark ? 'Remove the bookmark from this page' : 'Bookmark this page'} aria-pressed={pageBookmark !== undefined} disabled={!position} onClick={() => void toggleBookmark()}><BookmarkIcon filled={pageBookmark !== undefined} /></IconButton>
                )}
                {notes && <IconButton type="button" className="h-10 w-10" aria-label="Notes and bookmarks" title="Notes and bookmarks" disabled={!opened} onClick={() => setPanel('notes')}><NotesIcon /></IconButton>}
                {recap && <IconButton type="button" className="h-10 w-10" aria-label="Recap" title="Recap" disabled={!opened} onClick={openRecap}><RecapIcon /></IconButton>}
                {canSearch && <IconButton type="button" className="h-10 w-10" aria-label="Search this book" title="Search this book" disabled={!opened} onClick={() => setPanel('search')}><SearchIcon /></IconButton>}
                <IconButton type="button" className="h-10 w-10" aria-label="Text and pages" title="Text and pages" disabled={!opened} onClick={() => setPanel('look')}><LookIcon /></IconButton>
                <IconButton type="button" className="h-10 w-10 max-md:hidden" aria-label="Full screen" title="Full screen" onClick={() => void toggleFullscreen()}><FullScreenIcon /></IconButton>
                <IconButton type="button" className="h-10 w-10 max-md:hidden" aria-label="Reading tips" title="Reading tips" onClick={() => setTips(true)}><HelpIcon /></IconButton>
            </header>

            <footer data-reader-bar="" inert={!barsVisible} className={`${bar} bottom-0 h-16 border-t ${barsVisible ? '' : 'pointer-events-none opacity-0'}`}>
                <IconButton type="button" className="h-10 w-10" aria-label={opened?.rightToLeft ? 'Next page' : 'Previous page'} disabled={!opened} onClick={() => void coreRef.current?.turnTowards('left')}><LeftIcon /></IconButton>
                <div className="flex min-w-0 flex-1 flex-col gap-1">
                    <div className="relative flex items-center" dir={opened?.rightToLeft ? 'rtl' : 'ltr'}>
                        <input
                            type="range"
                            min={0}
                            max={1000}
                            step={1}
                            value={Math.round(progress * 1000)}
                            aria-label="Place in the book"
                            aria-valuetext={[percent, where, position?.chapterTitle].filter(Boolean).join(', ')}
                            disabled={!opened}
                            onChange={event => setDragged(Number(event.target.value) / 1000)}
                            onPointerUp={() => void releaseSlider()}
                            onPointerCancel={() => void releaseSlider()}
                            onKeyUp={() => void releaseSlider()}
                            className="h-1.5 w-full cursor-pointer accent-[var(--vora-accent-500)]"
                        />
                        {opened?.contents.filter(entry => entry.depth === 0 && entry.start > 0).map((entry, index) => (
                            <span key={index} aria-hidden="true" style={{ insetInlineStart: `${entry.start * 100}%` }} className="pointer-events-none absolute top-full mt-0.5 h-1 w-px bg-[var(--vora-text-muted)]" />
                        ))}
                    </div>
                    <p className="flex justify-between gap-3 text-xs text-[var(--vora-text-muted)]"><span>{where}</span><span className="truncate">{left}</span><span>{percent}</span></p>
                </div>
                <IconButton type="button" className="h-10 w-10" aria-label={opened?.rightToLeft ? 'Previous page' : 'Next page'} disabled={!opened} onClick={() => void coreRef.current?.turnTowards('right')}><RightIcon /></IconButton>
            </footer>

            {readAlong && canReadAlong && !following && !showsNext && (
                <Button type="button" variant="primary" size="sm" className="absolute bottom-20 left-1/2 z-10 -translate-x-1/2" onClick={() => void coreRef.current?.setFollowing(true)}>Follow</Button>
            )}
            {next && showsNext && (
                <Button type="button" variant="primary" size="sm" title={`Next in the playlist: ${next.title}`} className="absolute bottom-20 left-1/2 z-10 max-w-[calc(100%-2rem)] -translate-x-1/2" onClick={next.onRead}>
                    <span className="truncate">Next: {next.title}</span>
                </Button>
            )}
            {notice && (
                <p role="status" className="vora-panel absolute bottom-20 left-1/2 z-10 w-max max-w-[calc(100%-2rem)] -translate-x-1/2 rounded-[var(--vora-shape-dialog)] px-4 py-2 text-sm text-[var(--vora-text-primary)]">{notice}</p>
            )}
            {failure && (
                <div role="alert" className="absolute inset-0 z-[5] flex flex-col items-center justify-center gap-4 bg-[var(--vora-reader-background)] p-6 text-center text-[var(--vora-reader-text)]">
                    <p>{failure === 'page' ? "Couldn't load this page." : "Couldn't open this book."}</p>
                    <Button type="button" variant="primary" onClick={retry}>Retry</Button>
                </div>
            )}
            {!opened && !failure && <p role="status" className="absolute inset-0 flex items-center justify-center text-sm text-[var(--vora-reader-text)]">Opening the book…</p>}

            {ended && ending && (
                <ReaderEnding onBack={() => setEnded(false)} onClose={onClose}>{ending}</ReaderEnding>
            )}

            {panel === 'contents' && opened && (
                <ReaderContentsPanel contents={opened.contents} current={position?.contentsIndex ?? -1} onPick={entry => travel(core => core.goToEntry(entry))} onStart={() => travel(core => core.goToStart())} onClose={closePanel} />
            )}
            {panel === 'notes' && opened && notes && (
                <ReaderNotesPanel
                    notes={placed}
                    unplaced={unplaced}
                    contents={opened.contents}
                    background={background}
                    onPick={place => travel(core => core.goTo(place))}
                    onAddNote={() => void addNote()}
                    onSave={() => void notes.saveAsFile()}
                    onEdit={note => void editNote(note)}
                    onColor={(note, color) => void notes.update(note, { color })}
                    onRemove={note => void notes.remove(note)}
                    onClose={closePanel}
                />
            )}
            {panel === 'search' && opened && (
                <ReaderSearchPanel
                    search={words => coreRef.current?.search(words) ?? noMatches()}
                    onPick={match => travel(async core => {
                        const arrival = await core.goTo(match.locator);
                        setFound(match.locator);
                        return arrival;
                    })}
                    onClose={closePanel}
                />
            )}
            {panel === 'look' && opened && <ReaderLookPanel preferences={preferences} onChange={changePreferences} fixed={opened.fixed} onClose={closePanel}>{canReadAlong && aloudOptions}</ReaderLookPanel>}
            {panel === 'recap' && recap && <ReaderRecapPanel controls={recap} onClose={closePanel} />}
            {lookedUp && <ReaderDictionaryPanel word={lookedUp} lookUp={lookUp} onClose={() => setLookedUp(null)} />}
            {translated && translation && <ReaderTranslatePanel text={translated} bookLanguage={language} controls={translation} onClose={() => setTranslated(null)} />}
            {selection && notes && !panel && !lookedUp && !translated && !tips && (
                <ReaderSelectionBar selection={selection} background={background} onHighlight={color => void highlight(selection, color)} onLookUp={onLookUp && canLookUp(selection.text) ? () => setLookedUp(selection.text.trim()) : undefined} onTranslate={translation && canTranslate(selection.text, translation.options.longestText) ? () => setTranslated(selection.text.trim()) : undefined} onNote={() => void addNote(selection)} onCopy={() => void copy(selection)} />
            )}
            {tips && <ReaderTips canReadAlong={opened?.canReadAlong === true && readAlong !== undefined} canSearch={canSearch} canMark={notes !== undefined} onClose={() => { changePreferences({ tipsSeen: true }); setTips(false); }} />}
            {webLink && <ReaderWebLink address={webLink} onClose={() => setWebLink(null)} />}
        </div>
    );
}

async function* noMatches(): AsyncGenerator<never> { /* the book is not open yet */ }
