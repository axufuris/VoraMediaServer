import { useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { applyTheme } from '../../../theme/applyTheme';
import type { ThemeManifest } from '../../../theme/types';

const EMPTY_PAGE = '<!doctype html><html><head></head><body style="margin:0"></body></html>';

/**
 * Draws its children in a page of their own that wears `manifest`, `width` pixels wide and shrunk to fit,
 * so the template's variables never reach the admin page around it.
 */
export default function TemplatePreviewFrame({ manifest, width, height, children }: { manifest: ThemeManifest; width: number; height: number; children: ReactNode }) {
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

    const scale = Math.min(1, room / width);
    return (
        <div ref={box} className="flex justify-center overflow-hidden" style={{ height: height * scale }}>
            <div style={{ width: width * scale, height: height * scale }}>
                <iframe
                    title="Template preview"
                    srcDoc={EMPTY_PAGE}
                    onLoad={e => handleLoad(e.currentTarget)}
                    style={{ width, height, border: 0, transform: `scale(${scale})`, transformOrigin: '0 0' }}
                />
            </div>
            {page && createPortal(children, page.body)}
        </div>
    );
}
