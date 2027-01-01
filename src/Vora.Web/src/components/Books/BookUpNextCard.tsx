import type { BookUpNext } from '../../api/Books/bookService';
import { coverShape, isEbook, startLabel } from '../../utils/bookProgress';
import Button from '../Client/Primitives/Button';
import { buttonClass } from '../Client/Primitives/controlClasses';
import MediaCard from '../Client/Primitives/MediaCard';
import CatalogCredits from './CatalogCredits';
import { hiddenCoverIcon } from './spoilers';
import { useBookActions } from './useBookActions';

interface BookUpNextCardProps {
    upNext: BookUpNext;
    serverId?: string;
    onLeaving?: () => void;
}

export default function BookUpNextCard({ upNext, serverId, onLeaving }: BookUpNextCardProps) {
    const actions = useBookActions(serverId);
    const { kind, book, seriesName, hasMissingBooks, pageUrl, credit } = upNext;
    const leaveFor = (go: () => void) => () => {
        onLeaving?.();
        go();
    };
    const open = book ? leaveFor(() => actions.open(book.id)) : undefined;
    const heading = kind === 'NextSeries' ? 'Next series' : 'Up next';
    const position = book?.seriesPosition != null ? `Book ${book.seriesPosition}` : null;

    return (
        <section aria-label={heading} className="vora-panel flex max-w-2xl items-center gap-5 rounded-[var(--vora-shape-card)] p-5 text-left max-md:flex-col max-md:items-start">
            {book && (
                <div className="w-28 shrink-0">
                    <MediaCard
                        title={book.title}
                        imageUrl={book.coverUrl}
                        placeholderIcon={book.hidesSpoilers ? hiddenCoverIcon : undefined}
                        shape={coverShape(book.format)}
                        fill
                        hideCaption
                        navId={book.id}
                        onClick={open}
                    />
                </div>
            )}
            <div className="flex min-w-0 flex-col gap-1">
                <p className="m-0 text-xs font-semibold uppercase tracking-wider text-[var(--vora-accent-text)]">{heading}</p>
                <h3 className="m-0 text-lg font-semibold text-[var(--vora-text-primary)]">{book?.title ?? seriesName}</h3>
                {book && <p className="m-0 text-sm text-[var(--vora-text-secondary)]">{[position && seriesName ? `${seriesName}, ${position.toLowerCase()}` : seriesName, book.authors].filter(Boolean).join(' · ')}</p>}
                {!book && <p className="m-0 text-sm text-[var(--vora-text-secondary)]">This series isn&apos;t on this server yet.</p>}
                {hasMissingBooks && <p className="m-0 text-sm text-[var(--vora-text-muted)]">The series you finished has later books that aren&apos;t on this server.</p>}
                <div className="mt-2 flex flex-wrap gap-2">
                    {book && <Button type="button" variant="primary" onClick={leaveFor(() => actions.start(book))}>{startLabel(book)}</Button>}
                    {book && <Button type="button" onClick={open}>{isEbook(book) ? 'Go to book' : 'Go to audiobook'}</Button>}
                    {!book && pageUrl && <a href={pageUrl} target="_blank" rel="noreferrer" className={buttonClass()}>About this series</a>}
                </div>
                <CatalogCredits credits={credit ? [credit] : undefined} className="mt-2" />
            </div>
        </section>
    );
}
