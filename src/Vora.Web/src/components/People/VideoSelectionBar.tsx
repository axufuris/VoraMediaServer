import { useState } from 'react';
import type { LibraryItem } from '../../api/Media/libraryService';
import type { VideoPerson } from '../../api/Media/videoPeopleService';
import type { Selection } from '../Books/Selecting/useSelection';
import Button from '../Client/Primitives/Button';
import PeoplePickerModal from './PeoplePickerModal';
import { peopleInVideos } from './people';

interface VideoSelectionBarProps {
    videos: LibraryItem[];
    people: VideoPerson[];
    selection: Selection;
    serverId?: string;
    onChanged: () => void;
}

export default function VideoSelectionBar({ videos, people, selection, serverId, onChanged }: VideoSelectionBarProps) {
    const [open, setOpen] = useState<{ purpose: 'add' | 'remove'; choices?: VideoPerson[] } | null>(null);
    const chosen = videos.filter(video => selection.ids.has(video.id));
    const removable = peopleInVideos(people, chosen);
    const hasAll = chosen.length === videos.length;

    return (
        <div className="vora-panel sticky top-2 z-[120] mb-6 flex flex-wrap items-center gap-2 rounded-xl px-4 py-3" role="toolbar" aria-label="Selected videos">
            <span className="mr-2 text-sm font-semibold" role="status" style={{ color: 'var(--vora-text-primary)' }}>{chosen.length.toLocaleString()} selected</span>
            <Button type="button" size="xs" onClick={() => selection.choose(hasAll ? [] : videos.map(video => video.id))}>
                {hasAll ? 'Select none' : `Select all ${videos.length.toLocaleString()}`}
            </Button>
            <Button type="button" size="xs" disabled={chosen.length === 0} onClick={() => setOpen({ purpose: 'add' })}>Add people…</Button>
            <Button type="button" size="xs" disabled={removable.length === 0} onClick={() => setOpen({ purpose: 'remove', choices: removable })}>Remove people…</Button>
            <Button type="button" size="xs" variant="primary" className="ml-auto" onClick={selection.stop}>Done</Button>
            {open && (
                <PeoplePickerModal
                    purpose={open.purpose}
                    choices={open.choices}
                    videoIds={chosen.map(video => video.id)}
                    serverId={serverId}
                    onClose={() => setOpen(null)}
                    onSaved={() => {
                        selection.stop();
                        onChanged();
                    }}
                />
            )}
        </div>
    );
}
