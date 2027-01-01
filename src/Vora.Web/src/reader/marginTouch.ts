export interface MarginActions {
    scrolls(): boolean;
    hasSelection(): boolean;
    clearSelection(): void;
    tapped(x: number, y: number): void;
    swiped(side: 'left' | 'right'): void;
    scrolled(pixels: number): void;
}

export const DRAG_PX = 12;
export const LONG_PRESS_MS = 500;
const LINE_PX = 16;

export function watchMargins(container: HTMLElement, actions: MarginActions): () => void {
    const backdrop = document.createElement('div');
    backdrop.style.cssText = 'position:absolute;top:0;right:0;bottom:0;left:0;touch-action:none';
    container.prepend(backdrop);
    let press: { id: number; x: number; y: number; lastY: number; at: number; dismissing: boolean; scrolling: boolean } | undefined;

    const down = (event: PointerEvent): void => {
        if (!event.isPrimary || event.button !== 0) return;
        press = { id: event.pointerId, x: event.clientX, y: event.clientY, lastY: event.clientY, at: Date.now(), dismissing: actions.hasSelection(), scrolling: false };
    };
    const move = (event: PointerEvent): void => {
        if (press?.id !== event.pointerId || event.pointerType === 'mouse' || !actions.scrolls()) return;
        if (!press.scrolling && Math.abs(event.clientY - press.y) < DRAG_PX) return;
        press.scrolling = true;
        actions.scrolled(press.lastY - event.clientY);
        press.lastY = event.clientY;
    };
    const finish = (event: PointerEvent): void => {
        if (press?.id !== event.pointerId) return;
        const { x, y, at, dismissing, scrolling } = press;
        press = undefined;
        if (scrolling) return;
        const across = event.clientX - x;
        const along = Math.abs(event.clientY - y);
        if (Math.max(Math.abs(across), along) >= DRAG_PX) {
            if (event.pointerType !== 'mouse' && !actions.scrolls() && Math.abs(across) > along) actions.swiped(across < 0 ? 'right' : 'left');
            return;
        }
        if (event.type === 'pointercancel' || (event.pointerType !== 'mouse' && Date.now() - at >= LONG_PRESS_MS)) return;
        if (dismissing) return actions.clearSelection();
        const box = container.getBoundingClientRect();
        actions.tapped((x - box.left) / box.width, (y - box.top) / box.height);
    };
    const wheel = (event: WheelEvent): void => {
        if (!actions.scrolls() || event.ctrlKey) return;
        actions.scrolled(event.deltaY * (event.deltaMode === WheelEvent.DOM_DELTA_LINE ? LINE_PX : event.deltaMode === WheelEvent.DOM_DELTA_PAGE ? container.clientHeight : 1));
    };

    container.addEventListener('pointerdown', down);
    container.addEventListener('pointermove', move);
    container.addEventListener('pointerup', finish);
    container.addEventListener('pointercancel', finish);
    container.addEventListener('wheel', wheel, { passive: true });
    return () => {
        container.removeEventListener('pointerdown', down);
        container.removeEventListener('pointermove', move);
        container.removeEventListener('pointerup', finish);
        container.removeEventListener('pointercancel', finish);
        container.removeEventListener('wheel', wheel);
        backdrop.remove();
    };
}
