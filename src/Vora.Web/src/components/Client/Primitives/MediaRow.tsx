import { useRef, type ReactNode } from 'react';
import SectionHeader from './SectionHeader';
import IconButton from './IconButton';
import { rowView } from '../../../utils/revealInRow';

export type MediaRowVariant = 'page' | 'section';

interface MediaRowProps {
    title?: ReactNode;
    subtitle?: ReactNode;
    moreHref?: string;
    onMore?: () => void;
    actions?: ReactNode;
    variant?: MediaRowVariant;
    children: ReactNode;
    className?: string;
    // Names the row so Back can put its sideways scroll back. A plain-text
    // title names it by default.
    rowKey?: string;
    // The apps' rows are swiped or moved through with a remote, so their preview has none.
    hasArrows?: boolean;
}

// The single horizontal rail used by every scrolling row in the client: home
// smart lists, Continue Watching, discover rows, recommendations, seasons, cast
// and extras. `page` sits directly on a page canvas and owns its own gutter;
// `section` sits inside a block that already has padding and gets an underlined
// header instead.
export default function MediaRow({
    title, subtitle, moreHref, onMore, actions,
    variant = 'page', children, className, rowKey, hasArrows = true,
}: MediaRowProps) {
    const scrollerRef = useRef<HTMLDivElement | null>(null);

    const scrollByPage = (direction: 1 | -1) => {
        const el = scrollerRef.current;
        if (!el) return;
        el.scrollBy({ left: direction * Math.round(rowView(el).width * 0.85), behavior: 'smooth' });
    };

    const isPage = variant === 'page';
    // A row with nothing to label carries no header at all — including no
    // scroll arrows, which would otherwise float alone above the cards.
    const hasHeader = title !== undefined || subtitle !== undefined || actions !== undefined;

    const rowActions = !hasHeader ? undefined : (
        <>
            {hasArrows && <IconButton
                type="button"
                aria-label="Scroll left"
                onClick={() => scrollByPage(-1)}
                className="hidden p-2 md:inline-flex"
                style={{ color: 'var(--vora-text-muted)' }}
            >
                <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><polyline points="15 18 9 12 15 6" /></svg>
            </IconButton>}
            {hasArrows && <IconButton
                type="button"
                aria-label="Scroll right"
                onClick={() => scrollByPage(1)}
                className="hidden p-2 md:inline-flex"
                style={{ color: 'var(--vora-text-muted)' }}
            >
                <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><polyline points="9 18 15 12 9 6" /></svg>
            </IconButton>}
            {(moreHref || onMore) && (
                <a
                    href={moreHref ?? '#'}
                    onClick={(e) => { if (onMore) { e.preventDefault(); onMore(); } }}
                    className="ml-1 cursor-pointer text-xs font-medium"
                    style={{ color: 'var(--vora-text-muted)' }}
                >
                    View all →
                </a>
            )}
            {actions}
        </>
    );

    return (
        <section
            className={className}
            style={isPage ? { paddingInline: 'var(--vora-row-gutter)' } : undefined}
        >
            <SectionHeader title={title} subtitle={subtitle} actions={rowActions} underline={!isPage} />
            {/* A focused card's outline reaches 4px past its picture. The
                scroller clips on every side, so it keeps that much room inside
                its edges and takes it back with negative margins: the cards
                stay put and the outline is drawn whole. */}
            <div
                ref={scrollerRef}
                data-nav-row={rowKey ?? (typeof title === 'string' ? title : undefined)}
                className="vora-row-under-nav -mr-1 -mt-1 flex overflow-x-auto pr-1 pt-1 pb-2 [--row-lead:0.25rem]"
                style={{ gap: 'var(--vora-row-spacing, var(--vora-card-gap))', scrollSnapType: 'x mandatory', scrollPaddingRight: '0.25rem', scrollbarWidth: 'none' }}
            >
                {children}
            </div>
        </section>
    );
}

// Every direct child of a MediaRow scroller goes through this so snap alignment
// and shrink behaviour are identical across rows.
export function MediaRowItem({ children }: { children: ReactNode }) {
    return <div style={{ scrollSnapAlign: 'start', flex: 'none' }}>{children}</div>;
}
