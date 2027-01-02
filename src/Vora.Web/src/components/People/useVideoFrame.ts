import { useEffect, useState } from 'react';
import { videoPeopleService } from '../../api/Media/videoPeopleService';
import { errorDetail } from '../../utils/apiError';

const SETTLE_MS = 250;

interface VideoFrame {
    key: string;
    url?: string;
    failure?: string;
}

export function useVideoFrame(mediaItemId: string | undefined, seconds: number, serverId?: string): { url?: string; failure?: string; isLoading: boolean } {
    const [frame, setFrame] = useState<VideoFrame | null>(null);
    const key = `${mediaItemId ?? ''}|${seconds}`;

    useEffect(() => {
        if (!mediaItemId) return;
        const stop = new AbortController();
        const timer = window.setTimeout(() => {
            videoPeopleService.getFrame(mediaItemId, seconds, serverId, stop.signal)
                .then(blob => { if (!stop.signal.aborted) setFrame({ key, url: URL.createObjectURL(blob) }); })
                .catch(error => { if (!stop.signal.aborted) setFrame({ key, failure: errorDetail(error, "Couldn't read that moment of the video") }); });
        }, SETTLE_MS);
        return () => {
            window.clearTimeout(timer);
            stop.abort();
        };
    }, [key, mediaItemId, seconds, serverId]);

    const shownUrl = frame?.url;
    useEffect(() => () => { if (shownUrl) URL.revokeObjectURL(shownUrl); }, [shownUrl]);

    return { url: shownUrl, failure: frame?.key === key ? frame.failure : undefined, isLoading: !!mediaItemId && frame?.key !== key };
}
