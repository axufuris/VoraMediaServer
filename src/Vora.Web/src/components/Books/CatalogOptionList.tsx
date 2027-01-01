import { secureImageUrl } from '../../utils/secureImageUrl';
import ArtImage from '../Client/Primitives/ArtImage';

export interface CatalogMatchOption {
    key: string;
    title: string;
    lines: string[];
    coverUrl?: string | null;
}

interface CatalogOptionListProps<T extends CatalogMatchOption> {
    label: string;
    options: T[];
    pickedKey: string | null;
    onPick: (key: string) => void;
    shape?: 'poster' | 'square' | 'circle';
}

const SHAPES = { poster: 'aspect-[2/3] rounded', square: 'aspect-square rounded', circle: 'aspect-square rounded-full' } as const;

export default function CatalogOptionList<T extends CatalogMatchOption>({ label, options, pickedKey, onPick, shape = 'poster' }: CatalogOptionListProps<T>) {
    return (
        <ul className="m-0 list-none space-y-2 p-0" aria-label={label}>
            {options.map(option => (
                <li key={option.key}>
                    <label
                        className="vora-row-interactive flex w-full cursor-pointer items-start gap-4 rounded-lg border p-3 has-[:focus-visible]:bg-[var(--vora-accent-soft)]"
                        style={{
                            background: option.key === pickedKey ? 'var(--vora-accent-soft)' : undefined,
                            borderColor: option.key === pickedKey ? 'var(--vora-accent-soft-hover)' : 'var(--vora-border-subtle)',
                        }}
                    >
                        <input type="radio" name="catalog-match" className="sr-only" checked={option.key === pickedKey} onChange={() => onPick(option.key)} />
                        <span className={`w-16 shrink-0 overflow-hidden ${SHAPES[shape]}`}>
                            <ArtImage src={secureImageUrl(option.coverUrl, 'poster')} alt="" variant={shape === 'circle' ? 'actor' : undefined} />
                        </span>
                        <span className="min-w-0 flex-1">
                            <span className="block font-semibold" style={{ color: option.key === pickedKey ? 'var(--vora-accent-text)' : 'var(--vora-text-primary)' }}>{option.title}</span>
                            {option.lines.map(line => <span key={line} className="mt-0.5 block text-sm" style={{ color: 'var(--vora-text-secondary)' }}>{line}</span>)}
                        </span>
                    </label>
                </li>
            ))}
        </ul>
    );
}
