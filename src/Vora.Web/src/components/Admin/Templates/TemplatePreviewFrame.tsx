import { useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { applyTheme } from '../../../theme/applyTheme';
import type { ThemeManifest } from '../../../theme/types';

const EMPTY_PAGE = '<!doctype html><html><head></head><body style="margin:0"></body></html>';
const BORDER = 1;

/**
 * Draws its children in a page of their own that wears `manifest`, `width` pixels wide and shrunk to fit,
 * so the template's variables never reach the admin page around it. With `fills` it grows into a wider space, and
 * `maxScale` lets it be drawn larger than life, as a TV draws its 960 wide page.
 */
export default function TemplatePreviewFrame({ manifest, width, height, fills = false, maxScale = 1, children }: { manifest: ThemeManifest; width: number; height: number; fills?: boolean; maxScale?: number; children: ReactNode }) {
    const [page, setPage] = useState<Document | null>(null);
    const [room, setRoom] = useState(width);
    const box = useRef<HTMLDivElement>(null);

    useEffect(() => {
        const watched = box.current;
        if (!watched) return;
        const observer = new ResizeObserver(([entry]) => setRoom(entry.contentRect.width));
        observer.observe(watched);
        return () => observer.disconnect();
    }, []);

    useLayoutEffect(() => {
        if (page) applyTheme(manifest, page.documentElement);
    }, [page, manifest]);

    const handleLoad = (frame: HTMLIFrameElement) => {
        const loaded = frame.contentDocument;
        if (!loaded) return;
        for (const style of document.querySelectorAll('style, link[rel="stylesheet"]')) loaded.head.append(loaded.importNode(style, true));
        setPage(loaded);
    };

    const inside = room - 2 * BORDER;
    const scale = Math.min(maxScale, inside / width);
    const drawnWidth = fills ? Math.max(width, inside) : width;
    return (
        <div ref={box}>
            <div className="vora-card overflow-hidden" style={{ boxSizing: 'content-box', width: drawnWidth * scale, height: height * scale }}>
                <iframe
                    title="Template preview"
                    srcDoc={EMPTY_PAGE}
                    onLoad={e => handleLoad(e.currentTarget)}
                    style={{ width: drawnWidth, height, maxWidth: 'none', border: 0, transform: `scale(${scale})`, transformOrigin: '0 0' }}
                />
            </div>
            {page && createPortal(children, page.body)}
        </div>
    );
}
