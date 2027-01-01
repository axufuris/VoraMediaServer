import { createContext, useContext } from 'react';
import type { BookFormat } from '../../api/Books/bookService';
import type { PlaylistItemKind } from './AddToPlaylistModal';

export interface PlaylistCandidate {
    id: string;
    kind: PlaylistItemKind;
    serverId?: string;
}

export const AddToPlaylistContext = createContext<((item: PlaylistCandidate) => void) | null>(null);

export const useAddToPlaylist = (): ((item: PlaylistCandidate) => void) | null => useContext(AddToPlaylistContext);

export const bookPlaylistKind = (format?: BookFormat): PlaylistItemKind => (format === 'EBook' ? 'books' : 'audiobooks');
