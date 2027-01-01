import { useCallback, useMemo, useState, type ReactNode } from 'react';
import { collectionAdminService } from '../../api/Collections/collectionAdminService';
import { useDialog } from '../../dialogs';
import { errorDetail } from '../../utils/apiError';
import { StorageKeys } from '../../utils/storageKeys';
import { AddToCollectionContext, type CollectionCandidate } from './addToCollection';
import AddToCollectionModal from './AddToCollectionModal';

const nothingToReload = () => undefined;

export default function AddToCollectionProvider({ children }: { children: ReactNode }) {
    const dialog = useDialog();
    const [chosen, setChosen] = useState<{ item: CollectionCandidate; holding: string[] } | null>(null);
    const isAdmin = localStorage.getItem(StorageKeys.isServerAdmin) === 'true';

    const choose = useCallback(async (item: CollectionCandidate) => {
        try {
            setChosen({ item, holding: await collectionAdminService.getCollectionsHolding(item.id, item.serverId) });
        } catch (error) {
            await dialog.alert({ title: "Couldn't open the collections", message: errorDetail(error, 'Please try again.'), tone: 'danger' });
        }
    }, [dialog]);
    const open = useMemo(() => (isAdmin ? (item: CollectionCandidate) => { void choose(item); } : null), [choose, isAdmin]);

    return (
        <AddToCollectionContext.Provider value={open}>
            {children}
            {chosen && (
                <AddToCollectionModal
                    isOpen
                    onClose={() => setChosen(null)}
                    mediaId={chosen.item.id}
                    libraryId={chosen.item.libraryId}
                    mediaType="Reading"
                    initialCollectionIds={chosen.holding}
                    onSaved={nothingToReload}
                    serverId={chosen.item.serverId}
                />
            )}
        </AddToCollectionContext.Provider>
    );
}
