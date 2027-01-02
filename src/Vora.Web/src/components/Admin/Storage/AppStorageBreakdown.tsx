import { useEffect, useState } from 'react';
import { maintenanceService, type AppStorageCategoryVM, type AppStorageUsageVM } from '../../../api/System/maintenanceService';
import { formatBytes } from '../../../utils/formatBytes';
import { STORAGE_KIND_TEXT, fileCount, measuredAgo, segmentColour, shareText } from './storageKinds';
import Button from '../../Client/Primitives/Button';

interface AppStorageBreakdownProps {
    serverId?: string;
}

export default function AppStorageBreakdown({ serverId }: AppStorageBreakdownProps) {
    const [usage, setUsage] = useState<AppStorageUsageVM | null>(null);
    const [loading, setLoading] = useState(true);
    const [failed, setFailed] = useState(false);

    useEffect(() => {
        let cancelled = false;
        maintenanceService.getStorageUsage(false, serverId)
            .then(data => { if (!cancelled) setUsage(data); })
            .catch(() => { if (!cancelled) setFailed(true); })
            .finally(() => { if (!cancelled) setLoading(false); });
        return () => { cancelled = true; };
    }, [serverId]);

    const refresh = async () => {
        setLoading(true);
        setFailed(false);
        try {
            setUsage(await maintenanceService.getStorageUsage(true, serverId));
        } catch {
            setFailed(true);
        } finally {
            setLoading(false);
        }
    };

    const used = usage?.categories.filter(c => c.bytes > 0) ?? [];
    const empty = usage?.categories.filter(c => c.bytes <= 0) ?? [];
    const total = usage?.applicationBytes ?? 0;

    return (
        <div aria-busy={loading}>
            <div className="flex flex-wrap items-end justify-between gap-3">
                <div className="min-w-0">
                    {usage ? (
                        <>
                            <div className="flex flex-wrap gap-x-10 gap-y-3">
                                <StorageTotal label="Application" detail="Vora’s files, broken down below" value={formatBytes(total)} />
                                <StorageTotal
                                    label="PostgreSQL database"
                                    detail="Libraries, watch history, users and settings"
                                    value={usage.databaseBytes == null ? 'Unavailable' : formatBytes(usage.databaseBytes)}
                                />
                            </div>
                            <div className="mt-2 text-xs text-[var(--vora-text-muted)]">{measuredAgo(usage.measuredAt, Date.now())}</div>
                        </>
                    ) : failed ? (
                        <p role="alert" className="text-sm text-[var(--vora-text-secondary)]">Vora couldn’t measure its folders. Try again in a moment.</p>
                    ) : (
                        <div className="vora-skeleton h-10 w-40" />
                    )}
                </div>
                <Button
                    type="button"
                    onClick={refresh}
                    disabled={loading}
                    className="shrink-0"
                >
                    {loading && usage ? 'Measuring…' : 'Refresh'}
                </Button>
            </div>

            {usage && failed && (
                <p role="alert" className="mt-2 text-sm text-[var(--vora-text-secondary)]">Measuring again failed; these are the last figures.</p>
            )}

            {usage && (
                <>
                    <div aria-hidden="true" className="mt-4 flex h-3 w-full overflow-hidden rounded-full bg-[var(--vora-bg-sunken)]">
                        {total > 0 && used.map((category, index) => (
                            <div
                                key={category.kind}
                                data-kind={category.kind}
                                title={`${STORAGE_KIND_TEXT[category.kind].label}: ${formatBytes(category.bytes)}`}
                                className="h-full min-w-[2px] border-r border-[var(--vora-bg-surface)] last:border-r-0"
                                style={{ width: `${(category.bytes / total) * 100}%`, background: segmentColour(index) }}
                            />
                        ))}
                    </div>

                    <ul className="mt-4 grid overflow-hidden rounded-md border border-b-0 border-[var(--vora-border-subtle)] min-[112.5rem]:grid-cols-2">
                        {used.map((category, index) => (
                            <CategoryRow key={category.kind} category={category} total={total} colour={segmentColour(index)} />
                        ))}
                        {empty.map(category => (
                            <CategoryRow key={category.kind} category={category} total={total} colour="var(--vora-bg-sunken)" />
                        ))}
                    </ul>
                </>
            )}
        </div>
    );
}

function StorageTotal({ label, detail, value }: { label: string; detail: string; value: string }) {
    return (
        <div data-total={label}>
            <div className="text-xs font-medium uppercase tracking-wide text-[var(--vora-text-muted)]">{label}</div>
            <div className="text-2xl font-semibold tabular-nums text-[var(--vora-text-primary)]">{value}</div>
            <div className="text-xs text-[var(--vora-text-muted)]">{detail}</div>
        </div>
    );
}

function CategoryRow({ category, total, colour }: { category: AppStorageCategoryVM; total: number; colour: string }) {
    const text = STORAGE_KIND_TEXT[category.kind];
    return (
        <li data-kind={category.kind} className="flex items-start gap-3 border-b border-[var(--vora-border-subtle)] px-4 py-3 max-md:flex-wrap max-md:px-3 min-[112.5rem]:odd:border-r">
            <span aria-hidden="true" className="mt-1.5 h-3 w-3 shrink-0 rounded-sm" style={{ background: colour }} />
            <div className="min-w-0 flex-1">
                <div className="text-sm font-medium text-[var(--vora-text-primary)]">{text.label}</div>
                <div className="text-xs text-[var(--vora-text-muted)]">{text.detail}</div>
                {category.folder && (
                    <div className="mt-1 truncate font-mono text-xs text-[var(--vora-text-disabled)]" title={category.folder}>{category.folder}</div>
                )}
            </div>
            <div className="shrink-0 text-right text-sm tabular-nums max-md:ml-6 max-md:w-full max-md:text-left">
                <div className="text-[var(--vora-text-primary)]">{formatBytes(category.bytes)}</div>
                <div className="text-xs text-[var(--vora-text-muted)]">
                    {fileCount(category.files)} · {shareText(category.bytes, total)}
                </div>
            </div>
        </li>
    );
}
