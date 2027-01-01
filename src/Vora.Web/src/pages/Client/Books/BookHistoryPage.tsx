import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { bookService, type BookFormat, type ReadingHistoryPage } from '../../../api/Books/bookService';
import { comicService } from '../../../api/Comics/comicService';
import Button from '../../../components/Client/Primitives/Button';
import HistoryRow from '../../../components/History/HistoryRow';
import type { HistoryKind } from '../../../components/History/historyRemoval';
import { useHistoryRemoval } from '../../../components/History/useHistoryRemoval';
import { errorDetail } from '../../../utils/apiError';
import { formatDate, formatTime } from '../../../utils/serverTime';

const PAGE_SIZE = 25;
const HEADER = 'px-5 py-4';
const CELL = 'px-5 py-3';
const MESSAGE = 'px-5 py-12 text-center text-[var(--vora-text-disabled)]';

interface HistoryWords {
    heading: string;
    item: string;
    path: string;
    last: string;
    none: string;
    failed: string;
}

const WORDS: Record<BookFormat, HistoryWords> = {
    Audiobook: { heading: 'Listening history', item: 'Book', path: 'book', last: 'Last listened', none: 'Nothing listened to yet.', failed: "Couldn't load the listening history" },
    Comic: { heading: 'Reading history', item: 'Comic', path: 'comic', last: 'Last read', none: 'Nothing read yet.', failed: "Couldn't load the reading history" },
    EBook: { heading: 'Reading history', item: 'Book', path: 'book', last: 'Last read', none: 'Nothing read yet.', failed: "Couldn't load the reading history" },
};

const KIND = { Audiobook: 'audiobooks', EBook: 'ebooks', Comic: 'comics' } as const satisfies Record<BookFormat, HistoryKind>;

async function loadHistory(format: BookFormat, skip: number, serverId?: string): Promise<ReadingHistoryPage> {
    if (format !== 'Comic') return bookService.getHistory(format, skip, PAGE_SIZE, serverId);
    const comics = await comicService.getHistory(skip, PAGE_SIZE, serverId);
    return { ...comics, items: comics.items.map(entry => ({ ...entry, bookId: entry.issueId, lastListenedAt: entry.lastReadAt })) };
}

export default function BookHistoryPage({ format }: { format: BookFormat }) {
    const words = WORDS[format];
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const [page, setPage] = useState(1);
    const [history, setHistory] = useState<ReadingHistoryPage | null>(null);
    const [failure, setFailure] = useState<string | null>(null);
    const [version, setVersion] = useState(0);

    useEffect(() => {
        let current = true;
        loadHistory(format, (page - 1) * PAGE_SIZE, serverId)
            .then(found => {
                if (!current) return;
                setFailure(null);
                if (found.items.length === 0 && page > 1) setPage(page - 1);
                else setHistory(found);
            })
            .catch(error => { if (current) setFailure(errorDetail(error, words.failed)); });
        return () => { current = false; };
    }, [format, words, page, serverId, version]);

    const removal = useHistoryRemoval(KIND[format], ids => bookService.removeHistory(ids, serverId), () => setVersion(count => count + 1));
    const canRemove = history?.canRemove === true;
    const total = history?.total ?? 0;
    const pages = Math.max(1, Math.ceil(total / PAGE_SIZE));

    const message = failure ?? (history === null ? 'Loading history...' : history.items.length === 0 ? words.none : null);

    return (
        <div className="min-h-full p-8 pt-12 text-[var(--vora-text-secondary)] max-md:p-4 max-md:pt-6">
            <div className="mb-8 flex items-center justify-between gap-4 border-b border-[var(--vora-border-subtle)] pb-4 max-md:mb-5">
                <h1 className="m-0 text-3xl font-bold text-[var(--vora-text-primary)] max-md:text-2xl">{words.heading}</h1>
                <Button type="button" size="sm" onClick={() => navigate(`${serverId ? `/server/${serverId}` : ''}/reading-stats`)}>Reading stats</Button>
            </div>
            <div className="overflow-hidden rounded-lg border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-canvas)] shadow-[var(--vora-shadow-overlay)]">
                <div className="overflow-x-auto">
                    <table className="w-full whitespace-nowrap text-left text-sm">
                        <thead className="border-b border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] font-semibold text-[var(--vora-text-muted)]">
                            <tr>
                                <th className={HEADER}>{words.item}</th>
                                <th className={HEADER}>Started</th>
                                <th className={HEADER}>{words.last}</th>
                                <th className={HEADER}>Progress</th>
                                <th className={HEADER}>Device</th>
                                {canRemove && <th className="px-3 py-4" aria-label="Remove" />}
                            </tr>
                        </thead>
                        <tbody className="divide-y divide-[var(--vora-border-subtle)]">
                            {message !== null ? (
                                <tr><td colSpan={6} className={MESSAGE} role={failure ? 'alert' : undefined}>{message}</td></tr>
                            ) : history?.items.map(entry => {
                                const cells = (
                                    <>
                                        <td className={CELL}>
                                            <div className="flex flex-col items-start">
                                                <Button type="button" variant="link" size="sm" className="-ml-1.5" onClick={() => navigate(`${serverId ? `/server/${serverId}` : ''}/${words.path}/${entry.bookId}`)}>{entry.title}</Button>
                                                {entry.authors && <span className="text-xs text-[var(--vora-text-muted)]">{entry.authors}</span>}
                                            </div>
                                        </td>
                                        <td className={CELL}>{formatDate(entry.startedAt)}</td>
                                        <td className={CELL}>{formatDate(entry.lastListenedAt)}, {formatTime(entry.lastListenedAt)}</td>
                                        <td className={CELL}>{entry.finishedAt ? 'Finished' : `${Math.round(entry.progress * 100)}%`}</td>
                                        <td className={CELL}>{entry.deviceName ?? '--'}</td>
                                    </>
                                );
                                return canRemove
                                    ? <HistoryRow key={entry.id} entry={{ title: entry.title, ids: [entry.id] }} removal={removal} className="vora-row-interactive">{cells}</HistoryRow>
                                    : <tr key={entry.id} className="vora-row-interactive">{cells}</tr>;
                            })}
                        </tbody>
                    </table>
                </div>
                {total > PAGE_SIZE && (
                    <div className="flex items-center justify-between border-t border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-4">
                        <span className="text-sm font-medium text-[var(--vora-text-disabled)]">Page {page} of {pages}</span>
                        <div className="flex gap-2">
                            <Button type="button" size="xs" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous</Button>
                            <Button type="button" size="xs" disabled={page >= pages} onClick={() => setPage(page + 1)}>Next</Button>
                        </div>
                    </div>
                )}
            </div>
            {removal.menu}
        </div>
    );
}
