import { useState, type ReactNode } from 'react';
import ActionMenu from '../Client/Primitives/ActionMenu';
import { menuAction, type MenuEntry, type MenuPoint } from '../Client/Primitives/menuEntries';
import type { ActionableBook, BookActions } from './useBookActions';
import { useWantedBook } from './useWantedBook';
import { wantedLabel } from './wantedBook';

export interface BookMenu {
    openMenu: (book: ActionableBook, at: MenuPoint, first?: MenuEntry[], last?: MenuEntry[]) => void;
    menu: ReactNode;
}

export function useBookMenu(actions: BookActions): BookMenu {
    const [open, setOpen] = useState<{ book: ActionableBook; at: MenuPoint; first: MenuEntry[]; last: MenuEntry[] } | null>(null);
    const { isWanted, toggle } = useWantedBook(open?.book ?? null, actions.serverId);
    return {
        openMenu: (book, at, first = [], last = []) => setOpen({ book, at, first, last }),
        menu: open && (
            <ActionMenu
                at={open.at}
                title={open.book.title}
                entries={[...open.first, ...actions.menuFor(open.book), menuAction('want', wantedLabel(open.book.format, isWanted), () => { void toggle(); }), ...open.last]}
                onClose={() => setOpen(null)}
            />
        ),
    };
}
