import { useLayoutEffect, useState, type RefObject } from 'react';
import type { PageSize } from './comicPages';

export function useViewSize(ref: RefObject<HTMLElement | null>): PageSize {
    const [size, setSize] = useState<PageSize>({ width: 0, height: 0 });
    useLayoutEffect(() => {
        const node = ref.current;
        if (!node) return;
        const measure = () => setSize(before => before.width === node.clientWidth && before.height === node.clientHeight
            ? before
            : { width: node.clientWidth, height: node.clientHeight });
        measure();
        if (typeof ResizeObserver === 'undefined') return;
        const observer = new ResizeObserver(measure);
        observer.observe(node);
        return () => observer.disconnect();
    }, [ref]);
    return size;
}
