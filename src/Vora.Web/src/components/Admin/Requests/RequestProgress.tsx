import { useEffect, useState } from 'react';
import { requestAdminService, type RequestProgressVM } from '../../../api/Discovery/requestAdminService';
import { progressText } from './requestProgressText';

export default function RequestProgress({ requestId, serverId }: { requestId: string; serverId?: string }) {
    const [progress, setProgress] = useState<RequestProgressVM | null>(null);

    useEffect(() => {
        let cancelled = false;
        requestAdminService.getProgress(requestId, serverId)
            .then(loaded => { if (!cancelled) setProgress(loaded); })
            .catch(() => { if (!cancelled) setProgress(null); });
        return () => { cancelled = true; };
    }, [requestId, serverId]);

    if (!progress) return null;
    return (
        <p className="mb-2 text-center text-[11px] leading-snug text-[var(--vora-text-secondary)]">
            {progressText(progress)}
            {progress.message && <span className="block text-[var(--vora-text-muted)]">{progress.message}</span>}
        </p>
    );
}
