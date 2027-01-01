import { useRef, useState, type PointerEvent } from 'react';
import ComicPageImage from '../ComicReader/ComicPageImage';
import type { ComicReaderPage, PageSize } from '../ComicReader/comicPages';
import type { ComicPanel } from '../ComicReader/guidedView';
import { useViewSize } from '../ComicReader/useViewSize';
import { between, HANDLES, isLargeEnough, moved, resized, type Handle, type PagePoint } from './panelBoxes';

interface PanelCanvasProps {
    page: ComicReaderPage;
    size: PageSize;
    panels: ComicPanel[];
    selected: number | null;
    canDraw: boolean;
    onSelect: (at: number | null) => void;
    onChange: (at: number, panel: ComicPanel) => void;
    onDraw: (panel: ComicPanel) => void;
    onMeasured: (size: PageSize) => void;
    onFailed?: (page: number) => void;
}

interface Gesture {
    pointer: number;
    at: number | null;
    handle: Handle | null;
    from: PagePoint;
    before: ComicPanel | null;
    now: ComicPanel | null;
}

const ROOM = 48;
const CURSORS: Record<Handle, string> = { n: 'ns-resize', s: 'ns-resize', e: 'ew-resize', w: 'ew-resize', ne: 'nesw-resize', sw: 'nesw-resize', nw: 'nwse-resize', se: 'nwse-resize' };

const percent = (share: number) => `${share * 100}%`;
const place = (panel: ComicPanel) => ({ left: percent(panel.left), top: percent(panel.top), width: percent(panel.width), height: percent(panel.height) });

export default function PanelCanvas({ page, size, panels, selected, canDraw, onSelect, onChange, onDraw, onMeasured, onFailed }: PanelCanvasProps) {
    const viewRef = useRef<HTMLDivElement>(null);
    const pageRef = useRef<HTMLDivElement>(null);
    const view = useViewSize(viewRef);
    const [gesture, setGesture] = useState<Gesture | null>(null);
    const scale = Math.max(0, Math.min((view.width - ROOM) / size.width, (view.height - ROOM) / size.height));
    const drawn = { width: size.width * scale, height: size.height * scale };

    const pointOf = (event: PointerEvent): PagePoint => {
        const box = pageRef.current?.getBoundingClientRect();
        return box && box.width > 0 && box.height > 0 ? { x: (event.clientX - box.left) / box.width, y: (event.clientY - box.top) / box.height } : { x: 0, y: 0 };
    };

    const start = (event: PointerEvent<HTMLDivElement>) => {
        if (gesture || event.button !== 0 || !(event.target instanceof Element)) return;
        if (event.target.closest('button')) return;
        const box = event.shiftKey ? null : event.target.closest<HTMLElement>('[data-panel]');
        const handle = box && event.target.closest<HTMLElement>('[data-handle]')?.dataset.handle;
        const at = box ? Number(box.dataset.panel) : null;
        if (at === null && !canDraw) return onSelect(null);
        event.preventDefault();
        event.currentTarget.setPointerCapture?.(event.pointerId);
        onSelect(at);
        setGesture({ pointer: event.pointerId, at, handle: HANDLES.find(each => each === handle) ?? null, from: pointOf(event), before: at === null ? null : panels[at], now: null });
    };
    const move = (event: PointerEvent) => {
        if (gesture?.pointer !== event.pointerId) return;
        const point = pointOf(event);
        const by = { x: point.x - gesture.from.x, y: point.y - gesture.from.y };
        if (gesture.now === null && Math.hypot(by.x * drawn.width, by.y * drawn.height) < 4) return;
        const { before, handle } = gesture;
        setGesture({ ...gesture, now: before === null ? between(gesture.from, point) : handle ? resized(before, handle, by) : moved(before, by) });
    };
    const end = (event: PointerEvent) => {
        if (gesture?.pointer !== event.pointerId) return;
        setGesture(null);
        if (!gesture.now) return;
        if (gesture.at !== null) onChange(gesture.at, gesture.now);
        else if (isLargeEnough(gesture.now)) onDraw(gesture.now);
    };
    const cancel = (event: PointerEvent) => { if (gesture?.pointer === event.pointerId) setGesture(null); };

    return (
        <div ref={viewRef} className="flex h-full w-full touch-none select-none items-center justify-center overflow-hidden" onPointerDown={start} onPointerMove={move} onPointerUp={end} onPointerCancel={cancel}>
            <div ref={pageRef} data-page="" className={`relative shrink-0 ${canDraw ? 'cursor-crosshair' : ''}`} style={drawn}>
                <ComicPageImage key={page.address} page={page} size={drawn} onMeasured={onMeasured} onFailed={onFailed} />
                {panels.map((panel, at) => {
                    const isSelected = at === selected;
                    return (
                        <div
                            key={at}
                            data-panel={at}
                            className={`absolute cursor-move border-2 border-[var(--vora-accent-500)] ${isSelected ? 'z-10 bg-[var(--vora-accent-soft-hover)]' : 'bg-[var(--vora-accent-soft)]'}`}
                            style={place(gesture?.at === at && gesture.now ? gesture.now : panel)}
                        >
                            <span className="pointer-events-none absolute left-1 top-1 flex h-7 min-w-7 items-center justify-center rounded-full bg-[var(--vora-accent-500)] px-1.5 text-sm font-bold tabular-nums text-[var(--vora-accent-contrast)]">{at + 1}</span>
                            {isSelected && HANDLES.map(handle => (
                                <span
                                    key={handle}
                                    data-handle={handle}
                                    className="absolute -ml-3 -mt-3 flex h-6 w-6 items-center justify-center"
                                    style={{ cursor: CURSORS[handle], left: handle.includes('w') ? '0%' : handle.includes('e') ? '100%' : '50%', top: handle.includes('n') ? '0%' : handle.includes('s') ? '100%' : '50%' }}
                                >
                                    <span className="h-3 w-3 rounded-sm border border-[var(--vora-accent-contrast)] bg-[var(--vora-accent-500)]" />
                                </span>
                            ))}
                        </div>
                    );
                })}
                {gesture?.at === null && gesture.now && <div className="pointer-events-none absolute border-2 border-dashed border-[var(--vora-accent-500)] bg-[var(--vora-accent-soft)]" style={place(gesture.now)} />}
            </div>
        </div>
    );
}
