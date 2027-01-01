import type { DownloadSpace } from '../../desktop/desktopBridge';
import { downloadSize } from './downloadLabels';

const NEARLY_FULL_PERCENT = 90;

export default function DownloadSpaceBar({ space }: { space: DownloadSpace }) {
    const { usedBytes, limitBytes, freeBytes } = space;
    const most = limitBytes ?? usedBytes + freeBytes;
    const percent = most > 0 ? Math.min(100, (usedBytes / most) * 100) : 0;
    const used = usedBytes > 0 ? downloadSize(usedBytes) : '0 MB';
    return (
        <div>
            <div role="meter" aria-label="Space used by downloads" aria-valuenow={Math.round(percent)} aria-valuemin={0} aria-valuemax={100} className="h-1.5 overflow-hidden rounded-full bg-[var(--vora-border-strong)]">
                <div className="h-full" style={{ width: `${percent}%`, background: percent >= NEARLY_FULL_PERCENT ? 'var(--vora-warning-500)' : 'var(--vora-accent-500)' }} />
            </div>
            <div className="mt-2 flex flex-wrap justify-between gap-x-6 text-xs tabular-nums text-[var(--vora-text-muted)]">
                <span>{limitBytes === null ? `${used} used` : `${used} of ${downloadSize(limitBytes)} used`}</span>
                <span>{downloadSize(freeBytes)} free on this device</span>
            </div>
        </div>
    );
}
