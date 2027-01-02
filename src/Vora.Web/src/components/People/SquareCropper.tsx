import { useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import type { PictureCrop } from '../../api/Media/videoPeopleService';
import { MAX_ZOOM, movedCrop, squareCrop, type PictureSize } from './squareCrop';

interface SquareCropperProps {
    src: string;
    crop: PictureCrop | null;
    onChange: (crop: PictureCrop) => void;
    onFailed: () => void;
}

const STEPS: Partial<Record<string, [number, number]>> = { ArrowLeft: [0.05, 0], ArrowRight: [-0.05, 0], ArrowUp: [0, 0.05], ArrowDown: [0, -0.05] };

const percent = (value: number): string => `${value * 100}%`;

export default function SquareCropper({ src, crop, onChange, onFailed }: SquareCropperProps) {
    const [size, setSize] = useState<PictureSize | null>(null);
    const [zoom, setZoom] = useState(1);
    const held = useRef<{ x: number; y: number } | null>(null);

    const drag = (event: PointerEvent<HTMLDivElement>) => {
        if (!held.current || !crop) return;
        const side = event.currentTarget.clientWidth || 1;
        onChange(movedCrop(crop, (event.clientX - held.current.x) / side, (event.clientY - held.current.y) / side));
        held.current = { x: event.clientX, y: event.clientY };
    };

    const nudge = (event: KeyboardEvent<HTMLDivElement>) => {
        const step = STEPS[event.key];
        if (!step || !crop) return;
        event.preventDefault();
        onChange(movedCrop(crop, step[0], step[1]));
    };

    return (
        <div className="flex flex-col items-center gap-3">
            <div
                role="group"
                aria-label="Photo. Drag it, or use the arrow keys, to choose the part to keep."
                tabIndex={0}
                className="relative aspect-square w-60 cursor-grab touch-none select-none overflow-hidden rounded-[var(--vora-shape-card)] border border-[var(--vora-border-strong)] focus-visible:border-[var(--vora-accent-500)] active:cursor-grabbing"
                style={{ background: 'var(--vora-bg-canvas)' }}
                onPointerDown={event => {
                    held.current = { x: event.clientX, y: event.clientY };
                    event.currentTarget.setPointerCapture?.(event.pointerId);
                }}
                onPointerMove={drag}
                onPointerUp={() => { held.current = null; }}
                onPointerCancel={() => { held.current = null; }}
                onKeyDown={nudge}
            >
                <img
                    src={src}
                    alt=""
                    draggable={false}
                    onLoad={event => {
                        const shown = { width: event.currentTarget.naturalWidth || 1, height: event.currentTarget.naturalHeight || 1 };
                        setSize(shown);
                        onChange(squareCrop(shown, zoom, size ? crop ?? undefined : undefined));
                    }}
                    onError={onFailed}
                    className="absolute max-w-none"
                    style={crop
                        ? { width: percent(1 / crop.width), height: percent(1 / crop.height), left: percent(-crop.x / crop.width), top: percent(-crop.y / crop.height) }
                        : { opacity: 0 }}
                />
            </div>
            <label className="flex w-60 items-center gap-3 text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                Zoom
                <input
                    type="range"
                    min={1}
                    max={MAX_ZOOM}
                    step={0.05}
                    value={zoom}
                    disabled={!size}
                    onChange={event => {
                        const next = Number(event.target.value);
                        setZoom(next);
                        if (size) onChange(squareCrop(size, next, crop ?? undefined));
                    }}
                    className="h-1.5 w-full cursor-pointer accent-[var(--vora-accent-500)]"
                />
            </label>
        </div>
    );
}
