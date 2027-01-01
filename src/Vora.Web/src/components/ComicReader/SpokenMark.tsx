import { useEffect, useRef } from 'react';
import { prefersReducedMotion } from '../../utils/reducedMotion';
import type { ComicPanel } from './guidedView';

const ROOM = 0.012;
const LINE_PX = 3;

interface SpokenMarkProps {
    place: ComicPanel;
    enlarged?: number;
    onShown?: (mark: HTMLElement, behavior: ScrollBehavior) => void;
}

const intoView = (mark: HTMLElement, behavior: ScrollBehavior) => mark.scrollIntoView?.({ block: 'nearest', inline: 'nearest', behavior });

export default function SpokenMark({ place: { left, top, width, height }, enlarged = 1, onShown = intoView }: SpokenMarkProps) {
    const ref = useRef<HTMLDivElement>(null);
    useEffect(() => {
        if (ref.current) onShown(ref.current, prefersReducedMotion() ? 'auto' : 'smooth');
    }, [left, top, width, height, onShown]);

    return (
        <div
            ref={ref}
            data-spoken=""
            aria-hidden="true"
            className="pointer-events-none absolute border-solid border-[var(--vora-accent-500)] bg-[color-mix(in_srgb,var(--vora-accent-500)_18%,transparent)]"
            style={{
                left: `${(left - ROOM) * 100}%`,
                top: `${(top - ROOM) * 100}%`,
                width: `${(width + 2 * ROOM) * 100}%`,
                height: `${(height + 2 * ROOM) * 100}%`,
                borderWidth: LINE_PX / enlarged,
                borderRadius: `calc(var(--vora-radius-md) / ${enlarged})`,
            }}
        />
    );
}
