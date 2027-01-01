import { useEffect, useRef, type RefObject } from 'react';
import { clampZoom, wheelZoom } from './pageFit';

export interface ViewPoint {
    x: number;
    y: number;
}

export type TurnSide = 'left' | 'right';

interface PageGestures {
    zoom: number;
    wheelZooms: boolean;
    canSwipe: boolean;
    hasEdges: boolean;
    onZoom: (zoom: number, at: ViewPoint) => void;
    onPinchStart: (at: ViewPoint) => void;
    onPinch: (zoom: number, at: ViewPoint) => void;
    onPinchEnd: () => void;
    onTurn: (side: TurnSide) => void;
    onTap: () => void;
    onDoubleTap: (at: ViewPoint) => void;
}

const EDGE = 0.3;
const DOUBLE_TAP_MS = 280;
const SWIPE_PX = 50;
const SWIPE_MS = 700;
const DRAG_PX = 6;

const spread = (touches: TouchList) => Math.hypot(touches[0].clientX - touches[1].clientX, touches[0].clientY - touches[1].clientY);

export function usePageGestures(ref: RefObject<HTMLElement | null>, gestures: PageGestures) {
    const latest = useRef(gestures);
    useEffect(() => { latest.current = gestures; });

    useEffect(() => {
        const node = ref.current;
        if (!node) return;
        const pointOf = (x: number, y: number): ViewPoint => {
            const box = node.getBoundingClientRect();
            return { x: x - box.left, y: y - box.top };
        };
        const turn = (side: TurnSide) => latest.current.onTurn(side);
        let tapTimer = 0;
        let pinch: { distance: number; zoom: number } | null = null;
        let swipe: { x: number; y: number; at: number } | null = null;
        let drag: { x: number; y: number; left: number; top: number; pointer: number; moved: boolean } | null = null;
        let dragged = false;

        const onWheel = (event: WheelEvent) => {
            const { zoom, wheelZooms, onZoom } = latest.current;
            if (!event.ctrlKey && !event.metaKey && !wheelZooms) return;
            event.preventDefault();
            onZoom(wheelZoom(zoom, event.deltaY, event.deltaMode === WheelEvent.DOM_DELTA_LINE), pointOf(event.clientX, event.clientY));
        };

        const middle = (touches: TouchList) => pointOf((touches[0].clientX + touches[1].clientX) / 2, (touches[0].clientY + touches[1].clientY) / 2);
        const onTouchStart = (event: TouchEvent) => {
            if (event.touches.length === 2) {
                event.preventDefault();
                swipe = null;
                pinch = { distance: spread(event.touches), zoom: latest.current.zoom };
                latest.current.onPinchStart(middle(event.touches));
            } else if (event.touches.length === 1) {
                swipe = { x: event.touches[0].clientX, y: event.touches[0].clientY, at: event.timeStamp };
            }
        };
        const onTouchMove = (event: TouchEvent) => {
            if (!pinch || event.touches.length !== 2) return;
            if (event.cancelable) event.preventDefault();
            latest.current.onPinch(clampZoom(pinch.zoom * spread(event.touches) / Math.max(1, pinch.distance)), middle(event.touches));
        };
        const onTouchEnd = (event: TouchEvent) => {
            if (pinch) {
                if (event.touches.length < 2) {
                    pinch = null;
                    latest.current.onPinchEnd();
                }
                return;
            }
            const start = swipe;
            swipe = null;
            if (!start || !latest.current.canSwipe || event.type === 'touchcancel') return;
            const across = event.changedTouches[0].clientX - start.x;
            const down = event.changedTouches[0].clientY - start.y;
            if (Math.abs(across) < SWIPE_PX || Math.abs(across) < Math.abs(down) * 1.5 || event.timeStamp - start.at > SWIPE_MS) return;
            turn(across < 0 ? 'right' : 'left');
        };

        const onPointerDown = (event: PointerEvent) => {
            dragged = false;
            if (event.pointerType !== 'mouse' || event.button !== 0) return;
            drag = { x: event.clientX, y: event.clientY, left: node.scrollLeft, top: node.scrollTop, pointer: event.pointerId, moved: false };
        };
        const onPointerMove = (event: PointerEvent) => {
            if (!drag || event.pointerId !== drag.pointer) return;
            const across = event.clientX - drag.x;
            const down = event.clientY - drag.y;
            if (!drag.moved) {
                if (Math.hypot(across, down) < DRAG_PX) return;
                drag.moved = true;
                node.setPointerCapture(event.pointerId);
            }
            node.scrollLeft = drag.left - across;
            node.scrollTop = drag.top - down;
        };
        const onPointerEnd = () => {
            dragged = drag?.moved === true;
            drag = null;
        };

        const onClick = (event: MouseEvent) => {
            if (dragged || (event.target instanceof Element && event.target.closest('button'))) return;
            const at = pointOf(event.clientX, event.clientY);
            const across = at.x / Math.max(1, node.clientWidth);
            const { zoom, hasEdges } = latest.current;
            if (hasEdges && zoom === 1 && (across < EDGE || across > 1 - EDGE)) return turn(across < EDGE ? 'left' : 'right');
            if (tapTimer) {
                window.clearTimeout(tapTimer);
                tapTimer = 0;
                return latest.current.onDoubleTap(at);
            }
            tapTimer = window.setTimeout(() => {
                tapTimer = 0;
                latest.current.onTap();
            }, DOUBLE_TAP_MS);
        };

        node.addEventListener('wheel', onWheel, { passive: false });
        node.addEventListener('touchstart', onTouchStart, { passive: false });
        node.addEventListener('touchmove', onTouchMove, { passive: false });
        node.addEventListener('touchend', onTouchEnd);
        node.addEventListener('touchcancel', onTouchEnd);
        node.addEventListener('pointerdown', onPointerDown);
        node.addEventListener('pointermove', onPointerMove);
        node.addEventListener('pointerup', onPointerEnd);
        node.addEventListener('pointercancel', onPointerEnd);
        node.addEventListener('click', onClick);
        return () => {
            window.clearTimeout(tapTimer);
            node.removeEventListener('wheel', onWheel);
            node.removeEventListener('touchstart', onTouchStart);
            node.removeEventListener('touchmove', onTouchMove);
            node.removeEventListener('touchend', onTouchEnd);
            node.removeEventListener('touchcancel', onTouchEnd);
            node.removeEventListener('pointerdown', onPointerDown);
            node.removeEventListener('pointermove', onPointerMove);
            node.removeEventListener('pointerup', onPointerEnd);
            node.removeEventListener('pointercancel', onPointerEnd);
            node.removeEventListener('click', onClick);
        };
    }, [ref]);
}
