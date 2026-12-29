import { useEffect, useRef, type FocusEvent } from 'react';
import { createPortal } from 'react-dom';
import { useInertUnderFullPlayer } from '../../../hooks/useInertUnderFullPlayer';
import { useModalEscape } from '../../../hooks/useModalEscape';
import { useFocusReturn, useFocusTrap } from '../../../hooks/useModalFocus';
import { usePlayerCoversPage } from '../../../contexts/playerCover';
import { passesFocusOn } from '../../../utils/focusTrap';
import { useCloseWhenCovered } from '../../Iptv/useCloseWhenPlayerExpands';

export interface TrailerSource {
    name: string;
    // A YouTube/Vimeo key, or a full watch URL to pull the key out of.
    videoKey?: string;
    url?: string;
    site?: string;
}

// Pulls the video id out of either a bare key or a full watch URL, so callers
// can pass whichever shape their API gave them.
function resolveKey(source: TrailerSource): string | null {
    if (source.videoKey) return source.videoKey;
    if (!source.url) return null;
    const fromQuery = source.url.split('v=')[1]?.split('&')[0];
    if (fromQuery) return fromQuery;
    const last = source.url.split('/').pop();
    return last ? last.split('?')[0] : null;
}

function trailerEmbedUrl(source: TrailerSource): string | null {
    const key = resolveKey(source);
    if (!key) return null;
    return source.site === 'Vimeo'
        ? `https://player.vimeo.com/video/${key}?autoplay=1`
        : `https://www.youtube.com/embed/${key}?autoplay=1`;
}

// The full-screen player for an external trailer. Shared by the media details
// page, its Extras row, and the discovery details page — all three used to keep
// their own copy of this markup.
export default function TrailerOverlay({ trailer, onClose }: { trailer: TrailerSource | null; onClose: () => void }) {
    if (!trailer) return null;
    const src = trailerEmbedUrl(trailer);
    if (!src) return null;

    return <TrailerPlayer name={trailer.name} src={src} onClose={onClose} />;
}

function TrailerPlayer({ name, src, onClose }: { name: string; src: string; onClose: () => void }) {
    const rootRef = useRef<HTMLDivElement>(null);
    const closeRef = useRef<HTMLButtonElement>(null);
    useFocusReturn(true);
    useInertUnderFullPlayer(rootRef, rootRef);
    useModalEscape(rootRef, true, onClose);
    useFocusTrap(rootRef, true);
    useCloseWhenCovered(usePlayerCoversPage(), onClose);

    const focusClose = (e: FocusEvent<HTMLSpanElement>) => {
        if (!passesFocusOn(e.currentTarget)) closeRef.current?.focus({ preventScroll: true });
    };

    useEffect(() => {
        closeRef.current?.focus({ preventScroll: true });
    }, []);

    return createPortal(
        <div
            ref={rootRef}
            role="dialog"
            aria-modal="true"
            aria-label={name}
            data-vora-portal=""
            className="fixed inset-0 z-[99999] flex items-center justify-center bg-[var(--vora-bg-sunken)]"
        >
            <button
                ref={closeRef}
                type="button"
                onClick={onClose}
                title="Close video"
                className="vora-focus-fill absolute left-1/2 top-6 z-10 flex -translate-x-1/2 cursor-pointer items-center gap-2 rounded-full border border-[var(--vora-border-strong)] bg-[color-mix(in_srgb,var(--vora-bg-raised)_80%,transparent)] px-6 py-2.5 text-sm font-bold tracking-wider text-[var(--vora-text-primary)] backdrop-blur-md transition-colors"
            >
                <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={2.5}>
                    <path strokeLinecap="round" strokeLinejoin="round" d="M6 18L18 6M6 6l12 12" />
                </svg>
                CLOSE
            </button>
            <iframe
                className="h-full w-full border-none bg-[var(--vora-bg-sunken)]"
                src={src}
                title={name}
                allow="accelerometer; autoplay; clipboard-write; encrypted-media; gyroscope; picture-in-picture; web-share"
                allowFullScreen
            />
            <span tabIndex={0} data-focus-sentinel="" className="sr-only" onFocus={focusClose} />
        </div>,
        document.body
    );
}
