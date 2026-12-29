import { useLayoutEffect, useRef, type RefObject } from 'react';
import { usePlayerCoversPage } from '../contexts/playerCover';
import { focusStrayedToPlayer, isUnderFullPlayer } from '../utils/playerLayer';

function focusBackInto(dialog: HTMLElement, lastFocused: HTMLElement | null) {
    if (!focusStrayedToPlayer(document.activeElement)) return;
    if (lastFocused && lastFocused.isConnected && dialog.contains(lastFocused)) {
        lastFocused.focus({ preventScroll: true });
        return;
    }
    if (!dialog.hasAttribute('tabindex')) {
        dialog.setAttribute('tabindex', '-1');
        dialog.addEventListener('blur', () => dialog.removeAttribute('tabindex'), { once: true });
    }
    dialog.focus({ preventScroll: true });
}

export function useInertUnderFullPlayer(dialogRef: RefObject<HTMLElement | null>, layerRef: RefObject<HTMLElement | null>, shown = true) {
    const covered = usePlayerCoversPage();
    const lastFocusedRef = useRef<HTMLElement | null>(null);
    const wasUnderRef = useRef(false);

    useLayoutEffect(() => {
        const layer = layerRef.current ?? dialogRef.current;
        if (!shown || !layer) return;
        const focused = document.activeElement;
        if (focused instanceof HTMLElement && layer.contains(focused)) lastFocusedRef.current = focused;
        const remember = (e: FocusEvent) => {
            if (e.target instanceof HTMLElement) lastFocusedRef.current = e.target;
        };
        layer.addEventListener('focusin', remember);
        return () => layer.removeEventListener('focusin', remember);
    }, [dialogRef, layerRef, shown]);

    useLayoutEffect(() => {
        const dialog = dialogRef.current;
        if (!shown || !dialog) {
            wasUnderRef.current = false;
            return;
        }
        const under = covered && isUnderFullPlayer(dialog);
        const wasUnder = wasUnderRef.current;
        wasUnderRef.current = under;
        (layerRef.current ?? dialog).toggleAttribute('inert', under);
        if (under) dialog.removeAttribute('aria-modal');
        else dialog.setAttribute('aria-modal', 'true');
        if (wasUnder && !under) focusBackInto(dialog, lastFocusedRef.current);
    }, [dialogRef, layerRef, shown, covered]);
}
