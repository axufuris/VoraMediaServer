import type { CSSProperties } from 'react';
import { classifyDynamicRange, type DynamicRangeKind } from '../../utils/dynamicRange';

const TONE: Record<Exclude<DynamicRangeKind, 'sdr'>, string> = {
    dv: 'accent',
    hdr10plus: 'info',
    hdr10: 'warning',
    hlg: 'success',
};

export function DynamicRangePill({
    hdrType,
    size = 'sm',
    full = false,
    className = '',
}: {
    hdrType: string | null | undefined;
    size?: 'sm' | 'md';
    full?: boolean;
    className?: string;
}) {
    const info = classifyDynamicRange(hdrType);
    if (info.kind === 'sdr') return null;

    const tone = TONE[info.kind];
    const style: CSSProperties = {
        backgroundColor: `var(--vora-${tone}-soft)`,
        color: `var(--vora-${tone}-text)`,
        borderColor: `color-mix(in srgb, var(--vora-${tone}-500) 45%, transparent)`,
    };
    const pad = size === 'md' ? 'px-2 py-0.5 text-[11px]' : 'px-1.5 py-0.5 text-[10px]';

    return (
        <span
            className={`inline-flex items-center rounded-md border font-semibold uppercase tracking-wide ${pad} ${className}`}
            style={style}
            title={info.label}
        >
            {full ? info.label : info.short}
        </span>
    );
}
