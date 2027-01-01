import { useLayoutEffect, useRef } from 'react';
import IconButton from '../Client/Primitives/IconButton';
import { sizeOf, type ComicReaderPage, type PageSizes } from './comicPages';

interface ComicPageStripProps {
    pages: ComicReaderPage[];
    measured: PageSizes;
    current: number[];
    rightToLeft: boolean;
    onPick: (page: number) => void;
}

export default function ComicPageStrip({ pages, measured, current, rightToLeft, onPick }: ComicPageStripProps) {
    const listRef = useRef<HTMLDivElement>(null);
    const first = current[0];

    useLayoutEffect(() => {
        const list = listRef.current;
        const tile = list?.querySelector<HTMLElement>('[aria-current="page"]');
        if (!list || !tile) return;
        const listBox = list.getBoundingClientRect();
        const tileBox = tile.getBoundingClientRect();
        list.scrollLeft += tileBox.left - listBox.left - (listBox.width - tileBox.width) / 2;
    }, [first, rightToLeft]);

    return (
        <div ref={listRef} role="group" aria-label="Pages" dir={rightToLeft ? 'rtl' : 'ltr'} className="flex min-w-0 flex-1 gap-1 overflow-x-auto py-2 [scrollbar-width:none]">
            {pages.map((page, at) => {
                const size = sizeOf(pages, at, measured);
                const isCurrent = current.includes(at);
                return (
                    <IconButton
                        key={page.address}
                        type="button"
                        shape="square"
                        aria-label={`Go to page ${page.index + 1}`}
                        aria-current={isCurrent ? 'page' : undefined}
                        onClick={() => onPick(at)}
                        className={`shrink-0 flex-col gap-0.5! p-1 first:ms-auto last:me-auto ${isCurrent ? 'bg-[var(--vora-accent-soft)] text-[var(--vora-accent-text)]' : 'text-[var(--vora-text-muted)]'}`}
                    >
                        <img
                            src={page.thumbnailAddress}
                            alt=""
                            loading="lazy"
                            decoding="async"
                            fetchPriority="low"
                            draggable={false}
                            style={{ aspectRatio: `${size.width} / ${size.height}` }}
                            className="h-16 min-w-8 rounded-sm bg-[var(--vora-bg-sunken)] object-cover max-md:h-14"
                        />
                        <span className="text-xs tabular-nums">{page.index + 1}</span>
                    </IconButton>
                );
            })}
        </div>
    );
}
