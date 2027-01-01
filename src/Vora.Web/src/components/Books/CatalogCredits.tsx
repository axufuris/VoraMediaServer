import type { CatalogCredit } from '../../api/Books/bookService';

export default function CatalogCredits({ credits, className = '' }: { credits?: CatalogCredit[]; className?: string }) {
    if (!credits || credits.length === 0) return null;
    return (
        <p className={`m-0 flex flex-wrap gap-x-3 gap-y-1 text-xs ${className}`} style={{ color: 'var(--vora-text-muted)' }}>
            {credits.map(credit => (
                <a key={`${credit.url} ${credit.text}`} href={credit.url} target="_blank" rel="noreferrer" className="underline underline-offset-2" style={{ color: 'inherit' }}>{credit.text}</a>
            ))}
        </p>
    );
}
