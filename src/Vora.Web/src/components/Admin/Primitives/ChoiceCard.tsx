import type { ReactNode } from 'react';

interface ChoiceCardProps {
    selected: boolean;
    onSelect: () => void;
    title: string;
    description: ReactNode;
    badge?: ReactNode;
    icon?: ReactNode;
    /** Several cards can be on at once. */
    multiple?: boolean;
}

export default function ChoiceCard({ selected, onSelect, title, description, badge, icon, multiple = false }: ChoiceCardProps) {
    return (
        <button
            type="button"
            role={multiple ? undefined : 'radio'}
            aria-checked={multiple ? undefined : selected}
            aria-pressed={multiple ? selected : undefined}
            data-active={selected}
            onClick={onSelect}
            className="vora-choice-card vora-focus-fill"
        >
            {icon && <span className="text-[var(--vora-accent-text)]">{icon}</span>}
            <span className="flex w-full items-center justify-between gap-2 text-sm font-semibold text-[var(--vora-text-primary)]">
                <span className="flex flex-wrap items-center gap-2">{title}{badge}</span>
                <span className={`vora-choice-mark ${multiple ? 'rounded-sm' : 'rounded-full'}`}>
                    {selected && <svg width="11" height="11" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3.5" strokeLinecap="round" aria-hidden="true"><path d="M5 12l5 5L20 7" /></svg>}
                </span>
            </span>
            <span className="text-xs text-[var(--vora-text-secondary)]">{description}</span>
        </button>
    );
}
