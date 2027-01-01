import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { collectionService, type CollectionSummary } from '../../api/Collections/collectionService';
import { errorDetail } from '../../utils/apiError';
import { StorageKeys } from '../../utils/storageKeys';
import Button from '../Client/Primitives/Button';
import EmptyState from '../Client/Primitives/EmptyState';
import MediaGrid from '../Client/Primitives/MediaGrid';
import CreateCollectionModal from './CreateCollectionModal';
import { withHiddenByAdmin } from './hiddenByAdmin';
import LibraryCollectionGrid from './LibraryCollectionGrid';

interface LibraryCollectionsProps {
    library: { id: string; type: string };
    serverId?: string;
    version: number;
    onChanged: () => void;
    emptyText: string;
}

export default function LibraryCollections({ library, serverId, version, onChanged, emptyText }: LibraryCollectionsProps) {
    const navigate = useNavigate();
    const [collections, setCollections] = useState<CollectionSummary[] | null>(null);
    const [failure, setFailure] = useState<string | null>(null);
    const [isCreating, setIsCreating] = useState(false);
    const isAdmin = localStorage.getItem(StorageKeys.isServerAdmin) === 'true';

    useEffect(() => {
        let current = true;
        collectionService.getLibraryCollections(library.id, serverId, isAdmin)
            .then(found => {
                if (!current) return;
                setCollections(found);
                setFailure(null);
            })
            .catch(error => { if (current) setFailure(errorDetail(error, "The server couldn't load the collections")); });
        return () => { current = false; };
    }, [isAdmin, library.id, serverId, version]);

    if (failure) return <EmptyState title="Couldn't load the collections" description={failure} action={<Button type="button" onClick={onChanged}>Try again</Button>} />;
    if (!collections) {
        return (
            <MediaGrid>
                {Array.from({ length: 10 }, (_, index) => <div key={index} className="vora-skeleton aspect-[2/3]" aria-hidden="true" />)}
            </MediaGrid>
        );
    }

    return (
        <>
            {isAdmin && (
                <div className="mb-4 flex justify-end">
                    <Button type="button" size="sm" onClick={() => setIsCreating(true)}>Create collection</Button>
                </div>
            )}
            <CreateCollectionModal isOpen={isCreating} onClose={() => setIsCreating(false)} onSaved={onChanged} activeTab={library.id} libraryType={library.type} />
            <LibraryCollectionGrid
                collections={collections}
                isAdmin={isAdmin}
                serverId={serverId}
                onOpen={collection => { void navigate(`${serverId ? `/server/${serverId}` : ''}/collection/${collection.id}`); }}
                onHiddenChanged={(collection, hidden) => {
                    setCollections(withHiddenByAdmin(collections, collection.id, hidden));
                    onChanged();
                }}
                empty={<EmptyState title="No collections in this library yet" description={emptyText} />}
            />
        </>
    );
}
