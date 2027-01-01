import { useState, type ReactNode } from 'react';
import { AddToPlaylistContext, type PlaylistCandidate } from './addToPlaylist';
import AddToPlaylistModal from './AddToPlaylistModal';

export default function AddToPlaylistProvider({ children }: { children: ReactNode }) {
    const [item, setItem] = useState<PlaylistCandidate | null>(null);
    return (
        <AddToPlaylistContext.Provider value={setItem}>
            {children}
            {item && <AddToPlaylistModal isOpen onClose={() => setItem(null)} mediaId={item.id} kind={item.kind} serverId={item.serverId} />}
        </AddToPlaylistContext.Provider>
    );
}
