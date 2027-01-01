import { useCallback, useEffect, useRef, useState, type PointerEvent, type RefObject } from 'react';

const HIDE_AFTER_MS = 3000;
const STILL_PX = 12;

interface ReaderBars {
    shown: boolean;
    show: () => void;
    hide: () => void;
    toggle: () => void;
    onPointerMove: (event: PointerEvent) => void;
}

export function useReaderBars(rootRef: RefObject<HTMLElement | null>): ReaderBars {
    const [shown, setShown] = useState(true);
    const timer = useRef(0);
    const pointer = useRef({ x: 0, y: 0 });
    const hiddenAt = useRef<{ x: number; y: number } | null>(null);

    const hide = useCallback(() => {
        window.clearTimeout(timer.current);
        hiddenAt.current = pointer.current;
        setShown(false);
    }, []);

    const hideLater = useCallback(() => {
        window.clearTimeout(timer.current);
        timer.current = window.setTimeout(function wait() {
            const inUse = rootRef.current?.querySelector('[data-reader-bar]:hover, [data-reader-bar] :focus-visible');
            if (inUse) timer.current = window.setTimeout(wait, HIDE_AFTER_MS);
            else hide();
        }, HIDE_AFTER_MS);
    }, [rootRef, hide]);

    const show = useCallback(() => {
        hiddenAt.current = null;
        setShown(true);
        hideLater();
    }, [hideLater]);

    useEffect(() => {
        hideLater();
        return () => window.clearTimeout(timer.current);
    }, [hideLater]);

    const onPointerMove = useCallback((event: PointerEvent) => {
        if (event.pointerType !== 'mouse') return;
        pointer.current = { x: event.clientX, y: event.clientY };
        const from = hiddenAt.current;
        if (from && Math.hypot(from.x - event.clientX, from.y - event.clientY) < STILL_PX) return;
        show();
    }, [show]);

    const toggle = useCallback(() => (shown ? hide() : show()), [shown, hide, show]);

    return { shown, show, hide, toggle, onPointerMove };
}
