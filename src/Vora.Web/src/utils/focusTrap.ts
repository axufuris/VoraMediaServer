const tabbableSelector = [
    'a[href]',
    'button',
    'input:not([type="hidden"])',
    'select',
    'textarea',
    'iframe',
    'audio[controls]',
    'video[controls]',
    'summary',
    '[contenteditable]:not([contenteditable="false"])',
    '[tabindex]',
].join(', ');

const focusSentinel = '[data-focus-sentinel]';

const appScope = '#root, [data-vora-portal], [data-vora-dialog-host]';

function summaryOf(details: Element): Element | undefined {
    return Array.from(details.children).find(child => child.tagName === 'SUMMARY');
}

function tabOrderOf(element: HTMLElement): number {
    if (element.hasAttribute('tabindex')) return element.tabIndex;
    if (element.matches('audio[controls], video[controls]')) return 0;
    if (element.tagName === 'SUMMARY') return element.parentElement?.tagName === 'DETAILS' && summaryOf(element.parentElement) === element ? 0 : -1;
    return element.tabIndex;
}

function insideClosedDetails(element: HTMLElement): boolean {
    for (let details = element.closest('details'); details !== null; details = details.parentElement?.closest('details') ?? null) {
        if (details.open) continue;
        const summary = summaryOf(details);
        if (summary === undefined || !summary.contains(element)) return true;
    }
    return false;
}

function isRendered(element: HTMLElement, displayed: Map<Element, boolean>): boolean {
    if (element.closest('[hidden]') !== null || insideClosedDetails(element)) return false;
    const visibility = getComputedStyle(element).visibility;
    if (visibility === 'hidden' || visibility === 'collapse') return false;
    const path: Element[] = [];
    let shown = true;
    for (let node: Element | null = element; node !== null; node = node.parentElement) {
        const known = displayed.get(node);
        if (known !== undefined) {
            shown = known;
            break;
        }
        path.push(node);
        if (getComputedStyle(node).display === 'none') {
            shown = false;
            break;
        }
    }
    path.forEach(node => displayed.set(node, shown));
    return shown;
}

function namedRadio(element: Element): HTMLInputElement | null {
    return element instanceof HTMLInputElement && element.type === 'radio' && element.name !== '' ? element : null;
}

function sameRadioGroup(a: HTMLInputElement, b: HTMLInputElement): boolean {
    return a.name === b.name && a.form === b.form;
}

function oneStopPerRadioGroup(elements: HTMLElement[]): HTMLElement[] {
    return elements.filter(element => {
        const radio = namedRadio(element);
        if (radio === null) return true;
        const group = elements.map(namedRadio).filter((other): other is HTMLInputElement => other !== null && sameRadioGroup(other, radio));
        const stop = group.find(other => other.checked) ?? group[0];
        return stop === radio;
    });
}

export function tabbablesIn(root: HTMLElement): HTMLElement[] {
    const displayed = new Map<Element, boolean>();
    const stops = oneStopPerRadioGroup(Array.from(root.querySelectorAll<HTMLElement>(tabbableSelector))
        .filter(element => tabOrderOf(element) >= 0
            && !element.matches(':disabled')
            && !element.matches(focusSentinel)
            && element.closest('[inert]') === null
            && isRendered(element, displayed)));
    const ordered = stops.filter(element => tabOrderOf(element) > 0).sort((a, b) => tabOrderOf(a) - tabOrderOf(b));
    return [...ordered, ...stops.filter(element => tabOrderOf(element) === 0)];
}

function stopIndexOf(tabbables: HTMLElement[], focused: Element | null): number {
    if (!(focused instanceof HTMLElement)) return -1;
    const at = tabbables.indexOf(focused);
    if (at !== -1) return at;
    const radio = namedRadio(focused);
    if (radio === null) return -1;
    return tabbables.findIndex(element => {
        const other = namedRadio(element);
        return other !== null && sameRadioGroup(other, radio);
    });
}

const segmentedInputTypes = new Set(['date', 'time', 'datetime-local', 'month', 'week']);

const movesThroughItsOwnParts = (element: Element): boolean =>
    element instanceof HTMLInputElement && segmentedInputTypes.has(element.type);

let tabbingBackward = false;
let passage: Element | null = null;

export function passesFocusOn(element: Element): boolean {
    return passage === element;
}

function entryOf(root: HTMLElement, stop: HTMLElement, backward: boolean): HTMLElement {
    const radio = namedRadio(stop);
    if (radio === null || !backward) return stop;
    const displayed = new Map<Element, boolean>();
    const group = Array.from(root.querySelectorAll<HTMLInputElement>('input[type="radio"]'))
        .filter(other => sameRadioGroup(other, radio) && !other.matches(':disabled') && other.closest('[inert]') === null && isRendered(other, displayed));
    return group.some(other => other.checked) ? stop : group[group.length - 1] ?? stop;
}

function sentinelAfter(root: HTMLElement, element: HTMLElement): HTMLElement | undefined {
    return Array.from(root.querySelectorAll<HTMLElement>(focusSentinel))
        .find(sentinel => (element.compareDocumentPosition(sentinel) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0);
}

function enterFrameFromItsEnd(root: HTMLElement, frame: HTMLElement): boolean {
    const after = sentinelAfter(root, frame);
    if (after === undefined) return false;
    passage = after;
    try {
        after.focus({ preventScroll: true });
    } finally {
        passage = null;
    }
    return document.activeElement === after;
}

function focusEdge(root: HTMLElement, tabbables: HTMLElement[], backward: boolean) {
    const stop = backward ? tabbables[tabbables.length - 1] : tabbables[0];
    entryOf(root, stop, backward).focus({ preventScroll: true });
}

export function focusLayer(layer: HTMLElement): void {
    if (!layer.hasAttribute('tabindex')) {
        layer.setAttribute('tabindex', '-1');
        layer.addEventListener('blur', () => layer.removeAttribute('tabindex'), { once: true });
    }
    layer.focus({ preventScroll: true });
}

export function keepTabInside(root: HTMLElement, event: KeyboardEvent): void {
    if (event.key !== 'Tab' || event.defaultPrevented) return;
    const backward = event.shiftKey;
    tabbingBackward = false;
    const tabbables = tabbablesIn(root);
    if (tabbables.length === 0) {
        event.preventDefault();
        focusLayer(root);
        return;
    }
    const focused = document.activeElement;
    const outside = focused instanceof HTMLElement && focused !== document.body && !root.contains(focused);
    if (!outside && !leavesFrom(root, tabbables, focused, backward)) {
        tabbingBackward = backward;
        if (backward) setTimeout(() => { tabbingBackward = false; });
        return;
    }
    const wrapTo = backward ? tabbables[tabbables.length - 1] : tabbables[0];
    if (backward && wrapTo instanceof HTMLIFrameElement && enterFrameFromItsEnd(root, wrapTo)) return;
    event.preventDefault();
    focusEdge(root, tabbables, backward);
}

function leavesFrom(root: HTMLElement, tabbables: HTMLElement[], focused: Element | null, backward: boolean): boolean {
    if (!(focused instanceof HTMLElement) || focused === document.body || !root.contains(focused) || movesThroughItsOwnParts(focused)) return false;
    const at = stopIndexOf(tabbables, focused);
    return at !== -1 && at === (backward ? 0 : tabbables.length - 1);
}

export function keepFocusInside(root: HTMLElement, event: FocusEvent): void {
    const backward = tabbingBackward;
    tabbingBackward = false;
    const target = event.target;
    if (!(target instanceof Element) || root.contains(target) || target.closest(appScope) === null) return;
    const tabbables = tabbablesIn(root);
    if (tabbables.length === 0) focusLayer(root);
    else focusEdge(root, tabbables, backward);
}

export function layerHoldingFocusOutside(root: HTMLElement): Element | null {
    const focused = document.activeElement;
    const layer = focused instanceof Element ? focused.closest('[role="dialog"], [aria-modal="true"]') : null;
    return layer !== null && !layer.contains(root) ? layer : null;
}
