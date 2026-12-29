import { useEffect, useState, type RefObject } from 'react';
import { keepFocusInside, keepTabInside, layerHoldingFocusOutside } from '../utils/focusTrap';
import { isUnderFullPlayer } from '../utils/playerLayer';
import { isStackedModal, topModalCard } from './useModalEscape';

export interface FocusOrigin {
    opener: Element | null;
    fallbacks: HTMLElement[];
}

const focusableSelector = 'a[href], button, input, select, textarea, iframe, summary, [contenteditable]:not([contenteditable="false"]), [tabindex]';

function coveredByOtherModal(root: HTMLElement): boolean {
    const top = topModalCard();
    if (top !== null && !top.contains(root)) return true;
    const dialog = document.querySelector('[data-vora-dialog-host] [aria-modal="true"]');
    return dialog !== null && !dialog.contains(root);
}

function focusIsInLayerOutsideStack(root: HTMLElement): boolean {
    const layer = layerHoldingFocusOutside(root);
    return layer !== null && !isStackedModal(layer);
}

function holdsFocus(root: HTMLElement | null): root is HTMLElement {
    return root !== null
        && root.isConnected
        && root.closest('[inert]') === null
        && !isUnderFullPlayer(root)
        && !focusIsInLayerOutsideStack(root)
        && !coveredByOtherModal(root);
}

export function useFocusTrap(rootRef: RefObject<HTMLElement | null>, active: boolean) {
    useEffect(() => {
        if (!active) return;
        const onKeyDown = (e: KeyboardEvent) => {
            const root = rootRef.current;
            if (e.key !== 'Tab' || e.defaultPrevented || !holdsFocus(root)) return;
            keepTabInside(root, e);
        };
        const onFocusIn = (e: FocusEvent) => {
            const root = rootRef.current;
            if (holdsFocus(root)) keepFocusInside(root, e);
        };
        window.addEventListener('keydown', onKeyDown);
        document.addEventListener('focusin', onFocusIn);
        return () => {
            window.removeEventListener('keydown', onKeyDown);
            document.removeEventListener('focusin', onFocusIn);
        };
    }, [rootRef, active]);
}

export function focusOriginOf(opener: Element | null): FocusOrigin {
    const fallbacks: HTMLElement[] = [];
    for (let node = opener?.parentElement ?? null; node !== null && node !== document.body; node = node.parentElement) {
        if (node.matches(focusableSelector)) fallbacks.push(node);
    }
    return { opener, fallbacks };
}

const mayTakeFocus = (element: Element | null): element is HTMLElement =>
    element instanceof HTMLElement && element !== document.body && element.isConnected && element.closest('[inert]') === null;

export function returnFocusTo(origin: FocusOrigin) {
    const focused = document.activeElement;
    if (focused !== null && focused !== document.body) return;
    for (const candidate of [origin.opener, ...origin.fallbacks]) {
        if (!mayTakeFocus(candidate)) continue;
        candidate.focus({ preventScroll: true });
        if (document.activeElement === candidate) return;
    }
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
