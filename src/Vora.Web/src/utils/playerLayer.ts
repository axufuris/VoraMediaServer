const fullPlayer = '[data-vora-full-player]';
const overPlayer = '[data-vora-over-player]';

export function isUnderFullPlayer(element: Element): boolean {
    return element.closest(`${fullPlayer}, ${overPlayer}`) === null && document.querySelector(fullPlayer) !== null;
}

export function modalAbovePlayer(): boolean {
    return Array.from(document.querySelectorAll('[aria-modal="true"]')).some(modal => !isUnderFullPlayer(modal));
}
