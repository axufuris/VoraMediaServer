import { useState, type ReactNode } from 'react';
import StartDownloadDialog from './StartDownloadDialog';
import { StartDownloadContext, type DownloadRequest } from './startDownload';
import StartedDownload from './StartedDownload';

export default function StartDownloadProvider({ serverId, children }: { serverId?: string; children: ReactNode }) {
    const [request, setRequest] = useState<DownloadRequest | null>(null);
    const [started, setStarted] = useState<DownloadRequest | null>(null);
    return (
        <StartDownloadContext.Provider value={setRequest}>
            {children}
            {request && <StartDownloadDialog key={request.id} request={request} onStarted={() => setStarted(request)} onClose={() => setRequest(null)} />}
            {started && <StartedDownload key={started.id} title={started.title} serverId={serverId} onClose={() => setStarted(null)} />}
        </StartDownloadContext.Provider>
    );
}
