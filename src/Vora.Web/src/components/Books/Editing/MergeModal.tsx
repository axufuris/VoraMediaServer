import { useEffect, useState } from 'react';
import { readingEditService, type NamedKind } from '../../../api/Books/readingEditService';
import { useCardsInSteps } from '../../../hooks/useCardsInSteps';
import { errorDetail } from '../../../utils/apiError';
import { searchable } from '../../../utils/searchable';
import Button from '../../Client/Primitives/Button';
import { TextField } from '../../Client/Primitives/Field';
import { Modal } from '../../Common/Modal';
import CatalogOptionList, { type CatalogMatchOption } from '../CatalogOptionList';
import { mergeCandidates, type NamedTarget } from './mergeCandidates';

const WHAT_MOVES: Record<NamedKind, string> = { bookSeries: 'books', person: 'titles', comicSeries: 'issues' };

export default function MergeModal({ target, serverId, onClose, onMerged }: { target: NamedTarget; serverId?: string; onClose: () => void; onMerged: () => void }) {
    const { kind, id, name, libraryId } = target;
    const [options, setOptions] = useState<CatalogMatchOption[] | null>(null);
    const [search, setSearch] = useState('');
    const [pickedKey, setPickedKey] = useState<string | null>(null);
    const [merging, setMerging] = useState(false);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        mergeCandidates({ kind, id, name, libraryId }, serverId)
            .then(found => { if (current) setOptions(found); })
            .catch(error => {
                if (!current) return;
                setOptions([]);
                setFailure(errorDetail(error, "Couldn't load the list"));
            });
        return () => { current = false; };
    }, [id, kind, libraryId, name, serverId]);

    const wanted = searchable(search);
    const shown = (options ?? []).filter(option => searchable(option.title).includes(wanted));
    const drawn = useCardsInSteps(shown.length, 40);
    const picked = options?.find(option => option.key === pickedKey);

    const merge = async () => {
        if (!picked) return;
        setMerging(true);
        setFailure(null);
        try {
            await readingEditService.merge(kind, id, picked.key, serverId);
            onMerged();
            onClose();
        } catch (error) {
            setFailure(errorDetail(error, "Couldn't merge the two"));
            setMerging(false);
        }
    };

    return (
        <Modal isOpen onClose={merging ? () => { } : onClose} size="2xl" surface="gray-900" label={`Merge with ${name}`} cardClassName="flex max-h-[85vh] flex-col overflow-hidden">
            <div className="shrink-0 border-b p-6 max-md:p-4" style={{ borderColor: 'var(--vora-border-subtle)', background: 'var(--vora-bg-canvas)' }}>
                <h2 className="m-0 text-2xl font-bold" style={{ color: 'var(--vora-text-primary)' }}>Merge with {name}</h2>
                <p className="m-0 mt-1 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                    Pick the one that is really the same. Its {WHAT_MOVES[kind]} move here, and Vora remembers its name, so later scans keep them together.
                </p>
                <TextField type="search" value={search} onChange={event => setSearch(event.target.value)} placeholder="Search" aria-label="Search" className="mt-4 w-full" />
            </div>
            <div className="min-h-0 flex-1 overflow-y-auto p-4" aria-busy={options === null}>
                {options === null || shown.length === 0
                    ? <p className="py-12 text-center text-sm" style={{ color: 'var(--vora-text-muted)' }}>{options === null ? 'Loading…' : 'Nothing found.'}</p>
                    : <CatalogOptionList label="Merge with" options={shown.slice(0, drawn)} pickedKey={pickedKey} onPick={setPickedKey} shape={kind === 'person' ? 'circle' : 'poster'} />}
            </div>
            <div className="flex shrink-0 flex-col gap-3 border-t p-5 sm:flex-row sm:items-center sm:justify-between" style={{ borderColor: 'var(--vora-border-subtle)', background: 'var(--vora-bg-canvas)' }}>
                <p className="m-0 min-w-0 text-sm" role={failure ? 'alert' : undefined} style={{ color: failure ? 'var(--vora-danger-text)' : 'var(--vora-text-muted)' }}>
                    {failure ?? (picked ? `${picked.title} becomes part of ${name}` : 'Select the one to merge.')}
                </p>
                <div className="flex shrink-0 gap-3">
                    <Button variant="secondary" type="button" onClick={onClose} disabled={merging}>Cancel</Button>
                    <Button variant="primary" type="button" onClick={() => { void merge(); }} disabled={!picked || merging}>{merging ? 'Merging…' : 'Merge'}</Button>
                </div>
            </div>
        </Modal>
    );
}
