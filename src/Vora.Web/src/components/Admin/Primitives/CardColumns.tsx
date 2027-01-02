import { useEffect, useLayoutEffect, useRef, type ReactNode } from 'react';
import { columnsThatFit, placeCards } from './cardPlacement';

const CARD_WIDTH_REM = 48;
const GAP = 24;

interface CardColumnsProps {
    children: ReactNode;
    /** Stretch the last card of each column so they end level. Off for lists whose cards open and close. */
    levelEnds?: boolean;
}

interface Placement {
    cards: HTMLElement[];
    columns: number;
    columnOf: number[];
}

/**
 * Cards side by side, as many as fit, each right under the one above it in its column. The cards are this
 * element's own children in the page, so a component that draws several cards, or none, works too.
 */
export default function CardColumns({ children, levelEnds = true }: CardColumnsProps) {
    const box = useRef<HTMLDivElement>(null);
    const placement = useRef<Placement | null>(null);
    const inUse = useRef(false);

    const arrange = () => {
        const element = box.current;
        if (!element) return;
        const all = Array.from(element.children).filter(child => child instanceof HTMLElement);
        all.forEach(card => { card.style.minHeight = ''; });
        const cards = all.filter(card => card.offsetHeight > 0);
        const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
        const columns = columnsThatFit(element.clientWidth, CARD_WIDTH_REM * rem, GAP, cards.length);
        element.style.gridTemplateColumns = `repeat(${columns}, minmax(0, 1fr))`;
        cards.forEach(card => { card.style.gridColumn = '1'; });
        const heights = cards.map(card => card.getBoundingClientRect().height);

        const last = placement.current;
        const sameCards = last !== null && last.columns === columns && last.cards.length === cards.length && cards.every((card, i) => card === last.cards[i]);
        const columnOf = inUse.current && sameCards ? last.columnOf : placeCards(heights.map(height => height + GAP), columns);
        placement.current = { cards, columns, columnOf };

        const ends = Array<number>(columns).fill(0);
        const lastIn = Array<number>(columns).fill(-1);
        cards.forEach((card, i) => {
            const column = columnOf[i];
            card.style.gridRow = '1';
            card.style.gridColumn = String(column + 1);
            card.style.marginTop = `${ends[column]}px`;
            ends[column] += heights[i] + GAP;
            lastIn[column] = i;
        });
        if (!levelEnds || columns === 1) return;
        const bottom = Math.max(...ends);
        lastIn.forEach((i, column) => {
            if (i >= 0) cards[i].style.minHeight = `${heights[i] + bottom - ends[column]}px`;
        });
    };

    useLayoutEffect(arrange);

    useEffect(() => {
        const element = box.current;
        if (!element || typeof ResizeObserver === 'undefined') return;
        const sizes = new ResizeObserver(() => arrange());
        const watch = () => {
            sizes.disconnect();
            sizes.observe(element);
            for (const card of element.children) {
                sizes.observe(card);
                for (const part of card.children) sizes.observe(part);
            }
        };
        watch();
        const contents = new MutationObserver(watch);
        contents.observe(element, { childList: true, subtree: true });
        return () => {
            sizes.disconnect();
            contents.disconnect();
        };
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [levelEnds]);

    const markInUse = () => { inUse.current = true; };

    return (
        <div ref={box} className="grid items-start gap-x-6" onPointerDownCapture={markInUse} onKeyDownCapture={markInUse}>
            {children}
        </div>
    );
}
