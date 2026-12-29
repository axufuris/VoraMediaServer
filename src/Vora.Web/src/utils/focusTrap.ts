const tabbableSelector = [
    'a[href]',
    'button:not(:disabled)',
    'input:not(:disabled):not([type="hidden"])',
    'select:not(:disabled)',
    'textarea:not(:disabled)',
    'iframe',
    'summary',
    '[contenteditable]:not([contenteditable="false"])',
    '[tabindex]',
].join(', ');

export function tabbablesIn(root: HTMLElement): HTMLElement[] {
    return Array.from(root.querySelectorAll<HTMLElement>('*'))
        .filter(element => element.matches(tabbableSelector) && element.tabIndex >= 0 && element.closest('[inert]') === null);
}

export function keepTabInside(root: HTMLElement, event: KeyboardEvent): void {
    if (event.key !== 'Tab' || event.defaultPrevented) return;
    const tabbables = tabbablesIn(root);
    event.preventDefault();
    if (tabbables.length === 0) {
        root.focus({ preventScroll: true });
        return;
    }
    const first = tabbables[0];
    const last = tabbables[tabbables.length - 1];
    const at = document.activeElement instanceof HTMLElement ? tabbables.indexOf(document.activeElement) : -1;
    const next = at === -1
        ? (event.shiftKey ? last : first)
        : tabbables[(at + (event.shiftKey ? tabbables.length - 1 : 1)) % tabbables.length];
    next.focus({ preventScroll: true });
}

export function focusIsInOtherModal(root: HTMLElement): boolean {
    const focused = document.activeElement;
    const modal = focused instanceof Element ? focused.closest('[aria-modal="true"]') : null;
    return modal !== null && !modal.contains(root);
}
