import { useState, type ReactNode } from 'react';
import type { CollectionSummary } from '../../../api/Collections/collectionService';
import type { LibrarySummary } from '../../../api/Media/libraryService';
import { Modal } from '../../../components/Common/Modal';
import MonthDayPicker from '../../../components/Common/MonthDayPicker';
import {
    DECADES,
    MAX_ITEMS,
    MEDIA_TYPES,
    MIN_ITEMS,
    READING_TYPES,
    SOURCE_OPTIONS,
    allLibrariesLabel,
    readsBooks,
    sortOptionsFor,
    toggleLibrary,
    withSource,
    type SmartListForm,
} from './smartListForm';
import FieldLabel from '../../../components/Admin/Primitives/FieldLabel';
import WithInfo from '../../../components/Admin/Primitives/WithInfo';
import Button from '../../../components/Client/Primitives/Button';
import { SelectField, TextField } from '../../../components/Client/Primitives/Field';
import Checkbox from '../../../components/Admin/Primitives/Checkbox';
import Segmented from '../../../components/Admin/Primitives/Segmented';
import { libraryHoldsBooks } from '../../../utils/libraryTypes';

interface SmartListEditorModalProps {
    isOpen: boolean;
    isEditing: boolean;
    initial: SmartListForm;
    collections: CollectionSummary[];
    libraries: LibrarySummary[];
    saving: boolean;
    onClose: () => void;
    onSave: (form: SmartListForm) => void;
}

const DAYS_LABELS: Partial<Record<SmartListForm['source'], string>> = {
    NewPodcastEpisodes: 'Published in the last',
    RecentRecordings: 'Recorded in the last',
    NewFromFavorites: 'Added in the last',
};

function Check({ id, checked, onChange, info, label = 'this option', children }: { id: string; checked: boolean; onChange: (checked: boolean) => void; info?: string; label?: string; children: ReactNode }) {
    return (
        <WithInfo label={label} info={info}>
            <label htmlFor={id} className="flex cursor-pointer select-none items-center gap-3">
                <Checkbox id={id} checked={checked} onChange={e => onChange(e.target.checked)} />
                <span className="text-sm font-medium text-[var(--vora-text-primary)]">{children}</span>
            </label>
        </WithInfo>
    );
}

export default function SmartListEditorModal({ isOpen, isEditing, initial, collections, libraries, saving, onClose, onSave }: SmartListEditorModalProps) {
    const [form, setForm] = useState<SmartListForm>(initial);
    const update = (patch: Partial<SmartListForm>) => setForm(prev => ({ ...prev, ...patch }));

    const isLibrary = form.source === 'Library';
    const usesRules = isLibrary && form.mode === 'rules';
    const sourceInfo = SOURCE_OPTIONS.find(o => o.value === form.source);
    const isReading = readsBooks(form.source);
    const usesDecade = usesRules || form.source === 'Reading';
    const usesUnseen = usesDecade || form.source === 'FavoriteReading';
    const libraryChoices = isReading
        ? libraries.filter(l => libraryHoldsBooks(l.type) || l.type === 'Comic')
        : form.source === 'RecentlyAddedMusic'
        ? libraries.filter(l => l.type === 'Music')
        : libraries.filter(l => l.type !== 'Music' && l.type !== 'LiveTv' && l.type !== 'Comic' && !libraryHoldsBooks(l.type));
    const selectedLibraryIds = form.libraryIds.filter(id => libraryChoices.some(l => l.id === id));

    const toggleMediaType = (type: string) =>
        update({ mediaTypes: form.mediaTypes.includes(type) ? form.mediaTypes.filter(t => t !== type) : [...form.mediaTypes, type] });

    const submit = (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!saving) onSave(form);
    };

    return (
        <Modal isOpen={isOpen} onClose={onClose} size="xl" surface="light">
            <form onSubmit={submit} className="flex max-h-[85vh] flex-col">
                <div className="space-y-4 overflow-y-auto p-6">
                    <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">{isEditing ? 'Edit smart list' : 'Create smart list'}</h2>

                    <div>
                        <FieldLabel htmlFor="smartlist-title" info="The heading people see above this row on their home screen.">Row title</FieldLabel>
                        <TextField id="smartlist-title" required type="text" value={form.title} onChange={e => update({ title: e.target.value })} />
                    </div>

                    <div>
                        <FieldLabel htmlFor="smartlist-source">What the row shows</FieldLabel>
                        <SelectField id="smartlist-source" value={form.source} onChange={e => setForm(prev => withSource(prev, e.target.value as SmartListForm['source']))}>
                            {SOURCE_OPTIONS.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
                        </SelectField>
                        {sourceInfo && <p className="mt-1.5 text-[13px] text-[var(--vora-text-muted)]">{sourceInfo.description}{!isLibrary && ' A profile with nothing to show here does not see the row.'}</p>}
                    </div>

                    {isLibrary && (
                        <Segmented
                            label="Pick titles by"
                            value={form.mode}
                            onSelect={mode => update({ mode })}
                            options={[{ value: 'rules', label: 'Rule-based' }, { value: 'collection', label: 'Collection-based' }]}
                        />
                    )}

                    {isLibrary && form.mode === 'collection' && (
                        <div>
                            <FieldLabel htmlFor="smartlist-collection" info="The row shows the titles in this collection and follows it as it changes.">Source collection</FieldLabel>
                            <SelectField id="smartlist-collection" required value={form.collectionId} onChange={e => update({ collectionId: e.target.value })}>
                                <option value="">Select a collection…</option>
                                {collections.map(c => <option key={c.id} value={c.id}>{c.title}</option>)}
                            </SelectField>
                        </div>
                    )}

                    {(usesRules || isReading) && (
                        <>
                            <fieldset>
                                <legend className="mb-1.5 block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">Media types</legend>
                                <div className="flex flex-wrap gap-x-4 gap-y-2">
                                    {(isReading ? READING_TYPES : MEDIA_TYPES).map(type => (
                                        <Check key={type.value} id={`smartlist-type-${type.value}`} checked={form.mediaTypes.includes(type.value)} onChange={() => toggleMediaType(type.value)}>{type.label}</Check>
                                    ))}
                                </div>
                                <p className="mt-1.5 text-[13px] text-[var(--vora-text-muted)]">{isReading ? 'None ticked means e-books, audiobooks and comic series.' : 'None ticked means movies and shows.'}</p>
                            </fieldset>
                            {usesUnseen && <div className="grid gap-4 sm:grid-cols-2">
                                {usesDecade && <div>
                                    <FieldLabel htmlFor="smartlist-decade" info="Only titles first released in these ten years.">Decade</FieldLabel>
                                    <SelectField id="smartlist-decade" value={form.decade} onChange={e => update({ decade: e.target.value })}>
                                        <option value="">Any</option>
                                        {DECADES.map(d => <option key={d} value={String(d)}>{d}s</option>)}
                                    </SelectField>
                                </div>}
                                <div className="flex items-end pb-2">
                                    <Check id="smartlist-unwatched" checked={form.unwatchedOnly} onChange={unwatchedOnly => update({ unwatchedOnly })}>{isReading ? "Only what the profile hasn't finished" : "Only what the profile hasn't watched"}</Check>
                                </div>
                            </div>}
                        </>
                    )}

                    {(usesRules || isReading || form.source === 'RecentlyAddedMusic') && (
                        <fieldset>
                            <legend className="mb-1.5 block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">Libraries</legend>
                            <div className="flex flex-wrap gap-x-4 gap-y-2">
                                <Check id="smartlist-library-all" checked={selectedLibraryIds.length === 0} onChange={() => update({ libraryIds: [] })}>
                                    {allLibrariesLabel(form.source)}
                                </Check>
                                {libraryChoices.map(l => (
                                    <Check key={l.id} id={"smartlist-library-" + l.id} checked={selectedLibraryIds.includes(l.id)} onChange={() => update({ libraryIds: toggleLibrary(selectedLibraryIds, l.id) })}>{l.name}</Check>
                                ))}
                            </div>
                            <p className="mt-1.5 text-[13px] text-[var(--vora-text-muted)]">Pick one or more, or leave it on all of them.</p>
                        </fieldset>
                    )}

                    {form.source === 'NewPodcastEpisodes' && (
                        <Check id="smartlist-unplayed" checked={form.unwatchedOnly} onChange={unwatchedOnly => update({ unwatchedOnly })}>Only episodes the profile hasn't finished</Check>
                    )}

                    {DAYS_LABELS[form.source] && (
                        <div>
                            <FieldLabel htmlFor="smartlist-days">{DAYS_LABELS[form.source]}</FieldLabel>
                            <div className="flex items-center gap-2">
                                <TextField id="smartlist-days" type="number" min={1} max={365} placeholder="Any" value={form.days} onChange={e => update({ days: e.target.value })} className="w-28" />
                                <span className="text-sm text-[var(--vora-text-secondary)]">days</span>
                            </div>
                        </div>
                    )}

                    <div className="grid gap-4 sm:grid-cols-2">
                        <div>
                            <FieldLabel htmlFor="smartlist-sort" info="The order of the row. With more titles than the row holds, it also decides which ones make it in.">Sort by</FieldLabel>
                            <SelectField id="smartlist-sort" value={form.sortBy} onChange={e => update({ sortBy: e.target.value as SmartListForm['sortBy'] })}>
                                {sortOptionsFor(form.source).map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
                            </SelectField>
                        </div>
                        <div>
                            <FieldLabel htmlFor="smartlist-max" info="The most titles the row shows. Shorter rows load faster and are easier to browse on a TV.">Max items</FieldLabel>
                            <TextField id="smartlist-max" type="number" min={MIN_ITEMS} max={MAX_ITEMS} value={form.maxItems} onChange={e => update({ maxItems: Number(e.target.value) })} />
                        </div>
                    </div>

                    <div className="space-y-3 border-t border-[var(--vora-border-subtle)] pt-4">
                        <Check id="smartlist-seasonal" checked={form.seasonal} onChange={seasonal => update({ seasonal })} label="Only show during part of the year" info="For holidays and seasons. The row appears on the first day, leaves after the last and comes back every year.">Only show during part of the year</Check>
                        {form.seasonal && (
                            <div className="grid gap-3 sm:grid-cols-2">
                                <div>
                                    <FieldLabel>From</FieldLabel>
                                    <MonthDayPicker idPrefix="smartlist-start" month={form.startMonth} day={form.startDay} onChange={(startMonth, startDay) => update({ startMonth, startDay })} />
                                </div>
                                <div>
                                    <FieldLabel>Until</FieldLabel>
                                    <MonthDayPicker idPrefix="smartlist-end" month={form.endMonth} day={form.endDay} onChange={(endMonth, endDay) => update({ endMonth, endDay })} />
                                </div>
                            </div>
                        )}
                    </div>

                    <div className="space-y-2 border-t border-[var(--vora-border-subtle)] pt-4">
                        <Check id="smartlist-home" checked={form.showOnHomepage} onChange={showOnHomepage => update({ showOnHomepage })}>Show on the home screen</Check>
                        <p className="pl-7 text-xs text-[var(--vora-text-muted)]">Untick to turn the list off: it leaves every home screen but is kept, so you can turn it back on later.</p>
                        <Check id="smartlist-friends" checked={form.showToFriends} onChange={showToFriends => update({ showToFriends })} label="Show to users who aren't admins" info="Untick it to see the row only on admin accounts, which is handy while you try it out.">Show to users who aren't admins</Check>
                    </div>
                </div>

                <div className="flex justify-end gap-3 border-t border-[var(--vora-border-subtle)] px-6 py-4">
                    <Button type="button" onClick={onClose}>Cancel</Button>
                    <Button type="submit" disabled={saving} variant="primary">{saving ? 'Saving…' : 'Save list'}</Button>
                </div>
            </form>
        </Modal>
    );
}
