import { hiddenCoverIcon } from '../Books/spoilers';
import Button from '../Client/Primitives/Button';
import MediaCard from '../Client/Primitives/MediaCard';

export interface NextComic {
    title: string;
    detail?: string | null;
    coverUrl?: string | null;
    hidesSpoilers?: boolean;
    onRead: () => void;
}

interface ComicEndingProps {
    title: string;
    onBack?: () => void;
    next?: NextComic;
    onClose: () => void;
}

export default function ComicEnding({ title, onBack, next, onClose }: ComicEndingProps) {
    return (
        <section aria-label="End of the comic" className="flex flex-col items-center gap-6 px-6 py-24 text-center text-[var(--vora-text-primary)]">
            <div className="flex flex-col gap-1">
                <h2 className="text-xl font-bold">The end</h2>
                <p className="text-sm text-[var(--vora-text-muted)]">{title}</p>
            </div>
            {next && <MediaCard title={next.title} captionLines={next.detail ? [next.detail] : []} imageUrl={next.coverUrl} placeholderIcon={next.hidesSpoilers ? hiddenCoverIcon : undefined} size="sm" onClick={next.onRead} />}
            <div className="flex flex-wrap justify-center gap-3">
                {next && <Button type="button" variant="primary" onClick={next.onRead}>Read next issue</Button>}
                {onBack && <Button type="button" onClick={onBack}>Back to the last page</Button>}
                <Button type="button" variant={next ? 'secondary' : 'primary'} onClick={onClose}>Close</Button>
            </div>
        </section>
    );
}
