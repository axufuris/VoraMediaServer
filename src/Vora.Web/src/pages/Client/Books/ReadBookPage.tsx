import { useCallback, useEffect, useRef, useState } from 'react';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import { dictionaryService } from '../../../api/Books/dictionaryService';
import { bookService, type BookDetails, type ReadingState } from '../../../api/Books/bookService';
import Button from '../../../components/Client/Primitives/Button';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import BookReader from '../../../components/Reader/BookReader';
import { useReaderNotes } from '../../../components/Reader/useReaderNotes';
import { useReadingPlace } from '../../../components/Reader/useReadingPlace';
import { useDialog } from '../../../dialogs';
import { useFeatureFlags } from '../../../hooks/useFeatureFlags';
import { errorDetail } from '../../../utils/apiError';

const RENEWALS_IN_A_ROW = 2;
const FAILED = "The server couldn't open this book";

interface OpenBook {
    book: BookDetails;
    baseUrl: string;
}

export default function ReadBookPage() {
    const { serverId, id } = useParams<{ serverId?: string; id: string }>();
    return id ? <ReadBook key={`${serverId}/${id}`} bookId={id} serverId={serverId} /> : null;
}

function ReadBook({ bookId, serverId }: { bookId: string; serverId?: string }) {
    const navigate = useNavigate();
    const cameFromVora = useLocation().key !== 'default';
    const [open, setOpen] = useState<OpenBook | null>(null);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        Promise.all([bookService.getBook(bookId, serverId), bookService.getEbookAddress(bookId, serverId)])
            .then(([book, address]) => { if (current) setOpen({ book, baseUrl: address.baseUrl }); })
            .catch(error => { if (current) setFailure(errorDetail(error, FAILED)); });
        return () => { current = false; };
    }, [bookId, serverId]);

    const toBook = useCallback(() => {
        void navigate(serverId ? `/server/${serverId}/book/${bookId}` : `/book/${bookId}`, { replace: true });
    }, [bookId, navigate, serverId]);
    const close = useCallback(() => {
        if (cameFromVora) void navigate(-1);
        else toBook();
    }, [cameFromVora, navigate, toBook]);

    if (failure) return <EmptyState title="This book can't be opened" description={failure} action={<Button type="button" onClick={toBook}>Go to book</Button>} />;
    if (!open) return <p role="status" className="p-12 text-center text-sm text-[var(--vora-text-muted)]">Opening the book…</p>;
    return <OpenReader open={open} serverId={serverId} onClose={close} onFailed={setFailure} />;
}

interface OpenReaderProps {
    open: OpenBook;
    serverId?: string;
    onClose: () => void;
    onFailed: (message: string) => void;
}

function OpenReader({ open, serverId, onClose, onFailed }: OpenReaderProps) {
    const { book } = open;
    const dialog = useDialog();
    const [baseUrl, setBaseUrl] = useState(open.baseUrl);
    const [start, setStart] = useState({ locator: book.isFinished ? null : book.state.locator ?? null, opening: 0 });
    const renewals = useRef(0);
    const notes = useReaderNotes(book.id, book.title, serverId);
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
        bookService.getEbookAddress(book.id, serverId)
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
            notes={notes}
            onLookUp={dictionary ? lookUp : undefined}
        />
    );
}
