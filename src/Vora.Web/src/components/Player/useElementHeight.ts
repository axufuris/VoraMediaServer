import { useCallback, useEffect, useRef, useState } from 'react';

export function useElementHeight<T extends HTMLElement>(): [(node: T | null) => void, number] {
    const [height, setHeight] = useState(0);
    const observer = useRef<ResizeObserver | null>(null);

    const ref = useCallback((node: T | null) => {
        observer.current?.disconnect();
        observer.current = null;
        if (!node) {
            setHeight(0);
            return;
        }
        setHeight(node.getBoundingClientRect().height);
        if (typeof ResizeObserver === 'undefined') return;
        observer.current = new ResizeObserver(() => setHeight(node.getBoundingClientRect().height));
        observer.current.observe(node);
    }, []);

    useEffect(() => () => observer.current?.disconnect(), []);

    return [ref, height];
}
