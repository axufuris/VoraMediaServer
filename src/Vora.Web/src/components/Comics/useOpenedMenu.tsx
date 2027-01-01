import { useState, type ReactNode } from 'react';
import ActionMenu from '../Client/Primitives/ActionMenu';
import type { MenuEntry, MenuPoint } from '../Client/Primitives/menuEntries';

interface OpenedMenu {
    title: string;
    entries: MenuEntry[];
    at: MenuPoint;
}

export function useOpenedMenu(): { openMenu: (title: string, entries: MenuEntry[], at: MenuPoint) => void; menu: ReactNode } {
    const [open, setOpen] = useState<OpenedMenu | null>(null);
    return {
        openMenu: (title, entries, at) => setOpen({ title, entries, at }),
        menu: open && <ActionMenu at={open.at} title={open.title} entries={open.entries} onClose={() => setOpen(null)} />,
    };
}
