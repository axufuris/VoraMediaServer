import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react';
import { useLocation, useNavigationType } from 'react-router-dom';
import { topOfView } from '../utils/topOfView';

export const SCROLL_RESTORE_TIMEOUT_MS = 8000;

// Tiles that can be returned to carry data-nav-id (MediaCard, PersonCard,
// episode tiles); horizontal rows carry data-nav-row (MediaRow).
export const NAV_ID_ATTR = 'data-nav-id';
export const NAV_ROW_ATTR = 'data-nav-row';

interface NavTile {
    id: string;
    row: string | null;
    index: number;
}

interface NavSnapshot {
    top: number;
    rows: Map<string, number>;
    tile: NavTile | null;
}

const snapshots = new Map<string, NavSnapshot>();

export function forgetScrollPositions() {
    snapshots.clear();
}

function snapshotFor(key: string): NavSnapshot {
    let snap = snapshots.get(key);
    if (!snap) {
        snap = { top: 0, rows: new Map(), tile: null };
        snapshots.set(key, snap);
    }
    return snap;
}

function rowSelector(key: string) {
    return `[${NAV_ROW_ATTR}="${key.replace(/["\\]/g, '\\$&')}"]`;
}

function tilesIn(scope: ParentNode): HTMLElement[] {
    return Array.from(scope.querySelectorAll<HTMLElement>(`[${NAV_ID_ATTR}]`));
}

function describeTile(container: HTMLElement, target: EventTarget | null): NavTile | null {
    if (!(target instanceof Element)) return null;
    const tile = target.closest<HTMLElement>(`[${NAV_ID_ATTR}]`);
    if (!tile || !container.contains(tile)) return null;
    const rowEl = tile.closest<HTMLElement>(`[${NAV_ROW_ATTR}]`);
    const scope = rowEl ?? container;
    return {
        id: tile.getAttribute(NAV_ID_ATTR) ?? '',
        row: rowEl?.getAttribute(NAV_ROW_ATTR) ?? null,
        index: tilesIn(scope).indexOf(tile),
    };
}

// The same title can sit in several rows (Continue Watching and Recently
// Added), so the row is searched first. When the title has gone from its row
// (finished, so no longer in Continue Watching), the tile now at its place in
// that row stands in for it.
function findTile(container: HTMLElement, tile: NavTile): HTMLElement | null {
    const rowEl = tile.row ? container.querySelector<HTMLElement>(rowSelector(tile.row)) : null;
    const scope: ParentNode = rowEl ?? container;
    const byId = tilesIn(scope).find(el => el.getAttribute(NAV_ID_ATTR) === tile.id);
    if (byId) return byId;
    if (!rowEl) return null;
    const inRow = tilesIn(scope);
    return inRow.length > 0 ? inRow[Math.min(Math.max(tile.index, 0), inRow.length - 1)] : null;
}

function isVisibleWithin(el: HTMLElement, container: HTMLElement) {
    const box = el.getBoundingClientRect();
    const view = container.getBoundingClientRect();
    return box.top >= topOfView(container) && box.bottom <= view.bottom;
}

// The client scrolls inside its layout's <main>, not the window, so the
// browser's own restoration never applies. Each history entry remembers where
// it was left: the page's scroll, every row's sideways scroll and the tile last
// focused or clicked. Back and Forward put all three back once the page has
// loaded far enough, and focus that same tile, so a viewer returning from a
// title lands on the card they opened it from. Opening a new page starts at
// the top.
export function useScrollRestoration(): (node: HTMLElement | null) => void {
    const location = useLocation();
    const navigationType = useNavigationType();
    const containerRef = useRef<HTMLElement | null>(null);
    const [attachments, setAttachments] = useState(0);
    const keyRef = useRef(location.key);
    const pathnameRef = useRef(location.pathname);
    const restoringRef = useRef(false);

    const attach = useCallback((node: HTMLElement | null) => {
        if (containerRef.current === node) return;
        containerRef.current = node;
        setAttachments(count => count + 1);
    }, []);

    useEffect(() => {
        const container = containerRef.current;
        if (!container) return;
        // Scroll events do not bubble, but a capturing listener on <main>
        // still hears every row scroller inside it.
        const remember = (event: Event) => {
            if (restoringRef.current) return;
            const snap = snapshotFor(keyRef.current);
            if (event.target === container) {
                snap.top = container.scrollTop;
                return;
            }
            if (event.target instanceof HTMLElement) {
                const row = event.target.getAttribute(NAV_ROW_ATTR);
                if (row) snap.rows.set(row, event.target.scrollLeft);
            }
        };
        const rememberTile = (event: Event) => {
            const tile = describeTile(container, event.target);
            if (tile) snapshotFor(keyRef.current).tile = tile;
        };
        container.addEventListener('scroll', remember, { capture: true, passive: true });
        container.addEventListener('focusin', rememberTile);
        container.addEventListener('pointerdown', rememberTile, { capture: true });
        return () => {
            container.removeEventListener('scroll', remember, { capture: true });
            container.removeEventListener('focusin', rememberTile);
            container.removeEventListener('pointerdown', rememberTile, { capture: true });
        };
    }, [attachments]);

    useLayoutEffect(() => {
        const previousKey = keyRef.current;
        keyRef.current = location.key;
        // A new path is a new page. Music drills into artists and albums on
        // the same /music path, pushing the view in history state, so a push
        // that carries state is a new page as well; a query-string change
        // (a tab) or a replace keeps the place.
        const pushedView = navigationType === 'PUSH' && location.state != null && previousKey !== location.key;
        const samePage = pathnameRef.current === location.pathname && !pushedView;
        pathnameRef.current = location.pathname;
        const container = containerRef.current;
        if (!container) return;

        if (navigationType !== 'POP') {
            if (!samePage) container.scrollTop = 0;
            return;
        }

        const snap = snapshots.get(location.key);
        if (!snap) return;
        const target = snap.top;
        const rowTargets = new Map(snap.rows);
        const wantedTile = snap.tile;

        restoringRef.current = true;
        const startedAt = performance.now();
        let frame = 0;
        let scrolled = false;

        const stop = () => {
            restoringRef.current = false;
            cancelAnimationFrame(frame);
            container.removeEventListener('wheel', stop);
            container.removeEventListener('touchstart', stop);
            container.removeEventListener('pointerdown', stop);
            window.removeEventListener('keydown', stop);
        };

        const restoreRows = (timedOut: boolean) => {
            for (const [row, left] of rowTargets) {
                const el = container.querySelector<HTMLElement>(rowSelector(row));
                if (!el) continue;
                if (timedOut || el.scrollWidth - el.clientWidth >= left) {
                    el.scrollLeft = left;
                    rowTargets.delete(row);
                }
            }
        };

        const attempt = () => {
            const timedOut = performance.now() - startedAt >= SCROLL_RESTORE_TIMEOUT_MS;
            restoreRows(timedOut);
            const reachable = container.scrollHeight - container.clientHeight;
            if (reachable >= target || timedOut) {
                // Keep it there while rows above finish loading and shift it.
                container.scrollTop = Math.min(target, Math.max(reachable, 0));
                scrolled = true;
            }

            const tile = wantedTile ? findTile(container, wantedTile) : null;
            const rowPending = tile && wantedTile?.row ? rowTargets.has(wantedTile.row) : false;
            if (scrolled && (!wantedTile || (tile && !rowPending))) {
                if (tile) {
                    tile.focus({ preventScroll: true });
                    if (!isVisibleWithin(tile, container)) tile.scrollIntoView?.({ block: 'nearest', inline: 'nearest' });
                }
                stop();
                return;
            }
            if (timedOut) {
                stop();
                return;
            }
            frame = requestAnimationFrame(attempt);
        };

        container.addEventListener('wheel', stop, { passive: true });
        container.addEventListener('touchstart', stop, { passive: true });
        container.addEventListener('pointerdown', stop);
        window.addEventListener('keydown', stop);
        attempt();
        return stop;
    }, [location.key, location.pathname, location.state, navigationType, attachments]);

    return attach;
}
