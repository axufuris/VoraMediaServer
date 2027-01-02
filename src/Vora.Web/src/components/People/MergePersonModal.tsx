import { useEffect, useState } from 'react';
import { videoPeopleService, type TaggedPerson, type VideoPerson } from '../../api/Media/videoPeopleService';
import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import { errorDetail } from '../../utils/apiError';
import CatalogOptionList from '../Books/CatalogOptionList';
import Button from '../Client/Primitives/Button';
import { TextField } from '../Client/Primitives/Field';
import { Modal, ModalHeader } from '../Common/Modal';
import { peopleMatching, videoCountLabel } from './people';

export default function MergePersonModal({ person, serverId, onClose, onMerged }: { person: TaggedPerson; serverId?: string; onClose: () => void; onMerged: () => void }) {
    const [people, setPeople] = useState<VideoPerson[] | null>(null);
    const [search, setSearch] = useState('');
    const [pickedId, setPickedId] = useState<string | null>(null);
    const [merging, setMerging] = useState(false);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        videoPeopleService.getPeople(undefined, serverId)
            .then(found => { if (current) setPeople(found.filter(each => each.id !== person.id)); })
            .catch(error => {
                if (!current) return;
                setPeople([]);
                setFailure(errorDetail(error, "Couldn't load the list"));
            });
        return () => { current = false; };
    }, [person.id, serverId]);

    const shown = peopleMatching(people ?? [], search);
    const drawn = useCardsInSteps(shown.length, 40);
    const picked = people?.find(each => each.id === pickedId);

    const merge = async () => {
        if (!picked) return;
        setMerging(true);
        setFailure(null);
        try {
            await videoPeopleService.mergePeople(person.id, picked.id, serverId);
            onMerged();
            onClose();
        } catch (error) {
            setFailure(errorDetail(error, "Couldn't merge the two"));
            setMerging(false);
        }
    };

    return (
        <Modal isOpen onClose={merging ? () => undefined : onClose} size="lg" surface="gray-900" label={`Merge with ${person.name}`} cardClassName="flex max-h-[85vh] flex-col overflow-hidden">
            <ModalHeader title={`Merge with ${person.name}`} subtitle="Pick the one who is really the same person. Their videos move here and the other name goes away." onClose={onClose} closeDisabled={merging} />
            <div className="px-5 pt-4"><TextField type="search" value={search} onChange={event => setSearch(event.target.value)} placeholder="Search people" aria-label="Search people" className="w-full" /></div>
            <div className="min-h-0 flex-1 overflow-y-auto p-5" aria-busy={people === null}>
                {shown.length === 0
                    ? <p className="py-8 text-center text-sm" style={{ color: 'var(--vora-text-muted)' }}>{people === null ? 'Loading…' : 'Nobody found.'}</p>
                    : (
                        <CatalogOptionList
                            label="Merge with"
                            shape="circle"
                            options={shown.slice(0, drawn).map(each => ({ key: each.id, title: each.name, lines: [videoCountLabel(each.videoCount)], coverUrl: each.photoUrl }))}
                            pickedKey={pickedId}
                            onPick={setPickedId}
                        />
                    )}
            </div>
            <div className="flex shrink-0 items-center justify-between gap-3 border-t border-[var(--vora-border-subtle)] p-5 max-md:flex-col max-md:items-stretch">
                <p className="m-0 min-w-0 text-sm" role={failure ? 'alert' : undefined} style={{ color: failure ? 'var(--vora-danger-text)' : 'var(--vora-text-muted)' }}>
                    {failure ?? (picked ? `${picked.name} becomes ${person.name}. This can't be undone.` : 'Pick one person.')}
                </p>
                <div className="flex shrink-0 justify-end gap-3">
                    <Button type="button" variant="secondary" disabled={merging} onClick={onClose}>Cancel</Button>
                    <Button type="button" variant="primary" disabled={!picked || merging} onClick={() => { void merge(); }}>{merging ? 'Merging…' : 'Merge'}</Button>
                </div>
            </div>
        </Modal>
    );
}
