import { useEffect, useState, type FormEvent } from 'react';
import { readingEditService, type KnownNames } from '../../../api/Books/readingEditService';
import { useDialog } from '../../../dialogs';
import { errorDetail } from '../../../utils/apiError';
import Button from '../../Client/Primitives/Button';
import CloseButton from '../../Client/Primitives/CloseButton';
import { TextField } from '../../Client/Primitives/Field';
import { Modal } from '../../Common/Modal';
import type { NamedTarget } from './mergeCandidates';

export default function NamesModal({ target, serverId, onClose, onChanged }: { target: NamedTarget; serverId?: string; onClose: () => void; onChanged: (renamed?: string) => void }) {
    const { kind, id } = target;
    const dialog = useDialog();
    const [known, setKnown] = useState<KnownNames | null>(null);
    const [name, setName] = useState(target.name);
    const [added, setAdded] = useState('');
    const [busy, setBusy] = useState(false);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        readingEditService.getNames(kind, id, serverId)
            .then(found => {
                if (!current) return;
                setKnown(found);
                setName(found.name);
            })
            .catch(error => { if (current) setFailure(errorDetail(error, "Couldn't load the names")); });
        return () => { current = false; };
    }, [id, kind, serverId]);

    const attempt = async (work: () => Promise<void>, renamed?: string) => {
        setBusy(true);
        setFailure(null);
        try {
            await work();
            setKnown(await readingEditService.getNames(kind, id, serverId));
            onChanged(renamed);
        } catch (error) {
            setFailure(errorDetail(error, "Couldn't save that"));
        } finally {
            setBusy(false);
        }
    };

    const rename = (event: FormEvent) => {
        event.preventDefault();
        const wanted = name.trim();
        if (wanted && wanted !== known?.name) void attempt(() => readingEditService.rename(kind, id, wanted, serverId), wanted);
    };
    const add = (event: FormEvent) => {
        event.preventDefault();
        const wanted = added.trim();
        if (wanted) void attempt(async () => {
            await readingEditService.addPersonName(id, wanted, serverId);
            setAdded('');
        });
    };
    const remove = async (nameId: string, label: string) => {
        if (await dialog.confirm({ title: `Remove “${label}”?`, message: 'The library is scanned again, and titles filed under that name become separate again.', confirmText: 'Remove', tone: 'danger' })) {
            await attempt(() => readingEditService.forgetName(kind, id, nameId, serverId));
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="lg" surface="gray-900" label="Names" cardClassName="flex max-h-[85vh] flex-col overflow-hidden">
            <div className="flex shrink-0 items-start justify-between gap-4 border-b p-6 max-md:p-4" style={{ borderColor: 'var(--vora-border-subtle)', background: 'var(--vora-bg-canvas)' }}>
                <div>
                    <h2 className="m-0 text-2xl font-bold" style={{ color: 'var(--vora-text-primary)' }}>{kind === 'comicSeries' ? 'Other names' : 'Names'}</h2>
                    <p className="m-0 mt-1 text-sm" style={{ color: 'var(--vora-text-muted)' }}>Files that use any of these names are kept together here.</p>
                </div>
                <CloseButton onClick={onClose} />
            </div>
            <div className="min-h-0 flex-1 space-y-6 overflow-y-auto p-6 max-md:p-4">
                {kind !== 'comicSeries' && (
                    <form onSubmit={rename}>
                        <label htmlFor="reading-name" className="mb-1 block text-sm font-semibold" style={{ color: 'var(--vora-text-secondary)' }}>Shown as</label>
                        <div className="flex gap-2">
                            <TextField id="reading-name" value={name} onChange={event => setName(event.target.value)} className="min-w-0 flex-1" />
                            <Button type="submit" variant="primary" disabled={busy || !known || name.trim() === '' || name.trim() === known.name}>Rename</Button>
                        </div>
                    </form>
                )}
                <div>
                    <h3 className="m-0 mb-2 text-sm font-semibold" style={{ color: 'var(--vora-text-secondary)' }}>{kind === 'person' ? 'Pen names and other spellings' : 'Other names'}</h3>
                    {known && known.otherNames.length === 0 && <p className="m-0 text-sm" style={{ color: 'var(--vora-text-muted)' }}>None yet. Merging adds them here.</p>}
                    <ul className="m-0 list-none space-y-2 p-0">
                        {known?.otherNames.map(other => (
                            <li key={other.id} className="flex items-center justify-between gap-3 rounded-lg border px-3 py-2" style={{ borderColor: 'var(--vora-border-subtle)' }}>
                                <span className="min-w-0 break-words" style={{ color: 'var(--vora-text-primary)' }}>{other.name}</span>
                                <Button type="button" size="xs" variant="ghost" disabled={busy} aria-label={`Remove ${other.name}`} onClick={() => { void remove(other.id, other.name); }}>Remove</Button>
                            </li>
                        ))}
                    </ul>
                    {kind === 'person' && (
                        <form onSubmit={add} className="mt-3 flex gap-2">
                            <TextField value={added} onChange={event => setAdded(event.target.value)} placeholder="Add a pen name" aria-label="Add a pen name" className="min-w-0 flex-1" />
                            <Button type="submit" variant="secondary" disabled={busy || added.trim() === ''}>Add</Button>
                        </form>
                    )}
                </div>
                {failure && <p className="m-0 text-sm" role="alert" style={{ color: 'var(--vora-danger-text)' }}>{failure}</p>}
            </div>
        </Modal>
    );
}
