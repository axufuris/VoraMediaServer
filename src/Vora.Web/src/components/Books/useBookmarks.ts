import { useCallback, useEffect, useState } from 'react';
import { bookService, type Bookmark } from '../../api/Books/bookService';
import { useDialog } from '../../dialogs';
import { formatPlaybackTime } from '../../utils/playbackTime';

const CHANGED = 'vora:book-bookmarks-changed';

export interface Bookmarks {
    items: Bookmark[];
    add: (positionSeconds: number) => Promise<void>;
    edit: (bookmark: Bookmark) => Promise<void>;
    remove: (bookmark: Bookmark) => Promise<void>;
}

export function useBookmarks(bookId: string, serverId?: string): Bookmarks {
    const dialog = useDialog();
    const [items, setItems] = useState<Bookmark[]>([]);

    useEffect(() => {
        let current = true;
        const load = () => {
            bookService.getBookmarks(bookId, serverId)
                .then(bookmarks => { if (current) setItems(bookmarks); })
                .catch(error => console.error('Failed to load the bookmarks', error));
        };
        const onChanged = (event: Event) => {
            if (event instanceof CustomEvent && event.detail === bookId) load();
        };
        load();
        window.addEventListener(CHANGED, onChanged);
        return () => {
            current = false;
            window.removeEventListener(CHANGED, onChanged);
        };
    }, [bookId, serverId]);

    const change = useCallback(async (send: () => Promise<void>) => {
        try {
            await send();
            window.dispatchEvent(new CustomEvent(CHANGED, { detail: bookId }));
        } catch (error) {
            console.error('Failed to change the bookmarks', error);
            await dialog.alert({ title: 'Could not save the bookmark', message: 'Please try again.', tone: 'danger' });
        }
    }, [bookId, dialog]);

    const add = useCallback(async (positionSeconds: number) => {
        const note = await dialog.prompt({
            title: 'Add bookmark',
            message: `At ${formatPlaybackTime(positionSeconds)}. A note is optional.`,
            placeholder: 'Note',
            confirmText: 'Add',
        });
        if (note === null) return;
        await change(() => bookService.addBookmark(bookId, positionSeconds, note.trim() || null, serverId));
    }, [bookId, change, dialog, serverId]);

    const edit = useCallback(async (bookmark: Bookmark) => {
        const note = await dialog.prompt({
            title: 'Edit bookmark',
            message: `At ${formatPlaybackTime(bookmark.positionSeconds)}.`,
            placeholder: 'Note',
            defaultValue: bookmark.note ?? '',
            confirmText: 'Save',
        });
        if (note === null) return;
        await change(() => bookService.editBookmark(bookId, bookmark.id, note.trim() || null, serverId));
    }, [bookId, change, dialog, serverId]);

    const remove = useCallback(async (bookmark: Bookmark) => {
        const confirmed = await dialog.confirm({
            title: 'Delete bookmark?',
            message: bookmark.note || `The bookmark at ${formatPlaybackTime(bookmark.positionSeconds)} will be deleted.`,
            confirmText: 'Delete',
            tone: 'danger',
        });
        if (confirmed) await change(() => bookService.deleteBookmark(bookId, bookmark.id, serverId));
    }, [bookId, change, dialog, serverId]);

    return { items, add, edit, remove };
}
