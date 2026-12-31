import { useEffect, useState } from 'react';
import { roomAbove } from '../utils/topOfView';

export function useScrolledPast<T extends HTMLElement>() {
    const [element, setElement] = useState<T | null>(null);
    const [scrolledPast, setScrolledPast] = useState(false);

    useEffect(() => {
        if (!element || typeof IntersectionObserver === 'undefined') return;
        const scroller = element.closest('main');
        const observer = new IntersectionObserver(([entry]) => {
            setScrolledPast(!entry.isIntersecting && entry.boundingClientRect.bottom <= (entry.rootBounds?.top ?? 0) + 1);
        }, { root: scroller, rootMargin: `-${scroller ? roomAbove(scroller) : 0}px 0px 0px 0px` });
        observer.observe(element);
        return () => observer.disconnect();
    }, [element]);

    return [setElement, scrolledPast] as const;
}
