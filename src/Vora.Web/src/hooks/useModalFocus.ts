import { useEffect, useState, type RefObject } from 'react';
import { focusIsInOtherModal, keepTabInside } from '../utils/focusTrap';

export function useFocusTrap(rootRef: RefObject<HTMLElement | null>, active: boolean) {
    useEffect(() => {
        if (!active) return;
        const onKeyDown = (e: KeyboardEvent) => {
            const root = rootRef.current;
            if (e.key !== 'Tab' || e.defaultPrevented || !root || root.closest('[inert]') !== null || focusIsInOtherModal(root)) return;
            keepTabInside(root, e);
        };
        window.addEventListener('keydown', onKeyDown);
        return () => window.removeEventListener('keydown', onKeyDown);
    }, [rootRef, active]);
}

export function returnFocusTo(opener: Element | null) {
    const focused = document.activeElement;
    if (focused !== null && focused !== document.body) return;
    if (opener instanceof HTMLElement && opener !== document.body && opener.isConnected) opener.focus({ preventScroll: true });
}

export function useFocusReturn() {
    const [opener] = useState(() => document.activeElement);
    useEffect(() => () => returnFocusTo(opener), [opener]);
}
