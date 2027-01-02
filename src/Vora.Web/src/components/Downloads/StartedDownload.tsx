import { useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import Button from '../Client/Primitives/Button';
import { downloadsPath } from './downloadsPath';

const SHOWN_MS = 6000;

export default function StartedDownload({ title, serverId, onClose }: { title: string; serverId?: string; onClose: () => void }) {
    const navigate = useNavigate();
    useEffect(() => {
        const timer = window.setTimeout(onClose, SHOWN_MS);
        return () => window.clearTimeout(timer);
    }, [onClose]);

    return (
        <div role="status" className="vora-panel fixed bottom-6 left-1/2 z-[150] flex max-w-[calc(100vw-2rem)] -translate-x-1/2 items-center gap-4 rounded-[var(--vora-shape-card)] px-4 py-3 text-sm shadow-[var(--vora-shadow-overlay)]">
            <span className="min-w-0 truncate">Downloading {title}</span>
            <Button type="button" size="sm" onClick={() => { onClose(); void navigate(downloadsPath(serverId)); }}>Show</Button>
        </div>
    );
}
