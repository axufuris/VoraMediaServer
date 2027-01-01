import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode, type RefObject } from 'react';
import { useLatestCallback } from '../../hooks/useLatestCallback';
import ComicPageImage from './ComicPageImage';
import { sizeOf, type ComicReaderPage, type PageSize, type PageSizes } from './comicPages';
import { columnWidth, pagesInView, pagesSeen, pageTops, placeAt, positionOf, readingPage, READING_LINE, type ColumnPlace } from './pageColumn';
import { scrollForShare, shareAt, TAP_ZOOM } from './pageFit';
import SpokenMark from './SpokenMark';
import type { PlacedText } from './useReadAloud';
import { usePageGestures, type ViewPoint } from './usePageGestures';

export interface PageJump {
    page: number;
    id: number;
}

interface ComicScrollViewProps {
    viewRef: RefObject<HTMLDivElement | null>;
    view: PageSize;
    pages: ComicReaderPage[];
    measured: PageSizes;
    jump: PageJump;
    zoom: number;
    onZoom: (zoom: number) => void;
    onTap: () => void;
    onPlace: (page: number, pagesSeen: number) => void;
    onMeasured: (page: number, size: PageSize) => void;
    onFailed?: (page: number) => void;
    ending: ReactNode;
    spoken?: PlacedText | null;
}

interface Hold {
    place: ColumnPlace;
    y: number;
    across: number;
    x: number;
}

const PAGES_BEHIND = 2;
const PAGES_AHEAD = 3;
const FOLLOWED_LINE = READING_LINE + 0.01;

export default function ComicScrollView({ viewRef, view, pages, measured, jump, zoom, onZoom, onTap, onPlace, onMeasured, onFailed, ending, spoken }: ComicScrollViewProps) {
    const width = columnWidth(view.width, zoom);
    const sizes = useMemo(() => pages.map((_, at) => sizeOf(pages, at, measured)), [pages, measured]);
    const tops = useMemo(() => pageTops(sizes, width), [sizes, width]);
    const [inView, setInView] = useState<[number, number]>([jump.page, jump.page]);
    const holdRef = useRef<Hold | null>(null);
    const pinnedRef = useRef<Hold | null>(null);
    const pinchRef = useRef<Hold | null>(null);
    const jumpedRef = useRef<number | null>(null);
    const report = useLatestCallback(onPlace);

    const holdAt = useCallback((at: ViewPoint): Hold => {
        const node = viewRef.current;
        return {
            place: placeAt(tops, (node?.scrollTop ?? 0) + at.y),
            y: at.y,
            across: shareAt(node?.scrollLeft ?? 0, at.x, width, view.width),
            x: at.x,
        };
    }, [viewRef, tops, width, view.width]);

    const zoomAt = (next: number, at: ViewPoint) => {
        if (next === zoom) return;
        pinnedRef.current = holdAt(at);
        onZoom(next);
    };

    usePageGestures(viewRef, {
        zoom,
        wheelZooms: false,
        canSwipe: false,
        hasEdges: false,
        onZoom: zoomAt,
        onPinchStart: at => { pinchRef.current = holdAt(at); },
        onPinch: (next, at) => {
            if (next === zoom || !pinchRef.current) return;
            pinnedRef.current = { ...pinchRef.current, x: at.x, y: at.y };
            onZoom(next);
        },
        onPinchEnd: () => { pinchRef.current = null; },
        onTurn: () => undefined,
        onTap,
        onDoubleTap: at => zoomAt(zoom > 1 ? 1 : TAP_ZOOM, at),
    });

    const settle = useCallback(() => {
        const node = viewRef.current;
        if (!node || view.height === 0) return;
        holdRef.current = holdAt({ x: view.width / 2, y: 0 });
        const [first, last] = pagesInView(tops, node.scrollTop, view.height);
        setInView(before => before[0] === first && before[1] === last ? before : [first, last]);
        report(readingPage(tops, node.scrollTop, view.height), pagesSeen(tops, node.scrollTop, view.height));
    }, [viewRef, view, tops, holdAt, report]);

    useLayoutEffect(() => {
        const node = viewRef.current;
        if (!node || view.height === 0) return;
        const hold = pinnedRef.current ?? holdRef.current;
        pinnedRef.current = null;
        if (jumpedRef.current !== jump.id) {
            jumpedRef.current = jump.id;
            node.scrollTop = tops[jump.page];
            node.scrollLeft = scrollForShare(0.5, view.width / 2, width, view.width);
        } else if (hold) {
            node.scrollTop = positionOf(tops, hold.place) - hold.y;
            node.scrollLeft = scrollForShare(hold.across, hold.x, width, view.width);
        }
        settle();
    }, [viewRef, view, tops, width, jump, settle]);

    useEffect(() => {
        const node = viewRef.current;
        if (!node) return;
        node.addEventListener('scroll', settle, { passive: true });
        return () => node.removeEventListener('scroll', settle);
    }, [viewRef, settle]);

    const follow = useCallback((mark: HTMLElement, behavior: ScrollBehavior) => {
        const node = viewRef.current;
        if (!node) return;
        const place = mark.getBoundingClientRect();
        const middle = place.top + place.height / 2 - node.getBoundingClientRect().top;
        node.scrollBy({ top: middle - node.clientHeight * FOLLOWED_LINE, behavior });
    }, [viewRef]);

    return (
        <div className="flex w-max min-w-full flex-col items-center [overflow-anchor:none]">
            {pages.map((page, at) => (
                <ComicPageImage
                    key={page.address}
                    page={page}
                    size={{ width, height: tops[at + 1] - tops[at] }}
                    wanted={at >= inView[0] - PAGES_BEHIND && at <= inView[1] + PAGES_AHEAD}
                    onMeasured={size => onMeasured(at, size)}
                    onFailed={onFailed}
                >
                    {spoken?.page === at && <SpokenMark place={spoken} onShown={follow} />}
                </ComicPageImage>
            ))}
            <div style={{ width: view.width }} className="sticky left-0">{ending}</div>
        </div>
    );
}
