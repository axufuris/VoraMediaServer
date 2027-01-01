import type { ReadingPeriod } from '../../api/Books/readingStatsService';
import { describePeriod, periodLabel, periodLetter, periodName, periodTotal } from './readingPeriods';

export default function ReadingChart({ periods }: { periods: ReadingPeriod[] }) {
    const most = Math.max(1, ...periods.map(periodTotal));
    return (
        <ol className="m-0 flex h-56 list-none items-stretch gap-2 overflow-x-auto p-0 max-md:h-44 max-md:gap-1" aria-label="Titles finished">
            {periods.map(period => {
                const total = periodTotal(period);
                const details = describePeriod(period);
                return (
                    <li key={`${period.year}-${period.month ?? 0}`} className="group relative flex min-w-5 max-w-20 flex-1 flex-col" title={`${periodName(period)}: ${details}`}>
                        <span className="sr-only">{`${periodName(period)}: ${details}`}</span>
                        <div aria-hidden="true" className="flex flex-1 flex-col items-center justify-end border-b border-[var(--vora-border-subtle)]">
                            {total > 0 && <span className="mb-1 text-xs tabular-nums text-[var(--vora-text-secondary)]">{total}</span>}
                            <div
                                className="w-full max-w-8 rounded-t-sm bg-[var(--vora-accent-500)] opacity-90 group-hover:opacity-100"
                                style={{ height: total === 0 ? 0 : `max(3px, ${(total / most) * 82}%)` }}
                            />
                        </div>
                        <span aria-hidden="true" className="mt-2 text-center text-xs text-[var(--vora-text-muted)]"><span className="max-md:hidden">{periodLabel(period)}</span><span className="md:hidden">{periodLetter(period)}</span></span>
                    </li>
                );
            })}
        </ol>
    );
}
