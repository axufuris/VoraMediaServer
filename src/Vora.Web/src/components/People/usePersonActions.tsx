import { useState, type ReactNode } from 'react';
import { videoPeopleService, type TaggedPerson } from '../../api/Media/videoPeopleService';
import { useDialog } from '../../dialogs';
import { errorDetail } from '../../utils/apiError';
import { isServerAdmin } from '../../utils/isServerAdmin';
import ActionMenu from '../Client/Primitives/ActionMenu';
import { menuAction, menuSeparator, type MenuEntry, type MenuPoint } from '../Client/Primitives/menuEntries';
import EditPersonModal from './EditPersonModal';
import MergePersonModal from './MergePersonModal';

interface PersonActionsOptions {
    serverId?: string;
    videoId?: string;
    onRemoveFromVideo?: (person: TaggedPerson) => void;
    onChanged: () => void;
    onDeleted?: () => void;
}

interface PersonActions {
    entriesFor: (person: TaggedPerson) => MenuEntry[];
    openMenu?: (person: TaggedPerson, at: MenuPoint) => void;
    overlays: ReactNode;
}

export function usePersonActions({ serverId, videoId, onRemoveFromVideo, onChanged, onDeleted }: PersonActionsOptions): PersonActions {
    const dialog = useDialog();
    const isAdmin = isServerAdmin();
    const [menu, setMenu] = useState<{ person: TaggedPerson; at: MenuPoint } | null>(null);
    const [open, setOpen] = useState<{ dialog: 'edit' | 'merge'; person: TaggedPerson } | null>(null);

    const remove = async (person: TaggedPerson) => {
        const confirmed = await dialog.confirm({
            title: `Delete ${person.name}?`,
            message: 'This removes the person and takes them off every video. The videos themselves stay.',
            confirmText: 'Delete',
            tone: 'danger',
        });
        if (!confirmed) return;
        try {
            await videoPeopleService.deletePerson(person.id, serverId);
            (onDeleted ?? onChanged)();
        } catch (error) {
            await dialog.alert(errorDetail(error, "Couldn't delete this person"));
        }
    };

    const entriesFor = (person: TaggedPerson): MenuEntry[] => isAdmin ? [
        menuAction('edit', 'Edit person…', () => setOpen({ dialog: 'edit', person })),
        menuAction('merge', 'Merge with…', () => setOpen({ dialog: 'merge', person })),
        ...(onRemoveFromVideo ? [menuAction('remove', 'Remove from this video', () => onRemoveFromVideo(person))] : []),
        menuSeparator('before-delete'),
        menuAction('delete', 'Delete person…', () => { void remove(person); }, 'danger'),
    ] : [];

    return {
        entriesFor,
        openMenu: isAdmin ? (person, at) => setMenu({ person, at }) : undefined,
        overlays: (
            <>
                {menu && <ActionMenu at={menu.at} title={menu.person.name} entries={entriesFor(menu.person)} onClose={() => setMenu(null)} />}
                {open?.dialog === 'edit' && <EditPersonModal person={open.person} videoId={videoId} serverId={serverId} onClose={() => setOpen(null)} onSaved={onChanged} />}
                {open?.dialog === 'merge' && <MergePersonModal person={open.person} serverId={serverId} onClose={() => setOpen(null)} onMerged={onChanged} />}
            </>
        ),
    };
}
