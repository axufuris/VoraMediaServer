import { useEffect, useId, useState, type FormEvent } from 'react';
import { readingEditService, type EditedKind } from '../../../api/Books/readingEditService';
import { errorDetail } from '../../../utils/apiError';
import { ratingChoices } from '../../../utils/contentRatings';
import Button from '../../Client/Primitives/Button';
import CloseButton from '../../Client/Primitives/CloseButton';
import { SelectField, TextArea, TextField } from '../../Client/Primitives/Field';
import { TabStrip, type TabDefinition } from '../../Client/Primitives/Tabs';
import ArtworkPicker from '../../Common/ArtworkPicker';
import LockToggle from '../../Common/LockToggle';
import { Modal } from '../../Common/Modal';
import { draftOf, editsFrom, fieldsOf, type Draft, type ReadingField } from './readingFields';
import { useCoverChoices } from './useCoverChoices';

type EditTab = 'details' | 'cover';
const TABS: TabDefinition<EditTab>[] = [{ key: 'details', label: 'Details' }, { key: 'cover', label: 'Cover' }];
const COVER_LOCK = 'PosterUrl';
const FORM_ID = 'reading-details-form';

interface EditReadingDetailsModalProps {
    kind: EditedKind;
    id: string;
    squareCovers?: boolean;
    serverId?: string;
    onClose: () => void;
    onSaved: () => void;
}

export default function EditReadingDetailsModal({ kind, id, squareCovers, serverId, onClose, onSaved }: EditReadingDetailsModalProps) {
    const [tab, setTab] = useState<EditTab>('details');
    const [draft, setDraft] = useState<Draft | null>(null);
    const [locks, setLocks] = useState<string[]>([]);
    const [saving, setSaving] = useState(false);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        let current = true;
        readingEditService.getEdits(kind, id, serverId)
            .then(edits => {
                if (!current) return;
                setDraft(draftOf(edits));
                setLocks(edits.lockedFields);
            })
            .catch(error => { if (current) setFailure(errorDetail(error, "Couldn't load the details")); });
        return () => { current = false; };
    }, [id, kind, serverId]);

    const toggleLock = (lock: string) => setLocks(known => known.includes(lock) ? known.filter(each => each !== lock) : [...known, lock]);
    const change = (key: string, lock: string, value: string) => {
        setDraft(known => known && { ...known, [key]: value });
        setLocks(known => known.includes(lock) ? known : [...known, lock]);
    };

    const save = async (event?: FormEvent) => {
        event?.preventDefault();
        if (!draft) return;
        if (draft.title.trim() === '') {
            setTab('details');
            setFailure('Give it a title.');
            return;
        }
        setSaving(true);
        setFailure(null);
        try {
            await readingEditService.saveEdits(kind, id, editsFrom(draft, locks), serverId);
            onSaved();
            onClose();
        } catch (error) {
            setFailure(errorDetail(error, "Couldn't save the details"));
            setSaving(false);
        }
    };

    return (
        <Modal isOpen onClose={saving ? () => { } : onClose} size="4xl" surface="gray-900" label="Edit details" cardClassName="flex max-h-[90vh] flex-col overflow-hidden">
            <div className="shrink-0 border-b px-6 pt-6 max-md:px-4 max-md:pt-4" style={{ borderColor: 'var(--vora-border-subtle)', background: 'var(--vora-bg-canvas)' }}>
                <div className="mb-1 flex items-center justify-between">
                    <h2 className="m-0 text-2xl font-bold" style={{ color: 'var(--vora-text-primary)' }}>Edit details</h2>
                    <CloseButton onClick={onClose} disabled={saving} />
                </div>
                <p className="m-0 mb-4 text-sm" style={{ color: 'var(--vora-text-muted)' }}>What you change is locked, so scans and online sources leave it alone. Press a lock to open it again.</p>
                <TabStrip tabs={TABS} active={tab} onChange={setTab} className="pb-3" />
            </div>

            <div className="min-h-0 flex-1 overflow-y-auto p-6 max-md:p-4" style={{ background: 'var(--vora-bg-raised)' }} aria-busy={draft === null && !failure}>
                {draft && tab === 'details' && (
                    <form id={FORM_ID} onSubmit={event => { void save(event); }} className="grid grid-cols-2 gap-x-6 gap-y-5 max-md:grid-cols-1">
                        {fieldsOf(kind).map(field => (
                            <EditField key={field.key} field={field} value={draft[field.key] ?? ''} locked={locks.includes(field.lock)} onChange={value => change(field.key, field.lock, value)} onToggleLock={() => toggleLock(field.lock)} />
                        ))}
                    </form>
                )}
                {draft && tab === 'cover' && (
                    <CoverTab
                        itemId={id}
                        serverId={serverId}
                        squareCovers={squareCovers}
                        coverUrl={draft.coverUrl}
                        locked={locks.includes(COVER_LOCK)}
                        onPick={url => change('coverUrl', COVER_LOCK, url)}
                        onToggleLock={() => toggleLock(COVER_LOCK)}
                    />
                )}
            </div>

            <div className="flex shrink-0 items-center justify-end gap-3 border-t px-6 py-4 max-md:flex-wrap max-md:px-4" style={{ borderColor: 'var(--vora-border-subtle)', background: 'var(--vora-bg-canvas)' }}>
                {failure && <p className="m-0 mr-auto text-sm" role="alert" style={{ color: 'var(--vora-danger-text)' }}>{failure}</p>}
                <Button variant="secondary" type="button" onClick={onClose} disabled={saving}>Cancel</Button>
                <Button variant="primary" type="button" onClick={() => { void save(); }} disabled={saving || draft === null}>{saving ? 'Saving…' : 'Save'}</Button>
            </div>
        </Modal>
    );
}

function EditField({ field, value, locked, onChange, onToggleLock }: { field: ReadingField; value: string; locked: boolean; onChange: (value: string) => void; onToggleLock: () => void }) {
    const inputId = useId();
    return (
        <div className={field.wide ? 'col-span-full' : undefined}>
            <div className="mb-1 flex items-center justify-between">
                <label htmlFor={inputId} className="text-sm font-semibold" style={{ color: 'var(--vora-text-secondary)' }}>
                    {field.label}
                    {field.shape === 'list' && <span className="font-normal" style={{ color: 'var(--vora-text-muted)' }}> (one per line)</span>}
                </label>
                <LockToggle label={field.label} locked={locked} onToggle={onToggleLock} />
            </div>
            {field.shape === 'text' || field.shape === 'list' ? (
                <TextArea id={inputId} rows={field.shape === 'text' ? 6 : Math.max(2, value.split('\n').length)} value={value} onChange={event => onChange(event.target.value)} className="w-full resize-y" />
            ) : field.shape === 'rating' ? (
                <SelectField id={inputId} value={value} onChange={event => onChange(event.target.value)} className="w-full">
                    <option value="">Not rated</option>
                    {ratingChoices('book', value).map(rating => <option key={rating} value={rating}>{rating}</option>)}
                </SelectField>
            ) : field.shape === 'direction' ? (
                <SelectField id={inputId} value={value} onChange={event => onChange(event.target.value)} className="w-full">
                    <option value="">Not set</option>
                    <option value="LeftToRight">Left to right</option>
                    <option value="RightToLeft">Right to left</option>
                </SelectField>
            ) : (
                <TextField
                    id={inputId}
                    type={field.shape === 'line' ? 'text' : field.shape}
                    step={field.shape === 'number' ? 'any' : undefined}
                    min={field.shape === 'number' ? 0 : undefined}
                    value={value}
                    onChange={event => onChange(event.target.value)}
                    className={`w-full ${field.shape === 'date' ? 'color-scheme-dark' : ''}`}
                />
            )}
        </div>
    );
}

interface CoverTabProps {
    itemId: string;
    serverId?: string;
    squareCovers?: boolean;
    coverUrl: string;
    locked: boolean;
    onPick: (url: string) => void;
    onToggleLock: () => void;
}

function CoverTab({ itemId, serverId, squareCovers, coverUrl, locked, onPick, onToggleLock }: CoverTabProps) {
    const { covers, upload, addUrl, remove } = useCoverChoices(itemId, serverId);
    return (
        <ArtworkPicker
            artType="Poster"
            artwork={covers ?? []}
            loading={covers === null}
            squareCovers={squareCovers}
            selectedUrl={coverUrl}
            onSelect={onPick}
            onUpload={upload}
            onAddUrl={addUrl}
            onDeleteArtwork={remove}
            actionRowRight={<LockToggle label="Cover" locked={locked} onToggle={onToggleLock} />}
        />
    );
}
