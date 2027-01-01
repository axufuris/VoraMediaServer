import { createContext, useContext } from 'react';
import { menuAction, type MenuEntry } from '../Client/Primitives/menuEntries';

export interface CollectionCandidate {
    id: string;
    libraryId: string;
    serverId?: string;
}

export const AddToCollectionContext = createContext<((item: CollectionCandidate) => void) | null>(null);

export const useAddToCollection = (): ((item: CollectionCandidate) => void) | null => useContext(AddToCollectionContext);

export const collectionEntry = (add: (item: CollectionCandidate) => void, item: CollectionCandidate): MenuEntry =>
    menuAction('collection', 'Add to collection…', () => add(item));
