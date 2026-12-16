import { useCallback, useEffect, useState } from 'react';
import type { SmartListEntry } from '../../../../api/Collections/smartListService';
import { musicService } from '../../../../api/Music/musicService';
import { useSignalREvent } from '../../../../hooks/useSignalREvent';

export const MUSIC_RESUME_LIMIT = 10;

// The Music page's Continue Listening: the music queues left part way, without
// the podcast episodes Home's row mixes in (they have the Podcasts page). They
// load with the page and reload when the server says the row changed for this
// profile, here or on another device.
export function useMusicResume(serverId?: string) {
    const [items, setItems] = useState<SmartListEntry[]>([]);

    const reload = useCallback(() => {
        musicService.getContinueListening(MUSIC_RESUME_LIMIT, serverId, { podcasts: false })
            .then(setItems)
            .catch(err => console.error('Failed to load Continue Listening', err));
    }, [serverId]);

    useEffect(() => { reload(); }, [reload]);
    useSignalREvent<string>('MusicResumeUpdated', reload);

    return { items, reload };
}
