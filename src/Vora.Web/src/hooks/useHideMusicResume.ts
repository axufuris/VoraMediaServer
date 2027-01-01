import { useCallback } from 'react';
import type { SmartListEntry } from '../api/Collections/smartListService';
import { bookService } from '../api/Books/bookService';
import { musicService } from '../api/Music/musicService';
import { podcastService } from '../api/Podcasts/podcastService';
import { useDialog } from '../dialogs';

// The close button on a Continue Listening tile: asks first, as Continue
// Watching does, then takes that queue's point or that episode off. True once
// it is gone.
export function useHideMusicResume(serverId?: string) {
    const dialog = useDialog();

    return useCallback(async (entry: SmartListEntry): Promise<boolean> => {
        const episode = entry.kind === 'PodcastEpisode' ? entry.podcastEpisode : null;
        const point = entry.kind === 'MusicResume' ? entry.musicResume : null;
        const book = entry.kind === 'Audiobook' ? entry.audiobook : null;
        if (!episode && !point && !book) return false;
        const ok = await dialog.confirm({
            title: 'Remove from Continue Listening?',
            message: book
                ? `"${entry.title}" will be removed from this list until you listen to it again. Your place in it is kept.`
                : episode
                ? `"${entry.title}" will be removed from this list until you play it again. You can still find it under Podcasts.`
                : `"${entry.title}" will be removed from this list. You can still play it from your library.`,
            confirmText: 'Remove',
            cancelText: 'Cancel',
        });
        if (!ok) return false;
        try {
            if (episode) await podcastService.hideFromContinueListening(episode.id, serverId);
            else if (book) await bookService.hideFromContinueListening(book.id, serverId);
            else if (point) await musicService.hideResume(point.source, point.sourceId, serverId);
            return true;
        } catch (error) {
            console.error('Failed to hide from Continue Listening', error);
            await dialog.alert({ title: 'Could not remove', message: 'Please try again.', tone: 'danger' });
            return false;
        }
    }, [dialog, serverId]);
}
