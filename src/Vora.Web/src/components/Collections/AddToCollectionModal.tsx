import React, { useState, useEffect } from 'react';
import { useParams } from 'react-router-dom';
import { collectionService, type CollectionSummary } from '../../api/Collections/collectionService';
import { collectionAdminService, type CreateCollectionRequest } from '../../api/Collections/collectionAdminService';
import { useDialog } from '../../dialogs';
import { Modal, ModalHeader, ModalBody, ModalFooter } from '../Common/Modal';
import Button from '../Client/Primitives/Button';
import { TextField } from '../Client/Primitives/Field';

interface AddToCollectionModalProps {
    isOpen: boolean;
    onClose: () => void;
    mediaId: string;
    libraryId: string;
    mediaType: string;
    initialCollectionIds: string[];
    onSaved: () => void;
    // The server the item is on, when that is not the one in the address bar.
    serverId?: string;
    addedWithIt?: string[];
}

const librariesAndGlobal = async (libraryId: string, serverId?: string): Promise<CollectionSummary[]> => {
    const [own, global] = await Promise.all([
        collectionService.getLibraryCollections(libraryId, serverId, true),
        collectionService.getGlobalCollections(serverId, true),
    ]);
    const listed = new Set(own.map(collection => collection.id));
    return [...own, ...global.filter(collection => !listed.has(collection.id))].sort((a, b) => a.title.localeCompare(b.title));
};

export default function AddToCollectionModal({
    isOpen, onClose, mediaId, libraryId, mediaType, initialCollectionIds, onSaved, serverId: serverIdProp, addedWithIt = [] }: AddToCollectionModalProps) {
    const dialog = useDialog();
    const { serverId: routeServerId } = useParams<{ serverId?: string }>();
    const serverId = serverIdProp ?? routeServerId;
    const [collections, setCollections] = useState<CollectionSummary[]>([]);
    const [checkedIds, setCheckedIds] = useState<Set<string>>(new Set());
    const [loading, setLoading] = useState(true);

    const [isCreating, setIsCreating] = useState(false);
    const [newTitle, setNewTitle] = useState('');
    const [isGlobal, setIsGlobal] = useState(mediaType === 'Episode');

    useEffect(() => {
        if (isOpen) {
            const fetchCollections = () => {
                setLoading(true);
                const fetchPromise = mediaType === 'Reading'
                    ? librariesAndGlobal(libraryId, serverId)
                    : mediaType === 'Episode' || !libraryId
                    ? collectionService.getGlobalCollections(serverId, true)
                    : collectionService.getLibraryCollections(libraryId, serverId, true);

                fetchPromise
                    .then(data => setCollections(data))
                    .catch(console.error)
                    .finally(() => setLoading(false));
            };

            const timeoutId = window.setTimeout(() => {
                setCheckedIds(new Set(initialCollectionIds));
                setIsCreating(false);
                setNewTitle('');
                fetchCollections();
            }, 0);
            return () => window.clearTimeout(timeoutId);
        }
    }, [isOpen, initialCollectionIds, serverId, mediaType, libraryId]);

    const addAll = async (collectionId: string) => {
        for (const id of [mediaId, ...addedWithIt]) await collectionAdminService.addToCollection(collectionId, id, serverId);
    };

    const toggleCollection = async (collectionId: string) => {
        const isCurrentlyChecked = checkedIds.has(collectionId);

        const newChecked = new Set(checkedIds);
        if (isCurrentlyChecked) newChecked.delete(collectionId);
        else newChecked.add(collectionId);
        setCheckedIds(newChecked);

        try {
            if (isCurrentlyChecked) {
                await collectionAdminService.removeFromCollection(collectionId, mediaId, serverId);
            } else {
                await addAll(collectionId);
            }
            onSaved();
        } catch {
            setCheckedIds(prev => {
                const reverted = new Set(prev);
                if (isCurrentlyChecked) reverted.add(collectionId);
                else reverted.delete(collectionId);
                return reverted;
            });
            await dialog.alert('Failed to update collection.');
        }
    };

    const handleCreateCollection = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!newTitle.trim()) return;

        try {
            const req: CreateCollectionRequest = {
                title: newTitle,
                defaultSort: 'ReleaseDateAsc',
                libraryId: isGlobal ? undefined : libraryId,
                autoSyncChronology: false,
                systemGenerated: false
            };
            const newId = await collectionAdminService.createCollection(req, serverId);

            await addAll(newId);

            setNewTitle('');
            setIsCreating(false);
            onSaved();
            onClose();
        } catch (error) {
            await dialog.alert('Failed to create collection.');
            console.error(error);
        }
    };

    return (
        <Modal isOpen={isOpen} onClose={onClose} size="md" cardClassName="flex flex-col max-h-[80vh]">
            <ModalHeader title={addedWithIt.length > 0 ? `Add ${addedWithIt.length + 1} titles to a collection` : 'Add to Collection'} onClose={onClose} />

            <ModalBody className="space-y-2">
                {loading ? (
                    <div className="text-center text-[var(--vora-text-muted)] py-4">Loading...</div>
                ) : collections.length === 0 ? (
                    <div className="text-center text-[var(--vora-text-muted)] py-4">No collections available.</div>
                ) : (
                    collections.map(c => (
                        <label key={c.id} className="flex items-center gap-3 p-3 bg-[var(--vora-bg-raised)] rounded-lg border border-[var(--vora-border-subtle)] hover:border-[var(--vora-accent-500)] cursor-pointer transition-colors">
                            <input
                                type="checkbox"
                                checked={checkedIds.has(c.id)}
                                disabled={addedWithIt.length > 0 && checkedIds.has(c.id)}
                                onChange={() => toggleCollection(c.id)}
                                className="w-5 h-5 accent-[var(--vora-accent-500)] cursor-pointer"
                            />
                            <div className="flex-1">
                                <h4 className="font-bold text-[var(--vora-text-secondary)]">{c.title}</h4>
                                <p className="text-xs text-[var(--vora-text-muted)]">{c.systemGenerated ? 'System Collection' : 'Custom Collection'}</p>
                            </div>
                        </label>
                    ))
                )}
            </ModalBody>

            <ModalFooter>
                {!isCreating ? (
                    <Button variant="secondary" size="sm" onClick={() => setIsCreating(true)} className="w-full">
                        + Create New Collection
                    </Button>
                ) : (
                    <form onSubmit={handleCreateCollection} className="space-y-4">
                        <div>
                            <label className="block text-xs text-[var(--vora-text-muted)] mb-1">Collection Name</label>
                            <TextField type="text" value={newTitle} onChange={e => setNewTitle(e.target.value)} autoFocus className="w-full" required />
                        </div>

                        {mediaType !== 'Episode' && (
                            <div className="flex items-center gap-2">
                                <input type="checkbox" id="globalCheck" checked={isGlobal} onChange={e => setIsGlobal(e.target.checked)} className="accent-[var(--vora-accent-500)] cursor-pointer" />
                                <label htmlFor="globalCheck" className="text-sm text-[var(--vora-text-secondary)] cursor-pointer">Make this a Global Collection</label>
                            </div>
                        )}

                        <div className="flex gap-2">
                            <Button variant="secondary" size="sm" type="button" onClick={() => setIsCreating(false)} className="flex-1">Cancel</Button>
                            <Button variant="primary" size="sm" type="submit" className="flex-1">Create</Button>
                        </div>
                    </form>
                )}
            </ModalFooter>
        </Modal>
    );
}
