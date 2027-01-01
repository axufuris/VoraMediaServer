import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { playlistService, type PlaylistItemVM } from '../api/Collections/playlistService';
import { issueLabel } from '../utils/comicLabels';

export const PLAYLIST_PARAM = 'playlist';

export interface NextInPlaylist {
    id: string;
    title: string;
    detail?: string | null;
    coverUrl?: string | null;
    hidesSpoilers?: boolean;
}

const isFinished = (item: PlaylistItemVM): boolean => (item.book ?? item.comicIssue)?.isFinished ?? item.isPlayed;

export function nextUnfinished(items: PlaylistItemVM[], currentId: string): NextInPlaylist | null {
    const at = items.findIndex(item => item.mediaItemId === currentId);
    const next = at < 0 ? undefined : items.slice(at + 1).find(item => !isFinished(item));
    if (!next) return null;
    const { book, comicIssue } = next;
    return {
        id: next.mediaItemId,
        title: comicIssue?.seriesTitle ?? book?.title ?? next.title,
        detail: comicIssue ? issueLabel(comicIssue) : book?.authors,
        coverUrl: comicIssue?.coverUrl ?? book?.coverUrl ?? next.posterUrl,
        hidesSpoilers: (comicIssue ?? book)?.hidesSpoilers,
    };
}

export function useNextInPlaylist(currentId: string, serverId?: string): { playlistId?: string; next: NextInPlaylist | null } {
    const playlistId = useSearchParams()[0].get(PLAYLIST_PARAM) ?? undefined;
    const [loaded, setLoaded] = useState<{ key: string; next: NextInPlaylist | null } | null>(null);
    const key = `${serverId}|${playlistId}|${currentId}`;

    useEffect(() => {
        if (!playlistId) return;
        let current = true;
        playlistService.getPlaylist(playlistId, serverId)
            .then(playlist => { if (current) setLoaded({ key, next: nextUnfinished(playlist.items, currentId) }); })
            .catch(error => console.warn('Failed to find what comes next in the playlist', error));
        return () => { current = false; };
    }, [currentId, key, playlistId, serverId]);

    return { playlistId, next: loaded?.key === key ? loaded.next : null };
}
