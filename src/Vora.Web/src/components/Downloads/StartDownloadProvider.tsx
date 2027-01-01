import { useState, type ReactNode } from 'react';
import type { DownloadTarget } from '../../offline/downloadManager';
import StartDownloadDialog from './StartDownloadDialog';
import { StartDownloadContext } from './startDownload';
import StartedDownload from './StartedDownload';

export default function StartDownloadProvider({ serverId, children }: { serverId?: string; children: ReactNode }) {
    const [target, setTarget] = useState<DownloadTarget | null>(null);
    const [started, setStarted] = useState<DownloadTarget | null>(null);
    return (
        <StartDownloadContext.Provider value={setTarget}>
            {children}
            {target && <StartDownloadDialog key={target.id} target={target} onStarted={() => setStarted(target)} onClose={() => setTarget(null)} />}
            {started && <StartedDownload key={started.id} title={started.title} serverId={serverId} onClose={() => setStarted(null)} />}
        </StartDownloadContext.Provider>
    );
}
