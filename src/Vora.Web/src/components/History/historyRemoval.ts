import { getResponseStatus } from '../../api/client';
import type { RemovedHistoryVM } from '../../api/Media/historyService';
import type { DialogApi } from '../../dialogs/useDialog';

// One line of a history page: a single play, or a group with every play in it.
export interface HistoryEntry {
    title: string;
    ids: string[];
}

export type HistoryKind = 'watch' | 'music' | 'audiobooks' | 'ebooks' | 'comics';

const EFFECT: Record<HistoryKind, string> = {
    watch: 'Most Watched and Popular. Watched marks, resume points and Continue Watching stay as they are.',
    music: 'Recently Played, top songs and Popular. Likes, ratings and playlists stay as they are.',
    audiobooks: 'your listening history. Your place in the book, its finished mark and its bookmarks stay as they are.',
    ebooks: 'your reading history. Your place in the book, its finished mark and its bookmarks stay as they are.',
    comics: 'your reading history. Your place in the comic and its finished mark stay as they are.',
};

export function confirmationText(entry: HistoryEntry, kind: HistoryKind): string {
    const [one, many] = kind === 'ebooks' || kind === 'comics' ? ['entry', 'entries'] : ['play', 'plays'];
    const plays = entry.ids.length === 1 ? `This ${one}` : `These ${entry.ids.length} ${many}`;
    const verbs = entry.ids.length === 1 ? 'is deleted from the history and stops' : 'are deleted from the history and stop';
    return `${entry.title}\n\n${plays} ${verbs} counting in ${EFFECT[kind]}\n\nThis can't be undone.`;
}

function failureText(status: number | undefined): string {
    if (status === 403) return "This profile can't remove plays from the history. Ask an admin to do it.";
    if (status === 404) return 'This server needs an update before it can remove plays from the history.';
    return 'Something went wrong. Please try again.';
}

// Resolves to whether the page should load again: something may have gone, or
// the profile lost the permission and its rows lose the option.
export async function removeWithConfirmation(
    dialog: Pick<DialogApi, 'confirm' | 'alert'>,
    entry: HistoryEntry,
    kind: HistoryKind,
    remove: (ids: string[]) => Promise<RemovedHistoryVM>,
): Promise<boolean> {
    const confirmed = await dialog.confirm({
        title: 'Remove from history?',
        message: confirmationText(entry, kind),
        confirmText: 'Remove',
        tone: 'danger',
    });
    if (!confirmed) return false;

    try {
        const result = await remove(entry.ids);
        if (result.stillPlaying > 0) {
            await dialog.alert({
                title: 'Still playing',
                message: result.removed > 0
                    ? 'One of these is still playing, so it was kept. Remove it once it has stopped.'
                    : 'This is still playing. Remove it once it has stopped.',
            });
        } else if (result.removed === 0) {
            await dialog.alert({ title: 'Nothing removed', message: 'It is no longer in the history, or it belongs to another profile.' });
        }
        return true;
    } catch (error) {
        console.error('Failed to remove from history:', error);
        const status = getResponseStatus(error);
        await dialog.alert({
            title: 'Could not remove it',
            message: failureText(status),
            tone: 'danger',
        });
        return status === 403;
    }
}
