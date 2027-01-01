import type { ReadingCount } from '../../api/Books/readingStatsService';

export default function ReadingRanking({ title, entries }: { title: string; entries: ReadingCount[] }) {
    if (entries.length === 0) return null;
    const most = entries[0].titles;
    return (
        <section className="rounded-[var(--vora-shape-panel)] border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-surface)] p-5">
            <h2 className="m-0 mb-4 text-base font-semibold text-[var(--vora-text-primary)]">{title}</h2>
            <ol className="m-0 flex list-none flex-col gap-3 p-0">
                {entries.map(entry => (
                    <li key={entry.name}>
                        <div className="mb-1 flex items-baseline justify-between gap-3 text-sm">
                            <span className="truncate text-[var(--vora-text-secondary)]">{entry.name}</span>
                            <span className="tabular-nums text-[var(--vora-text-muted)]">{entry.titles.toLocaleString()}</span>
                        </div>
                        <div aria-hidden="true" className="h-1.5 overflow-hidden rounded-full bg-[var(--vora-bg-sunken)]">
                            <div className="h-full rounded-full bg-[var(--vora-accent-500)]" style={{ width: `${(entry.titles / most) * 100}%` }} />
                        </div>
                    </li>
                ))}
            </ol>
        </section>
    );
}
