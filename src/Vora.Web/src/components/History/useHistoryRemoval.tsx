import { useState, type ReactNode } from 'react';
import type { RemovedHistoryVM } from '../../api/Media/historyService';
import { useDialog } from '../../dialogs';
import ActionMenu from '../Client/Primitives/ActionMenu';
import { menuAction, type MenuPoint } from '../Client/Primitives/menuEntries';
import { removeWithConfirmation, type HistoryEntry, type HistoryKind } from './historyRemoval';

export interface HistoryRemoval {
    openMenu: (entry: HistoryEntry, at: MenuPoint) => void;
    remove: (entry: HistoryEntry) => void;
    menu: ReactNode;
}

export function useHistoryRemoval(kind: HistoryKind, send: (ids: string[]) => Promise<RemovedHistoryVM>, onChanged: () => void): HistoryRemoval {
    const dialog = useDialog();
    const [open, setOpen] = useState<{ entry: HistoryEntry; at: MenuPoint } | null>(null);

    const remove = (entry: HistoryEntry) => {
        void removeWithConfirmation(dialog, entry, kind, send).then(changed => { if (changed) onChanged(); });
    };

    return {
        openMenu: (entry, at) => setOpen({ entry, at }),
        remove,
        menu: open && (
            <ActionMenu
                at={open.at}
                title={open.entry.title}
                entries={[menuAction('remove-from-history', 'Remove from history', () => remove(open.entry), 'danger')]}
                onClose={() => setOpen(null)}
            />
        ),
    };
}
