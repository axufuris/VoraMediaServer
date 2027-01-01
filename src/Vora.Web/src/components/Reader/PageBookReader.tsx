import { useCallback, useMemo, useRef, useState } from 'react';
import type { Annotation } from '../../api/Books/annotationService';
import { bookService, type BookDetails, type BookPages, type ReadingState } from '../../api/Books/bookService';
import { readingActivityService } from '../../api/Books/readingActivityService';
import { useDialog } from '../../dialogs';
import ComicReader from '../ComicReader/ComicReader';
import type { ComicReaderPage } from '../ComicReader/comicPages';
import { VIEWS, type ComicView } from '../ComicReader/comicReaderSettings';
import { usePageAddresses } from '../Comics/usePageAddresses';
import type { NextBook } from './BookReader';
import FinishedEbook from './FinishedEbook';
import { pageFor, pageOfPlace, placeOfPage } from './pagePlaces';
import { placedNotes } from './readerNotes';
import ReaderNotesPanel from './ReaderNotesPanel';
import { useReaderNotes } from './useReaderNotes';
import { useReadingPlace } from './useReadingPlace';

const VIEW_KEY = 'pdf_reader_view';
const LARGE_WIDTH = 1600;

interface PageBookReaderProps {
    book: BookDetails;
    opened: BookPages;
    startPage: number;
    serverId?: string;
    onClose: () => void;
    next?: NextBook;
}

const toReaderPages = ({ pages }: BookPages): ComicReaderPage[] => pages.map(page => ({
    index: page.index,
    address: page.largeUrl,
    thumbnailAddress: page.smallUrl,
    width: page.width,
    height: page.height,
    isDoublePage: page.isDoublePage,
    sharpAddress: page.zoomUrl === page.largeUrl ? undefined : page.zoomUrl,
    sharpFrom: page.isDoublePage ? LARGE_WIDTH * 2 : LARGE_WIDTH,
}));

function savedView(): ComicView {
    try {
        return VIEWS.find(view => view === localStorage.getItem(VIEW_KEY)) ?? 'single';
    } catch {
        return 'single';
    }
}

function rememberView(view: ComicView) {
    try {
        localStorage.setItem(VIEW_KEY, view);
    } catch { /* storage is full or blocked, so the choice lasts until the reader closes */ }
}

export default function PageBookReader({ book, opened, startPage, serverId, onClose, next }: PageBookReaderProps) {
    const dialog = useDialog();
    const reportPage = useCallback((page: number) => readingActivityService.report({ kind: 'page', message: 'The page could not be shown, also not with a new address.', itemId: book.id, position: `page ${page + 1}` }, serverId), [book.id, serverId]);
    const [shown, renewAddresses] = usePageAddresses(opened, useCallback(() => bookService.getPages(book.id, serverId), [book.id, serverId]), reportPage);
    const [start, setStart] = useState({ page: startPage, opening: 0 });
    const [view] = useState(savedView);
    const notes = useReaderNotes(book.id, book.title, serverId);
    const placed = useMemo(() => placedNotes(notes.items), [notes.items]);
    const pages = useMemo(() => toReaderPages(shown), [shown]);
    const contents = useMemo(() => shown.contents.map((entry, index) => ({ title: entry.title, href: '', depth: entry.depth, chapter: index, start: entry.pageIndex })), [shown]);
    const count = pages.length;

    const askToMove = useCallback(async (state: ReadingState) => {
        const page = pageFor(state.locator, state.progress, count);
        const goes = await dialog.confirm({
            title: 'Keep reading from there?',
            message: `You were on page ${page + 1} ${state.deviceName ? `on ${state.deviceName}` : 'on another device'}.`,
            confirmText: 'Go there',
            cancelText: 'Stay here',
        });
        if (goes) setStart(before => ({ page, opening: before.opening + 1 }));
        return goes;
    }, [count, dialog]);
    const savePlace = useReadingPlace({ bookId: book.id, serverId, opened: book.state, onMovedElsewhere: askToMove });
    const onProgress = (page: number) => {
        const place = placeOfPage(page, count);
        savePlace(JSON.stringify(place), place.locations.totalProgression ?? 0);
    };

    const bookmarkOn = (page: number): Annotation | undefined => notes.items.find(note => note.kind === 'Bookmark' && pageOfPlace(note.locator) === page);
    const changingBookmark = useRef(false);
    const toggleBookmark = async (page: number) => {
        if (changingBookmark.current) return;
        changingBookmark.current = true;
        const bookmark = bookmarkOn(page);
        if (bookmark) await notes.remove(bookmark);
        else await notes.add({ kind: 'Bookmark', locator: JSON.stringify(placeOfPage(page, count)) });
        changingBookmark.current = false;
    };
    const askForNote = async (title: string, before = ''): Promise<string | null> =>
        (await dialog.prompt({ title, message: 'About this page.', placeholder: 'Your note', defaultValue: before, multiline: true, confirmText: 'Save' }))?.trim() ?? null;
    const addNote = async (page: number) => {
        const note = await askForNote('Add a note');
        if (note) await notes.add({ kind: 'Note', locator: JSON.stringify(placeOfPage(page, count)), note });
    };
    const editNote = async (note: Annotation) => {
        const words = await askForNote(note.note ? 'Edit note' : 'Add a note', note.note ?? '');
        if (words !== null) await notes.update(note, { note: words || null });
    };

    return (
        <ComicReader
            key={start.opening}
            kind="book"
            title={book.title}
            pages={pages}
            startPage={start.page}
            onProgress={onProgress}
            onClose={onClose}
            onPageFailed={renewAddresses}
            ownView={view}
            onOwnView={rememberView}
            next={next}
            endingContent={next ? undefined : <FinishedEbook bookId={book.id} title={book.title} serverId={serverId} />}
            bookTools={{
                contents,
                isBookmarked: page => bookmarkOn(page) !== undefined,
                onBookmark: page => void toggleBookmark(page),
                notesPanel: (page, goTo, onDone) => (
                    <ReaderNotesPanel
                        notes={placed}
                        unplaced={[]}
                        contents={contents}
                        background="#000000"
                        canHighlight={false}
                        onPick={place => goTo(pageFor(JSON.stringify(place), place.locations.totalProgression ?? 0, count))}
                        onAddNote={() => void addNote(page)}
                        onSave={() => void notes.saveAsFile()}
                        onEdit={note => void editNote(note)}
                        onColor={(note, color) => void notes.update(note, { color })}
                        onRemove={note => void notes.remove(note)}
                        onClose={onDone}
                    />
                ),
            }}
        />
    );
}
