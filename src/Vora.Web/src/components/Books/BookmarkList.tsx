import type { Bookmark } from '../../api/Books/bookService';
import { formatPlaybackTime } from '../../utils/playbackTime';
import IconButton from '../Client/Primitives/IconButton';
import MenuItem from '../Client/Primitives/MenuItem';
import type { Bookmarks } from './useBookmarks';

interface BookmarkListProps {
    bookmarks: Bookmarks;
    onSelect: (bookmark: Bookmark) => void;
}

export default function BookmarkList({ bookmarks, onSelect }: BookmarkListProps) {
    return (
        <ul aria-label="Bookmarks" className="m-0 list-none space-y-1 p-0">
            {bookmarks.items.map(bookmark => {
                const time = formatPlaybackTime(bookmark.positionSeconds);
                return (
                    <li key={bookmark.id} className="flex items-center gap-1">
                        <MenuItem type="button" onClick={() => onSelect(bookmark)} className="min-w-0 flex-1 rounded-md">
                            <span className="flex min-w-0 flex-col">
                                <span className="truncate" title={bookmark.note ?? undefined}>{bookmark.note || bookmark.chapterTitle || time}</span>
                                <span className="truncate text-xs tabular-nums opacity-75">
                                    {bookmark.note && bookmark.chapterTitle ? `${bookmark.chapterTitle} · ${time}` : time}
                                </span>
                            </span>
                        </MenuItem>
                        <IconButton type="button" aria-label={`Edit the bookmark at ${time}`} title="Edit note" onClick={() => { void bookmarks.edit(bookmark); }} className="h-8 w-8 shrink-0">
                            <svg aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="M12 20h9M16.5 3.5a2.1 2.1 0 013 3L7 19l-4 1 1-4z" /></svg>
                        </IconButton>
                        <IconButton type="button" aria-label={`Delete the bookmark at ${time}`} title="Delete" onClick={() => { void bookmarks.remove(bookmark); }} className="h-8 w-8 shrink-0">
                            <svg aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="M3 6h18M19 6l-1 14a2 2 0 01-2 2H8a2 2 0 01-2-2L5 6M10 11v6M14 11v6" /></svg>
                        </IconButton>
                    </li>
                );
            })}
        </ul>
    );
}
