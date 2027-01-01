import { useState, type ReactNode } from 'react';
import ActionMenu from '../Client/Primitives/ActionMenu';
import type { MenuEntry, MenuPoint } from '../Client/Primitives/menuEntries';
import type { ActionableBook, BookActions } from './useBookActions';

export interface BookMenu {
    openMenu: (book: ActionableBook, at: MenuPoint, first?: MenuEntry[]) => void;
    menu: ReactNode;
}

export function useBookMenu(actions: BookActions): BookMenu {
    const [open, setOpen] = useState<{ book: ActionableBook; at: MenuPoint; first: MenuEntry[] } | null>(null);
    return {
        openMenu: (book, at, first = []) => setOpen({ book, at, first }),
        menu: open && (
            <ActionMenu
                at={open.at}
                title={open.book.title}
                entries={[...open.first, ...actions.menuFor(open.book)]}
                onClose={() => setOpen(null)}
            />
        ),
    };
}
