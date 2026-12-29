import { useEffect, useState, type RefObject } from 'react';
import { focusIsInOtherModal, keepTabInside } from '../utils/focusTrap';
import { topModalCard } from './useModalEscape';

export interface FocusOrigin {
    opener: Element | null;
    fallbacks: HTMLElement[];
}

const focusableSelector = 'a[href], button, input, select, textarea, iframe, summary, [contenteditable]:not([contenteditable="false"]), [tabindex]';

function coveredByOtherModal(root: HTMLElement): boolean {
    const top = topModalCard();
    return top !== null && !top.contains(root);
}

export function useFocusTrap(rootRef: RefObject<HTMLElement | null>, active: boolean) {
    useEffect(() => {
        if (!active) return;
        const onKeyDown = (e: KeyboardEvent) => {
            const root = rootRef.current;
            if (e.key !== 'Tab' || e.defaultPrevented || !root || root.closest('[inert]') !== null || focusIsInOtherModal(root) || coveredByOtherModal(root)) return;
            keepTabInside(root, e);
        };
        window.addEventListener('keydown', onKeyDown);
        return () => window.removeEventListener('keydown', onKeyDown);
    }, [rootRef, active]);
}

export function focusOriginOf(opener: Element | null): FocusOrigin {
    const fallbacks: HTMLElement[] = [];
    for (let node = opener?.parentElement ?? null; node !== null && node !== document.body; node = node.parentElement) {
        if (node.matches(focusableSelector)) fallbacks.push(node);
    }
    return { opener, fallbacks };
}

const canTakeFocus = (element: Element | null): element is HTMLElement =>
    element instanceof HTMLElement && element !== document.body && element.isConnected && element.closest('[inert]') === null;

export function returnFocusTo(origin: FocusOrigin) {
    const focused = document.activeElement;
    if (focused !== null && focused !== document.body) return;
    [origin.opener, ...origin.fallbacks].find(canTakeFocus)?.focus({ preventScroll: true });
}

export function useFocusReturn(open: boolean) {
    const [origin, setOrigin] = useState<FocusOrigin | null>(() => open ? focusOriginOf(document.activeElement) : null);
    const [wasOpen, setWasOpen] = useState(open);
    if (open !== wasOpen) {
        setWasOpen(open);
        setOrigin(open ? focusOriginOf(document.activeElement) : null);
    }
    useEffect(() => {
        if (!open || origin === null) return;
        return () => returnFocusTo(origin);
    }, [open, origin]);
}
