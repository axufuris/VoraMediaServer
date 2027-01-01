import { useLayoutEffect, useRef, type RefObject } from 'react';
import ComicPageImage from './ComicPageImage';
import { sizeOf, type ComicReaderPage, type PageSize, type PageSizes } from './comicPages';
import { fitPages, fitsInside, scrollForShare, shareAt, TAP_ZOOM, type PageFit } from './pageFit';
import SpokenMark from './SpokenMark';
import type { PlacedText } from './useReadAloud';
import { usePageGestures, type TurnSide, type ViewPoint } from './usePageGestures';

interface ComicPageViewProps {
    viewRef: RefObject<HTMLDivElement | null>;
    view: PageSize;
    pages: ComicReaderPage[];
    spread: number[];
    measured: PageSizes;
    fit: PageFit;
    rightToLeft: boolean;
    zoom: number;
    onZoom: (zoom: number) => void;
    onTurn: (side: TurnSide) => void;
    onTap: () => void;
    onMeasured: (page: number, size: PageSize) => void;
    onFailed?: (page: number) => void;
    spoken?: PlacedText | null;
}

interface Anchor {
    at: ViewPoint;
    across: number;
    down: number;
}

interface Shown {
    spread: string;
    content: PageSize;
    view: PageSize;
}

export default function ComicPageView({ viewRef, view, pages, spread, measured, fit, rightToLeft, zoom, onZoom, onTurn, onTap, onMeasured, onFailed, spoken }: ComicPageViewProps) {
    const anchorRef = useRef<Anchor | null>(null);
    const pinchRef = useRef<Anchor | null>(null);
    const shownRef = useRef<Shown | null>(null);

    const sizes = spread.map(page => sizeOf(pages, page, measured));
    const fitted = fitPages(sizes, fit, view);
    const width = fitted.width * zoom;
    const height = fitted.height * zoom;
    const inOrder = rightToLeft ? [...spread].reverse() : spread;
    const spreadKey = `${spread.join('-')}${rightToLeft ? 'r' : 'l'}${fit}`;

    const anchorAt = (at: ViewPoint): Anchor => {
        const node = viewRef.current;
        return {
            at,
            across: shareAt(node?.scrollLeft ?? 0, at.x, width, view.width),
            down: shareAt(node?.scrollTop ?? 0, at.y, height, view.height),
        };
    };
    const zoomAt = (next: number, at: ViewPoint) => {
        if (next === zoom) return;
        anchorRef.current = anchorAt(at);
        onZoom(next);
    };

    usePageGestures(viewRef, {
        zoom,
        wheelZooms: fitsInside(fitted, view),
        canSwipe: zoom === 1 && fitted.width <= view.width + 1,
        hasEdges: true,
        onZoom: zoomAt,
        onPinchStart: at => { pinchRef.current = anchorAt(at); },
        onPinch: (next, at) => {
            if (next === zoom || !pinchRef.current) return;
            anchorRef.current = { ...pinchRef.current, at };
            onZoom(next);
        },
        onPinchEnd: () => { pinchRef.current = null; },
        onTurn,
        onTap,
        onDoubleTap: at => zoomAt(zoom > 1 ? 1 : TAP_ZOOM, at),
    });

    useLayoutEffect(() => {
        const node = viewRef.current;
        if (!node || view.width === 0) return;
        const before = shownRef.current;
        const content = { width, height };
        shownRef.current = { spread: spreadKey, content, view };
        if (before?.spread !== spreadKey) {
            node.scrollTop = 0;
            node.scrollLeft = rightToLeft ? node.scrollWidth : 0;
            return;
        }
        const middle = { x: before.view.width / 2, y: before.view.height / 2 };
        const anchor = anchorRef.current ?? {
            at: { x: view.width / 2, y: view.height / 2 },
            across: shareAt(node.scrollLeft, middle.x, before.content.width, before.view.width),
            down: shareAt(node.scrollTop, middle.y, before.content.height, before.view.height),
        };
        anchorRef.current = null;
        node.scrollLeft = scrollForShare(anchor.across, anchor.at.x, width, view.width);
        node.scrollTop = scrollForShare(anchor.down, anchor.at.y, height, view.height);
    }, [viewRef, spreadKey, width, height, view, rightToLeft]);

    return (
        <div className="flex min-h-full w-max min-w-full items-center justify-center">
            {inOrder.map(page => {
                const size = sizeOf(pages, page, measured);
                return (
                    <ComicPageImage
                        key={pages[page].address}
                        page={pages[page]}
                        size={{ width: height * size.width / size.height, height }}
                        onMeasured={found => onMeasured(page, found)}
                        onFailed={onFailed}
                    >
                        {spoken?.page === page && <SpokenMark place={spoken} />}
                    </ComicPageImage>
                );
            })}
        </div>
    );
}
