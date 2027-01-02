import { useEffect, useState } from 'react';
import { videoPeopleService, type TaggedPerson, type VideoPerson } from '../../api/Media/videoPeopleService';
import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import { errorDetail } from '../../utils/apiError';
import { thumbUrl } from '../../utils/thumbnails';
import Button from '../Client/Primitives/Button';
import { TextField } from '../Client/Primitives/Field';
import MediaPlaceholder from '../Client/Primitives/MediaPlaceholder';
import MenuItem from '../Client/Primitives/MenuItem';
import { Modal, ModalHeader } from '../Common/Modal';
import { newPersonName, peopleMatching, videoCountLabel } from './people';

export type PickerPurpose = 'set' | 'add' | 'remove';

interface PeoplePickerModalProps {
    purpose: PickerPurpose;
    videoIds: string[];
    inVideo?: TaggedPerson[];
    choices?: VideoPerson[];
    serverId?: string;
    onClose: () => void;
    onSaved: () => void;
}

const NOBODY: TaggedPerson[] = [];

const WORDS: Record<PickerPurpose, { title: (videos: number) => string; save: string }> = {
    set: { title: () => 'People in this video', save: 'Save' },
    add: { title: videos => `Add people to ${videoCountLabel(videos)}`, save: 'Add' },
    remove: { title: videos => `Remove people from ${videoCountLabel(videos)}`, save: 'Remove' },
};

export default function PeoplePickerModal({ purpose, videoIds, inVideo = NOBODY, choices, serverId, onClose, onSaved }: PeoplePickerModalProps) {
    const [loaded, setLoaded] = useState<VideoPerson[] | null>(null);
    const [search, setSearch] = useState('');
    const [ticked, setTicked] = useState<ReadonlySet<string>>(() => new Set(inVideo.map(person => person.id)));
    const [busy, setBusy] = useState(false);
    const [failure, setFailure] = useState<string | null>(null);

    useEffect(() => {
        if (choices) return;
        let current = true;
        videoPeopleService.getPeople(undefined, serverId)
            .then(found => { if (current) setLoaded(found); })
            .catch(error => {
                if (!current) return;
                setLoaded([]);
                setFailure(errorDetail(error, "Couldn't load the people"));
            });
        return () => { current = false; };
    }, [choices, serverId]);

    const people = choices ?? loaded;
    const matching = peopleMatching(people ?? [], search);
    const already = new Set(inVideo.map(person => person.id));
    const shown = [...matching.filter(person => already.has(person.id)), ...matching.filter(person => !already.has(person.id))];
    const drawn = useCardsInSteps(shown.length, 40);
    const created = people && purpose !== 'remove' ? newPersonName(people, search) : null;

    const toggle = (id: string) => setTicked(known => {
        const next = new Set(known);
        if (!next.delete(id)) next.add(id);
        return next;
    });

    const create = async (name: string) => {
        setBusy(true);
        setFailure(null);
        try {
            const person = await videoPeopleService.createPerson(name, serverId);
            setLoaded(known => [person, ...(known ?? [])]);
            setTicked(known => new Set(known).add(person.id));
            setSearch('');
        } catch (error) {
            setFailure(errorDetail(error, `Couldn't add ${name}`));
        } finally {
            setBusy(false);
        }
    };

    const added = purpose === 'remove' ? [] : [...ticked].filter(id => !already.has(id));
    const removed = purpose === 'remove' ? [...ticked] : [...already].filter(id => !ticked.has(id));
    const isChanged = added.length + removed.length > 0;

    const save = async () => {
        if (!isChanged) {
            onClose();
            return;
        }
        setBusy(true);
        setFailure(null);
        try {
            await videoPeopleService.changePeople({ mediaItemIds: videoIds, addPersonIds: added, removePersonIds: removed }, serverId);
            onSaved();
            onClose();
        } catch (error) {
            setFailure(errorDetail(error, "Couldn't save the people"));
            setBusy(false);
        }
    };

    const words = WORDS[purpose];
    const title = words.title(videoIds.length);

    return (
        <Modal isOpen onClose={busy ? () => undefined : onClose} size="lg" surface="gray-900" label={title} cardClassName="flex max-h-[85vh] flex-col overflow-hidden">
            <ModalHeader title={title} onClose={onClose} closeDisabled={busy} />
            <div className="px-5 pt-4">
                <TextField
                    type="search"
                    value={search}
                    maxLength={120}
                    autoFocus
                    onChange={event => setSearch(event.target.value)}
                    onKeyDown={event => {
                        if (event.key !== 'Enter' || busy) return;
                        event.preventDefault();
                        if (created && shown.length === 0) void create(created);
                        else if (search.trim() && shown.length === 1) {
                            toggle(shown[0].id);
                            setSearch('');
                        }
                    }}
                    placeholder={purpose === 'remove' ? 'Search people' : 'Search, or type a new name'}
                    aria-label="Search people"
                    className="w-full"
                />
            </div>
            <div className="min-h-0 flex-1 overflow-y-auto px-3 py-4" role="group" aria-label="People" aria-busy={people === null}>
                {created && <MenuItem type="button" disabled={busy} onClick={() => { void create(created); }} className="gap-3 font-semibold"><PlusMark />Add “{created}”</MenuItem>}
                {shown.slice(0, drawn).map(person => (
                    <MenuItem key={person.id} type="button" role="checkbox" aria-checked={ticked.has(person.id)} tone={ticked.has(person.id) ? 'accent' : 'default'} disabled={busy} onClick={() => toggle(person.id)} className="gap-3">
                        <span className="h-10 w-10 shrink-0 overflow-hidden rounded-full">
                            {person.photoUrl ? <img src={thumbUrl(person.photoUrl, 240)} alt="" loading="lazy" className="h-full w-full object-cover" /> : <MediaPlaceholder variant="actor" />}
                        </span>
                        <span className="min-w-0 flex-1">
                            <span className="block truncate">{person.name}</span>
                            <span className="block text-xs" style={{ color: 'var(--vora-text-muted)' }}>{videoCountLabel(person.videoCount)}</span>
                        </span>
                        {ticked.has(person.id) && <svg aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3"><polyline points="20 6 9 17 4 12" /></svg>}
                    </MenuItem>
                ))}
                {shown.length === 0 && !created && (
                    <p className="py-8 text-center text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                        {people === null ? 'Loading…' : search.trim() || purpose === 'remove' ? 'Nobody found.' : 'Nobody has been added yet. Type a name to add the first person.'}
                    </p>
                )}
            </div>
            <div className="flex shrink-0 items-center justify-between gap-3 border-t border-[var(--vora-border-subtle)] p-5 max-md:flex-col max-md:items-stretch">
                <p className="m-0 min-w-0 text-sm" role={failure ? 'alert' : 'status'} style={{ color: failure ? 'var(--vora-danger-text)' : 'var(--vora-text-muted)' }}>
                    {failure ?? `${ticked.size.toLocaleString()} picked`}
                </p>
                <div className="flex shrink-0 justify-end gap-3">
                    <Button type="button" variant="secondary" disabled={busy} onClick={onClose}>Cancel</Button>
                    <Button type="button" variant="primary" disabled={busy || (purpose !== 'set' && !isChanged)} onClick={() => { void save(); }}>{words.save}</Button>
                </div>
            </div>
        </Modal>
    );
}

function PlusMark() {
    return (
        <span aria-hidden="true" className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full" style={{ background: 'var(--vora-accent-soft)', color: 'var(--vora-accent-text)' }}>
            <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round"><path d="M12 5v14M5 12h14" /></svg>
        </span>
    );
}
