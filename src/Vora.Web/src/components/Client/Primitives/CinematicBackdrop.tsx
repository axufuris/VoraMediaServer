import { useEffect, useRef, useState, type ReactNode } from 'react';
import { thumbUrl } from '../../../utils/thumbnails';
import { prefersReducedMotion } from '../../../utils/reducedMotion';

export type BackdropIntensity = 'hero' | 'detail' | 'ambient';

// 'scrim' darkens the artwork under a full-bleed layout so overlaid text stays
// legible. 'edge' instead dissolves the artwork itself at the left and bottom
// edges, so it can sit beside content rather than behind it and melt into the
// page. Edge fading uses nested masks — one axis each — rather than
// mask-composite, which is still uneven across engines.
//
// A template's picture never shows through the artwork: the canvas colour lies
// under it (GROUND_*), and gives way to the picture only at the outermost part
// of each fade.
export type BackdropMask = 'scrim' | 'edge';

interface CinematicBackdropProps {
    src?: string | null;
    intensity?: BackdropIntensity;
    mask?: BackdropMask;
    parallax?: boolean;
    fill?: boolean;
    soft?: boolean;
    transitionKey?: string | number;
    className?: string;
    // Drawn over the artwork, inside the same masks: a trailer playing in
    // place of the image. The artwork's cross-fade between titles leaves it
    // alone, so a trailer the next title shares plays on through the change.
    children?: ReactNode;
}

const HORIZONTAL_FADE = 'linear-gradient(to right, transparent 0%, color-mix(in srgb, var(--vora-bg-canvas) 15%, transparent) 14%, color-mix(in srgb, var(--vora-bg-canvas) 60%, transparent) 32%, var(--vora-bg-canvas) 58%)';
const VERTICAL_FADE = 'linear-gradient(to bottom, var(--vora-bg-canvas) 0%, var(--vora-bg-canvas) 42%, color-mix(in srgb, var(--vora-bg-canvas) 55%, transparent) 74%, transparent 100%)';

const GROUND_HORIZONTAL = 'linear-gradient(to right, transparent 0%, var(--vora-bg-canvas) 18%)';
const GROUND_VERTICAL = 'linear-gradient(to bottom, var(--vora-bg-canvas) 86%, transparent 100%)';

const HEIGHT_BY_INTENSITY: Record<BackdropIntensity, string> = {
    hero: '50vh',
    detail: '70vh',
    ambient: '30vh',
};

export default function CinematicBackdrop({ src, intensity = 'detail', mask = 'scrim', parallax, fill, soft, transitionKey, className, children }: CinematicBackdropProps) {
    const [currentSrc, setCurrentSrc] = useState<string | null>(src ?? null);
    const [opacity, setOpacity] = useState<number>(src ? 1 : 0);
    const lastKeyRef = useRef<string | number | undefined>(transitionKey);
    const containerRef = useRef<HTMLDivElement | null>(null);

    useEffect(() => {
        const key = transitionKey ?? src ?? undefined;
        if (key === lastKeyRef.current) return;
        lastKeyRef.current = key;
        queueMicrotask(() => setOpacity(0));
        const t = window.setTimeout(() => {
            setCurrentSrc(src ?? null);
            setOpacity(src ? 1 : 0);
        }, 320);
        return () => window.clearTimeout(t);
    }, [src, transitionKey]);

    useEffect(() => {
        if (!parallax || prefersReducedMotion()) return;
        const onScroll = () => {
            const el = containerRef.current;
            if (!el) return;
            const offset = window.scrollY * 0.4;
            el.style.transform = `translate3d(0, ${offset}px, 0)`;
        };
        window.addEventListener('scroll', onScroll, { passive: true });
        return () => window.removeEventListener('scroll', onScroll);
    }, [parallax]);

    const height = fill ? '100%' : HEIGHT_BY_INTENSITY[intensity];
    const minHeight = fill ? undefined : intensity === 'detail' ? 540 : intensity === 'hero' ? 420 : 240;

    const hasArt = !!currentSrc || !!children;

    const art = (
        <div ref={containerRef} className="absolute inset-0 will-change-transform">
            <div
                data-testid="backdrop-art"
                className={soft ? 'absolute -inset-16 blur-3xl' : 'absolute inset-0'}
                style={{
                    transition: 'opacity 560ms var(--vora-ease-out, ease-out)',
                    opacity,
                    backgroundImage: currentSrc ? `url("${thumbUrl(currentSrc, intensity === 'hero' ? 1920 : 1280, 'backdrop')}")` : 'none',
                    backgroundSize: 'cover',
                    backgroundPosition: 'center 20%',
                    backgroundColor: mask === 'edge' ? 'transparent' : 'var(--vora-bg-sunken)',
                }}
            />
            {children}
        </div>
    );

    if (mask === 'edge') {
        return (
            <div
                className={`relative w-full overflow-hidden ${className ?? ''}`}
                style={{ height, minHeight }}
                aria-hidden="true"
            >
                {hasArt && (
                    <div className="absolute inset-0" style={{ WebkitMaskImage: GROUND_HORIZONTAL, maskImage: GROUND_HORIZONTAL }}>
                        <div
                            data-testid="backdrop-ground"
                            className="absolute inset-0 bg-[var(--vora-bg-canvas)]"
                            style={{ WebkitMaskImage: GROUND_VERTICAL, maskImage: GROUND_VERTICAL }}
                        />
                    </div>
                )}
                <div className="absolute inset-0" style={{ WebkitMaskImage: HORIZONTAL_FADE, maskImage: HORIZONTAL_FADE }}>
                    <div
                        className="absolute inset-0"
                        style={{ WebkitMaskImage: VERTICAL_FADE, maskImage: VERTICAL_FADE }}
                    >
                        {art}
                    </div>
                </div>
            </div>
        );
    }

    if (!hasArt) {
        return <div className={`relative w-full ${className ?? ''}`} style={{ height, minHeight }} aria-hidden="true" />;
    }

    return (
        <div
            className={`relative w-full overflow-hidden ${className ?? ''}`}
            style={{ height, minHeight, WebkitMaskImage: GROUND_VERTICAL, maskImage: GROUND_VERTICAL }}
            aria-hidden="true"
        >
            {art}
            <div
                className="absolute inset-0 pointer-events-none"
                style={{
                    backgroundImage: intensity === 'detail'
                        ? 'linear-gradient(180deg, color-mix(in srgb, var(--vora-bg-canvas) 35%, transparent) 0%, color-mix(in srgb, var(--vora-bg-canvas) 15%, transparent) 20%, color-mix(in srgb, var(--vora-bg-canvas) 55%, transparent) 60%, var(--vora-bg-canvas) 96%)'
                        : 'linear-gradient(180deg, transparent 0%, transparent 30%, var(--vora-bg-canvas) 96%)',
                }}
            />
            <div
                className="absolute inset-0 pointer-events-none"
                style={{
                    backgroundImage: intensity === 'detail'
                        ? 'linear-gradient(90deg, color-mix(in srgb, var(--vora-bg-canvas) 78%, transparent) 0%, color-mix(in srgb, var(--vora-bg-canvas) 55%, transparent) 35%, color-mix(in srgb, var(--vora-bg-canvas) 15%, transparent) 70%, transparent 100%)'
                        : 'linear-gradient(90deg, color-mix(in srgb, var(--vora-bg-canvas) 55%, transparent) 0%, transparent 65%)',
                }}
            />
        </div>
    );
}
