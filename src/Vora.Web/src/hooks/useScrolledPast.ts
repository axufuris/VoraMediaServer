import { useEffect, useState } from 'react';

export function useScrolledPast<T extends HTMLElement>() {
    const [element, setElement] = useState<T | null>(null);
    const [scrolledPast, setScrolledPast] = useState(false);

    useEffect(() => {
        if (!element || typeof IntersectionObserver === 'undefined') return;
        const observer = new IntersectionObserver(([entry]) => {
            setScrolledPast(!entry.isIntersecting && entry.boundingClientRect.bottom <= (entry.rootBounds?.top ?? 0) + 1);
        }, { root: element.closest('main') });
        observer.observe(element);
        return () => observer.disconnect();
    }, [element]);

    return [setElement, scrolledPast] as const;
}
