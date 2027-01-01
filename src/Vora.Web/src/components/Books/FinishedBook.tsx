import type { BookUpNext } from '../../api/Books/bookService';
import Button from '../Client/Primitives/Button';
import BookUpNextCard from './BookUpNextCard';

interface FinishedBookProps {
    title: string;
    upNext: BookUpNext | null;
    serverId?: string;
    secondsLeft?: number | null;
    onStay?: () => void;
    onLeaving?: () => void;
}

export default function FinishedBook({ title, upNext, serverId, secondsLeft, onStay, onLeaving }: FinishedBookProps) {
    return (
        <section aria-label="End of the book" className="flex flex-col items-center gap-6 px-6 py-12 text-center text-[var(--vora-text-primary)] max-md:py-6">
            <div className="flex flex-col gap-1">
                <h2 className="m-0 text-xl font-bold">The end</h2>
                <p className="m-0 text-sm text-[var(--vora-text-muted)]">{title}</p>
            </div>
            {upNext && <BookUpNextCard upNext={upNext} serverId={serverId} onLeaving={onLeaving} />}
            {secondsLeft != null && (
                <div className="flex items-center gap-3">
                    <p role="timer" className="m-0 text-sm text-[var(--vora-text-secondary)]">Starts in {secondsLeft} {secondsLeft === 1 ? 'second' : 'seconds'}</p>
                    <Button type="button" size="sm" onClick={onStay}>Cancel</Button>
                </div>
            )}
        </section>
    );
}
