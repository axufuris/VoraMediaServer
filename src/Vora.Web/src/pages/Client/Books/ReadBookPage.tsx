import { useCallback, useEffect, useRef, useState } from 'react';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import { dictionaryService } from '../../../api/Books/dictionaryService';
import { bookService, type BookDetails, type BookPages, type ReadingState } from '../../../api/Books/bookService';
import { readingActivityService } from '../../../api/Books/readingActivityService';
import FinishedEbook from '../../../components/Reader/FinishedEbook';
import Button from '../../../components/Client/Primitives/Button';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import BookReader, { type NextBook } from '../../../components/Reader/BookReader';
import AloudOptions from '../../../components/Reader/AloudOptions';
import { useAloudSettings } from '../../../components/Reader/aloudSettings';
import PageBookReader from '../../../components/Reader/PageBookReader';
import { pageFor } from '../../../components/Reader/pagePlaces';
import { useOwnNarration } from '../../../components/Reader/useOwnNarration';
import { useBookRecap } from '../../../components/Reader/useBookRecap';
import { useBookTranslation } from '../../../components/Reader/useBookTranslation';
import { useReaderNotes } from '../../../components/Reader/useReaderNotes';
import { useReadingPlace } from '../../../components/Reader/useReadingPlace';
import { spokenLanguage, useVoiceNarration } from '../../../components/Reader/useVoiceNarration';
import { useAloudHint } from '../../../components/Voices/useAloudHint';
import { profileSpeed } from '../../../components/Voices/aloudSpeed';
import { useVoraVoices } from '../../../components/Voices/useVoraVoices';
import { usePlayer } from '../../../contexts/usePlayer';
import { narrationOf, placeElsewhere, placeQuestion } from '../../../components/Books/placeElsewhere';
import { useReadingAlong } from '../../../components/Reader/readingAlong';
import { useReadAlong, type Narration } from '../../../components/Reader/useReadAlong';
import { useDialog } from '../../../dialogs';
import { useFeatureFlags } from '../../../hooks/useFeatureFlags';
import { PLAYLIST_PARAM, useNextInPlaylist } from '../../../hooks/useNextInPlaylist';
import { errorDetail } from '../../../utils/apiError';

const RENEWALS_IN_A_ROW = 2;
const FAILED = "The server couldn't open this book";

interface ReturnState {
    cameFromVora?: boolean;
}

interface OpenPages {
    book: BookDetails;
    pages: BookPages;
    startPage: number;
}

interface OpenBook {
    book: BookDetails;
    baseUrl: string;
    narration?: Narration;
    startLocator: string | null;
    startReadingAlong: boolean;
}

async function openAddress(book: BookDetails, serverId: string | undefined, audiobookId: string | undefined): Promise<Pick<OpenBook, 'baseUrl' | 'narration'>> {
    const narration = await narrationOf(book, audiobookId, serverId);
    if (narration) {
        try {
            return { narration, baseUrl: (await bookService.getEbookAddress(book.id, serverId, narration.audiobook.id)).baseUrl };
        } catch (error) {
            console.warn('Read-along is not available for this book', error);
        }
    }
    return { baseUrl: (await bookService.getEbookAddress(book.id, serverId, undefined, true)).baseUrl };
}

export default function ReadBookPage() {
    const { serverId, id } = useParams<{ serverId?: string; id: string }>();
    return id ? <ReadBook key={`${serverId}/${id}`} bookId={id} serverId={serverId} /> : null;
}

function ReadBook({ bookId, serverId }: { bookId: string; serverId?: string }) {
    const navigate = useNavigate();
    const location = useLocation();
    const cameFromVora = (location.state as ReturnState | null)?.cameFromVora ?? location.key !== 'default';
    const audiobookId = (location.state as { readAlong?: string } | null)?.readAlong;
    const dialog = useDialog();
    const { currentMedia, isPlaying } = usePlayer();
    const listeningTo = useRef(isPlaying && currentMedia?.playbackContextType === 'Audiobook' ? currentMedia.id : undefined);
    const { playlistId, next } = useNextInPlaylist(bookId, serverId);
    const [open, setOpen] = useState<OpenBook | OpenPages | null>(null);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        const load = async () => {
            const book = await bookService.getBook(bookId, serverId);
            const pages = book.opensAsPages ? await bookService.getPages(bookId, serverId) : null;
            const address = pages ? null : await openAddress(book, serverId, audiobookId ?? listeningTo.current);
            const already = address?.narration !== undefined && address.narration.audiobook.id === listeningTo.current;
            const elsewhere = already ? null : await placeElsewhere(book, serverId);
            if (!current) return;
            const moves = elsewhere !== null && await dialog.confirm(placeQuestion(book, elsewhere));
            if (!current) return;
            if (pages) setOpen({ book, pages, startPage: moves ? pageFor(elsewhere.locator, elsewhere.progress, pages.pages.length) : pages.startPage });
            if (!address) return;
            const saved = book.isFinished ? null : book.state.locator ?? null;
            setOpen({ book, ...address, startLocator: moves ? elsewhere.locator ?? null : saved, startReadingAlong: audiobookId !== undefined });
        };
        load().catch(error => { if (current) setFailure(errorDetail(error, FAILED)); });
        return () => { current = false; };
    }, [audiobookId, bookId, dialog, serverId]);

    const toBook = useCallback(() => {
        void navigate(serverId ? `/server/${serverId}/book/${bookId}` : `/book/${bookId}`, { replace: true });
    }, [bookId, navigate, serverId]);
    const close = useCallback(() => {
        if (cameFromVora) void navigate(-1);
        else toBook();
    }, [cameFromVora, navigate, toBook]);

    const readNext = (nextId: string) => {
        const state: ReturnState = { cameFromVora };
        const query = playlistId ? `?${new URLSearchParams({ [PLAYLIST_PARAM]: playlistId })}` : '';
        void navigate(`${serverId ? `/server/${serverId}` : ''}/read/${nextId}${query}`, { replace: true, state });
    };

    if (failure) return <EmptyState title="This book can't be opened" description={failure} action={<Button type="button" onClick={toBook}>Go to book</Button>} />;
    if (!open) return <p role="status" className="p-12 text-center text-sm text-[var(--vora-text-muted)]">Opening the book…</p>;
    const nextBook = next ? { title: next.title, onRead: () => readNext(next.id) } : undefined;
    if ('pages' in open) return <PageBookReader book={open.book} opened={open.pages} startPage={open.startPage} serverId={serverId} onClose={close} next={nextBook} />;
    return <OpenReader open={open} serverId={serverId} onClose={close} onFailed={setFailure} next={nextBook} />;
}

interface OpenReaderProps {
    open: OpenBook;
    serverId?: string;
    onClose: () => void;
    onFailed: (message: string) => void;
    next?: NextBook;
}

function OpenReader({ open, serverId, onClose, onFailed, next }: OpenReaderProps) {
    const { book } = open;
    const dialog = useDialog();
    const [baseUrl, setBaseUrl] = useState(open.baseUrl);
    const [start, setStart] = useState({ locator: open.startLocator, opening: 0 });
    const [ownNarration, setOwnNarration] = useState<string | null>(null);
    const ownSound = useOwnNarration(ownNarration, () => {
        readingActivityService.report({ kind: 'narration', message: "The book's own recording could not be played.", itemId: book.id }, serverId);
        void dialog.alert("This book's recording can't be played.");
    });
    const recorded = useReadAlong(open.narration, serverId) ?? ownSound;
    const voraVoices = useVoraVoices(serverId);
    const tellWhatIsMissing = useAloudHint(serverId);
    const [aloudSettings, changeAloudSettings] = useAloudSettings(profileSpeed(voraVoices));
    const language = spokenLanguage(book.language);
    const aloud = useVoiceNarration({
        address: open.narration || ownNarration ? null : baseUrl,
        settings: aloudSettings, voraVoices, language,
        onFailed: () => {
            readingActivityService.report({ kind: 'narration', message: 'The book could not be read aloud.', itemId: book.id }, serverId);
            void dialog.alert("This book can't be read aloud right now. Try again in a moment.");
        },
    });
    const { currentMedia, isMinimized } = usePlayer();
    const readingAlong = useReadingAlong();
    const renewals = useRef(0);
    const notes = useReaderNotes(book.id, book.title, serverId);
    const recap = useBookRecap(book.id, serverId);
    const translation = useBookTranslation(book.id, serverId);
    const { dictionary } = useFeatureFlags();
    const lookUp = useCallback((word: string, language?: string) => dictionaryService.lookUp(word, language, serverId), [serverId]);

    const askToMove = useCallback(async (state: ReadingState) => {
        const goes = await dialog.confirm({
            title: 'Keep reading from there?',
            message: `You were at ${Math.round(state.progress * 100)}%${state.deviceName ? ` on ${state.deviceName}` : ' on another device'}.`,
            confirmText: 'Go there',
            cancelText: 'Stay here',
        });
        if (goes) setStart(before => ({ locator: state.locator ?? null, opening: before.opening + 1 }));
        return goes;
    }, [dialog]);
    const savePlace = useReadingPlace({ bookId: book.id, serverId, opened: book.state, onMovedElsewhere: askToMove });

    const onProgress = (locator: string, progress: number) => {
        renewals.current = 0;
        savePlace(locator, progress);
    };
    const renewAddress = () => {
        if (renewals.current >= RENEWALS_IN_A_ROW) {
            onFailed(FAILED);
            return;
        }
        renewals.current += 1;
        bookService.getEbookAddress(book.id, serverId, open.narration?.audiobook.id, true)
            .then(address => setBaseUrl(address.baseUrl))
            .catch(error => onFailed(errorDetail(error, FAILED)));
    };

    return (
        <BookReader
            key={start.opening}
            title={book.title}
            baseUrl={baseUrl}
            startLocator={start.locator}
            onProgress={onProgress}
            onClose={onClose}
            onRetry={renewAddress}
            canSearch
            ending={next ? undefined : <FinishedEbook bookId={book.id} title={book.title} serverId={serverId} />}
            notes={notes}
            recap={recap}
            readAlong={recorded ?? aloud}
            aloudOptions={!recorded && aloud ? <AloudOptions settings={aloudSettings} onChange={changeAloudSettings} voraVoices={voraVoices} language={language} /> : undefined}
            onAloudMissing={!recorded && !aloud && !language && tellWhatIsMissing ? () => tellWhatIsMissing({ text: false, voice: true }) : undefined}
            onNarration={setOwnNarration}
            onProblem={(kind, message, position) => readingActivityService.report({ kind, message, itemId: book.id, position }, serverId)}
            startReadingAlong={open.startReadingAlong}
            abovePlayer={currentMedia !== null && isMinimized && currentMedia.id !== readingAlong}
            onLookUp={dictionary ? lookUp : undefined}
            translation={translation}
            next={next}
        />
    );
}
