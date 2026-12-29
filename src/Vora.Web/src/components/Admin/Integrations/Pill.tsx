import type { ReactNode } from 'react';

type PillTone = 'neutral' | 'accent' | 'warn';

const TONES: Record<PillTone, string> = {
    neutral: 'bg-[var(--vora-bg-sunken)] text-[var(--vora-text-secondary)] border-[var(--vora-border-subtle)]',
    accent: 'bg-[var(--vora-accent-soft)] text-[var(--vora-accent-text)] border-transparent',
    warn: 'bg-[var(--vora-warning-soft)] text-[var(--vora-warning-text)] border-transparent',
};

export default function Pill({ tone = 'neutral', title, children }: { tone?: PillTone; title?: string; children: ReactNode }) {
    return (
        <span title={title} className={`inline-flex items-center whitespace-nowrap rounded-full border px-2 py-0.5 text-[11px] font-semibold ${TONES[tone]}`}>
            {children}
        </span>
    );
}
