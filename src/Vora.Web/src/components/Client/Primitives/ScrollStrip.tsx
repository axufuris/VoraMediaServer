import { useCallback, useEffect, useRef, useState, type HTMLAttributes, type PointerEvent, type Ref } from 'react';
import { rowView } from '../../../utils/revealInRow';
import { prefersReducedMotion } from '../../../utils/reducedMotion';
import IconButton from './IconButton';

interface ScrollStripProps extends HTMLAttributes<HTMLDivElement> {
    ref?: Ref<HTMLDivElement>;
    /** On the box around the row, where it sits in the page. `className` is the row's own. */
    boxClassName?: string;
}

/** Less than this past an edge is rounding, not another tab. */
const SLACK = 4;

/** A finger that moves less than this is still a tap. */
const TAP_SLOP = 10;

/** A row of tabs or chips that scrolls sideways, with an arrow at each end that has more of it past the edge. */
export default function ScrollStrip({ ref, boxClassName, className, children, ...row }: ScrollStripProps) {
    const rowRef = useRef<HTMLDivElement | null>(null);
    const draggedRef = useRef(false);
    const [more, setMore] = useState({ before: false, after: false });

    const measure = useCallback(() => {
        const el = rowRef.current;
        if (!el) return;
        const before = el.scrollLeft > SLACK;
        const after = el.scrollLeft + el.clientWidth < el.scrollWidth - SLACK;
        setMore(last => last.before === before && last.after === after ? last : { before, after });
    }, []);

    useEffect(() => {
        measure();
        if (!rowRef.current) return;
        const size = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(measure);
        size?.observe(rowRef.current);
        // A tab that comes, goes or is renamed moves the end of the row, not its box.
        const tabs = new MutationObserver(measure);
        tabs.observe(rowRef.current, { childList: true, characterData: true, subtree: true });
        return () => { size?.disconnect(); tabs.disconnect(); };
    }, [measure]);

    const attach = useCallback((el: HTMLDivElement | null) => {
        rowRef.current = el;
        if (typeof ref === 'function') ref(el);
        else if (ref) ref.current = el;
    }, [ref]);

    const scroll = (direction: 1 | -1) => {
        const el = rowRef.current;
        el?.scrollBy({ left: direction * Math.round(rowView(el).width * 0.7), behavior: prefersReducedMotion() ? 'auto' : 'smooth' });
    };

    // The arrow lies over the row, so a finger that lands on it would otherwise have nothing to drag.
    // The window hears the rest of the drag, because the arrow goes away at the end of the row.
    const startDrag = (down: PointerEvent) => {
        draggedRef.current = false;
        const el = rowRef.current;
        if (!el || down.pointerType === 'mouse') return;
        const from = el.scrollLeft;
        const over = new AbortController();
        const mine = (handle: (event: globalThis.PointerEvent) => void) => (event: globalThis.PointerEvent) => {
            if (event.pointerId === down.pointerId) handle(event);
        };
        window.addEventListener('pointermove', mine(event => {
            const moved = down.clientX - event.clientX;
            if (Math.abs(moved) > TAP_SLOP) draggedRef.current = true;
            if (draggedRef.current) el.scrollLeft = from + moved;
        }), { signal: over.signal });
        window.addEventListener('pointerup', mine(() => over.abort()), { signal: over.signal });
        window.addEventListener('pointercancel', mine(() => over.abort()), { signal: over.signal });
    };

    // The arrows are for a finger or a mouse. The keys and a screen reader reach every tab without them.
    const arrow = (direction: 1 | -1) => (
        <IconButton
            type="button"
            surface="raised"
            tabIndex={-1}
            aria-hidden="true"
            data-more={direction < 0 ? 'before' : 'after'}
            onPointerDown={startDrag}
            onClick={() => { if (!draggedRef.current) scroll(direction); }}
            className={`vora-more-arrow ${direction < 0 ? 'left-0' : 'right-0'}`}
        >
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round"><polyline points={direction < 0 ? '15 18 9 12 15 6' : '9 18 15 12 9 6'} /></svg>
        </IconButton>
    );

    return (
        <div className={`relative min-w-0 ${boxClassName ?? ''}`}>
            <div
                {...row}
                ref={attach}
                onScroll={measure}
                data-more-before={more.before || undefined}
                data-more-after={more.after || undefined}
                className={`vora-scroll-strip ${className ?? ''}`}
            >
                {children}
            </div>
            {more.before && arrow(-1)}
            {more.after && arrow(1)}
        </div>
    );
}
