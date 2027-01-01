import Button from '../Client/Primitives/Button';

interface ComicEndingProps {
    title: string;
    onBack?: () => void;
    onNext?: () => void;
    onClose: () => void;
}

export default function ComicEnding({ title, onBack, onNext, onClose }: ComicEndingProps) {
    return (
        <section aria-label="End of the comic" className="flex flex-col items-center gap-6 px-6 py-24 text-center text-[var(--vora-text-primary)]">
            <div className="flex flex-col gap-1">
                <h2 className="text-xl font-bold">The end</h2>
                <p className="text-sm text-[var(--vora-text-muted)]">{title}</p>
            </div>
            <div className="flex flex-wrap justify-center gap-3">
                {onNext && <Button type="button" variant="primary" onClick={onNext}>Next issue</Button>}
                {onBack && <Button type="button" onClick={onBack}>Back to the last page</Button>}
                <Button type="button" variant={onNext ? 'secondary' : 'primary'} onClick={onClose}>Close</Button>
            </div>
        </section>
    );
}
