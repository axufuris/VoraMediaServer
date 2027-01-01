import { TrashIcon } from '../Client/Primitives/ActionIcons';
import Button from '../Client/Primitives/Button';
import IconButton from '../Client/Primitives/IconButton';
import Switch from '../Client/Primitives/Switch';

interface PanelListProps {
    count: number;
    loading: boolean;
    full: boolean;
    selected: number | null;
    isCredits: boolean;
    onSelect: (at: number) => void;
    onOrder: (from: number, to: number) => void;
    onRemove: (at: number) => void;
    onAdd: () => void;
    onSplit: (way: 'sideBySide' | 'stacked') => void;
    onClear: () => void;
    onReset: () => void;
    onCredits: (isCredits: boolean) => void;
}

const Arrow = ({ up }: { up?: boolean }) => (
    <svg aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round"><path d={up ? 'M6 15l6-6 6 6' : 'M6 9l6 6 6-6'} /></svg>
);

export default function PanelList({ count, loading, full, selected, isCredits, onSelect, onOrder, onRemove, onAdd, onSplit, onClear, onReset, onCredits }: PanelListProps) {
    return (
        <div className="space-y-5 p-4">
            <section>
                <h2 className="m-0 text-base font-semibold">Panels in reading order</h2>
                {loading && <p role="status" className="m-0 mt-2 text-sm text-[var(--vora-text-muted)]">Finding the panels…</p>}
                {!loading && count === 0 && <p className="m-0 mt-2 text-sm text-[var(--vora-text-secondary)]">None. Guided View shows this page whole. Drag over the page to draw a panel.</p>}
                <ol className="m-0 mt-2 list-none space-y-1 p-0">
                    {Array.from({ length: count }, (_, at) => (
                        <li key={at} className="flex items-center gap-1">
                            <Button type="button" size="sm" variant={at === selected ? 'primary' : 'ghost'} aria-pressed={at === selected} className="min-w-0 flex-1 justify-start!" onClick={() => onSelect(at)}>Panel {at + 1}</Button>
                            <IconButton type="button" className="h-9 w-9" aria-label={`Move panel ${at + 1} earlier`} disabled={at === 0} onClick={() => onOrder(at, at - 1)}><Arrow up /></IconButton>
                            <IconButton type="button" className="h-9 w-9" aria-label={`Move panel ${at + 1} later`} disabled={at === count - 1} onClick={() => onOrder(at, at + 1)}><Arrow /></IconButton>
                            <IconButton type="button" className="h-9 w-9" aria-label={`Delete panel ${at + 1}`} onClick={() => onRemove(at)}><TrashIcon /></IconButton>
                        </li>
                    ))}
                </ol>
            </section>

            <section className="flex flex-wrap gap-2">
                <Button type="button" size="sm" disabled={loading || full} onClick={onAdd}>Add panel</Button>
                <Button type="button" size="sm" disabled={selected === null || full} onClick={() => onSplit('sideBySide')}>Split side by side</Button>
                <Button type="button" size="sm" disabled={selected === null || full} onClick={() => onSplit('stacked')}>Split top and bottom</Button>
            </section>

            <section className="flex flex-wrap gap-2 border-t border-[var(--vora-border-subtle)] pt-4">
                <Button type="button" size="sm" disabled={count === 0} onClick={onClear}>Show the page whole</Button>
                <Button type="button" size="sm" disabled={loading} onClick={onReset}>Use the panels Vora finds</Button>
            </section>

            <label className="flex items-center justify-between gap-4 border-t border-[var(--vora-border-subtle)] pt-4">
                <span>
                    <span className="block text-sm font-semibold">Credits page</span>
                    <span className="block text-sm text-[var(--vora-text-secondary)]">A page added by whoever scanned the comic. Guided View leaves it out.</span>
                </span>
                <Switch checked={isCredits} onChange={onCredits} aria-label="Credits page" />
            </label>

            <p className="m-0 border-t border-[var(--vora-border-subtle)] pt-4 text-sm text-[var(--vora-text-muted)] max-md:hidden">
                Drag a panel to move it and its corners to resize it. Hold Shift to draw on top of another panel. With a panel picked, the arrow keys move it, Shift and the arrow keys resize it, and Delete removes it. Ctrl+Z undoes.
            </p>
        </div>
    );
}
