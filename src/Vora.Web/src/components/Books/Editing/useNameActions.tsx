import { useState, type ReactNode } from 'react';
import { isServerAdmin } from '../../../utils/isServerAdmin';
import { menuAction, menuSeparator, type MenuEntry } from '../../Client/Primitives/menuEntries';
import MergeModal from './MergeModal';
import type { NamedTarget } from './mergeCandidates';
import NamesModal from './NamesModal';

interface NameActions {
    entriesFor: (target: NamedTarget) => MenuEntry[];
    dialogs: ReactNode;
}

export function useNameActions({ serverId, onChanged }: { serverId?: string; onChanged?: (renamed?: string) => void }): NameActions {
    const [open, setOpen] = useState<{ dialog: 'names' | 'merge'; target: NamedTarget } | null>(null);
    const close = () => setOpen(null);
    return {
        entriesFor: target => isServerAdmin() ? [
            menuSeparator('names'),
            menuAction('merge', 'Merge with…', () => setOpen({ dialog: 'merge', target })),
            menuAction('names', target.kind === 'comicSeries' ? 'Other names' : 'Rename and other names', () => setOpen({ dialog: 'names', target })),
        ] : [],
        dialogs: open && (open.dialog === 'merge'
            ? <MergeModal target={open.target} serverId={serverId} onClose={close} onMerged={() => onChanged?.()} />
            : <NamesModal target={open.target} serverId={serverId} onClose={close} onChanged={renamed => onChanged?.(renamed)} />),
    };
}
