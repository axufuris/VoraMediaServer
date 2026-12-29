const fullPlayer = '[data-vora-full-player]';
const overPlayer = '[data-vora-over-player]';
const anyPlayer = '[data-vora-player], [data-vora-full-player]';

export function isUnderFullPlayer(element: Element): boolean {
    return element.closest(`${fullPlayer}, ${overPlayer}`) === null && document.querySelector(fullPlayer) !== null;
}

export function modalAbovePlayer(): boolean {
    return Array.from(document.querySelectorAll('[aria-modal="true"]')).some(modal => !isUnderFullPlayer(modal));
}

export function focusStrayedToPlayer(focused: Element | null): boolean {
    return focused === null || focused === document.body || focused.closest(anyPlayer) !== null;
}
