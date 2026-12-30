import { type ReactNode } from 'react';
import type { MediaCardSize } from './MediaCard';
import SectionHeader from './SectionHeader';

const WIDTH_VAR: Record<MediaCardSize, string> = {
    xs: 'calc(var(--vora-card-w-xs) * var(--vora-grid-scale))',
    sm: 'calc(var(--vora-card-w-sm) * var(--vora-grid-scale))',
    md: 'calc(var(--vora-card-w-md) * var(--vora-grid-scale))',
    lg: 'calc(var(--vora-card-w-lg) * var(--vora-grid-scale))',
    video: 'var(--vora-video-w)',
};

// A grid track can't be narrower than its minimum, so the dense size needs its
// own floor or every xs column would be held at the regular card minimum.
const MIN_WIDTH_VAR: Record<MediaCardSize, string> = {
    xs: 'calc(var(--vora-card-min-w-xs) * var(--vora-grid-scale))',
    sm: 'calc(var(--vora-card-min-w) * var(--vora-grid-scale))',
    md: 'calc(var(--vora-card-min-w) * var(--vora-grid-scale))',
    lg: 'calc(var(--vora-card-min-w) * var(--vora-grid-scale))',
    video: 'var(--vora-video-w)',
};

// The grid counterpart to MediaRow: same card metrics and the same section
// heading, laid out as a wrapping grid instead of a horizontal rail. Used by
// library, collection, watchlist, search and filmography pages so a poster is
// the same size whether it's in a row or a grid.
export default function MediaGrid({ title, subtitle, actions, size = 'md', children, className }: {
    title?: ReactNode;
    subtitle?: ReactNode;
    actions?: ReactNode;
    size?: MediaCardSize;
    children: ReactNode;
    className?: string;
}) {
    const fitted = `repeat(auto-fill, minmax(${MIN_WIDTH_VAR[size]}, ${WIDTH_VAR[size]}))`;
    return (
        <section className={className}>
            <SectionHeader title={title} subtitle={subtitle} actions={actions} underline />
            <div
                style={{
                    display: 'grid',
                    gap: 'var(--vora-card-gap)',
                    gridTemplateColumns: size === 'video' ? fitted : `var(--vora-grid-columns, ${fitted})`,
                }}
            >
                {children}
            </div>
        </section>
    );
}
