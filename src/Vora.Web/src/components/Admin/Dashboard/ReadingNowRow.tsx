import { Fragment } from 'react';
import type { ReadingNow } from '../../../api/Books/readingActivityService';
import { parseServerDate } from '../../../utils/serverTime';
import HealthBadge from '../Primitives/HealthBadge';

const KIND_LABELS: Record<ReadingNow['kind'], string> = { Audiobook: 'Audiobook', EBook: 'E-book', Comic: 'Comic' };

const clock = (seconds: number): string => {
    const whole = Math.floor(seconds);
    const minutes = String(Math.floor((whole % 3600) / 60)).padStart(2, '0');
    return `${Math.floor(whole / 3600)}:${minutes}:${String(whole % 60).padStart(2, '0')}`;
};

function placeOf(row: ReadingNow): string[] {
    const page = row.page ? [row.pageCount ? `Page ${row.page} of ${row.pageCount}` : `Page ${row.page}`] : [];
    const speed = row.playbackSpeed && row.playbackSpeed !== 1 ? [`${row.playbackSpeed}×`] : [];
    return [...(row.chapter ? [row.chapter] : []), ...page, ...speed];
}

function lastTurned(row: ReadingNow): string | null {
    if (row.kind === 'Audiobook') return null;
    const at = parseServerDate(row.lastActiveAt)?.getTime();
    const minutes = at ? Math.floor((Date.now() - at) / 60_000) : 0;
    return minutes < 1 ? null : `Last page turned ${minutes} min ago`;
}

export default function ReadingNowRow({ row }: { row: ReadingNow }) {
    const percent = Math.round(Math.min(1, Math.max(0, row.progress)) * 100);
    const turned = lastTurned(row);
    const facts = [
        <span key="user" className="font-medium text-[var(--vora-text-secondary)]">{row.userName}</span>,
        ...placeOf(row).map((text, at) => <span key={`place-${at}`}>{text}</span>),
        ...(row.deviceName || row.clientName ? [<span key="device" className="truncate" title={row.clientName ?? undefined}>{row.deviceName ?? row.clientName}</span>] : []),
        ...(turned ? [<span key="turned">{turned}</span>] : []),
    ];
    return (
        <div data-testid="reading-now" className="flex items-center gap-4 px-5 py-4 border-b border-[var(--vora-border-subtle)] last:border-b-0 max-md:flex-wrap max-md:gap-3 max-md:px-4">
            <div className="flex h-16 w-12 shrink-0 items-center justify-center overflow-hidden rounded-md bg-[var(--vora-bg-sunken)]">
                {row.coverUrl && <img src={row.coverUrl} alt="" className={`h-full w-full ${row.kind === 'Audiobook' ? 'object-contain' : 'object-cover'}`} />}
            </div>
            <div className="min-w-0 flex-1">
                <div className="mb-0.5 truncate text-sm font-semibold text-[var(--vora-text-primary)]">
                    {row.title}
                    {row.detail && <span className="font-normal text-[var(--vora-text-muted)]"> · {row.detail}</span>}
                </div>
                <div className="mb-2 flex flex-wrap items-center gap-2 text-xs text-[var(--vora-text-muted)]">
                    {facts.map((fact, at) => <Fragment key={fact.key}>{at > 0 && <span>·</span>}{fact}</Fragment>)}
                </div>
                <div className="flex items-center gap-3">
                    <div className="h-1 flex-1 overflow-hidden rounded-full bg-[var(--vora-bg-sunken)]">
                        <div className="h-full rounded-full bg-[var(--vora-accent-500)]" style={{ width: `${percent}%` }} />
                    </div>
                    <span className="shrink-0 text-[11px] tabular-nums text-[var(--vora-text-muted)]">
                        {row.positionSeconds != null && row.lengthSeconds ? `${clock(row.positionSeconds)} / ${clock(row.lengthSeconds)}` : `${percent}%`}
                    </span>
                </div>
            </div>
            <div className="flex shrink-0 items-center gap-1.5 max-md:w-full max-md:pl-15">
                <HealthBadge tone="neutral" showDot={false}>{KIND_LABELS[row.kind]}</HealthBadge>
                {row.isReadAlong && <HealthBadge tone="info" showDot={false}>{row.voice ? `Read aloud by ${row.voice}` : 'Read-along with the audiobook'}</HealthBadge>}
            </div>
        </div>
    );
}
