import BookUpNextCard from './BookUpNextCard';
import { useBookUpNext } from './useBookUpNext';

interface FinishedBookProps {
    bookId: string;
    title: string;
    serverId?: string;
    onLeaving?: () => void;
}

export default function FinishedBook({ bookId, title, serverId, onLeaving }: FinishedBookProps) {
    const upNext = useBookUpNext(bookId, serverId, true);
    return (
        <section aria-label="End of the book" className="flex flex-col items-center gap-6 px-6 py-12 text-center text-[var(--vora-text-primary)]">
            <div className="flex flex-col gap-1">
                <h2 className="m-0 text-xl font-bold">The end</h2>
                <p className="m-0 text-sm text-[var(--vora-text-muted)]">{title}</p>
            </div>
            {upNext && <BookUpNextCard upNext={upNext} serverId={serverId} onLeaving={onLeaving} />}
        </section>
    );
}
