import { useState, type ReactNode } from 'react';
import type { ComicSeriesItem } from '../../api/Comics/comicService';
import { useWantedBook } from '../Books/useWantedBook';
import { wantedLabel } from '../Books/wantedBook';
import ActionMenu from '../Client/Primitives/ActionMenu';
import { menuAction, type MenuEntry, type MenuPoint } from '../Client/Primitives/menuEntries';
import type { ComicActions } from './useComicActions';

export interface ComicSeriesMenu {
    openMenu: (series: ComicSeriesItem, at: MenuPoint, last?: MenuEntry[]) => void;
    menu: ReactNode;
}

export function useComicSeriesMenu(actions: ComicActions, serverId?: string): ComicSeriesMenu {
    const [open, setOpen] = useState<{ series: ComicSeriesItem; at: MenuPoint; last: MenuEntry[] } | null>(null);
    const { isWanted, toggle } = useWantedBook(open && { id: open.series.id, title: open.series.title, format: 'Comic', coverUrl: open.series.coverUrl }, serverId);
    return {
        openMenu: (series, at, last = []) => setOpen({ series, at, last }),
        menu: open && (
            <ActionMenu
                at={open.at}
                title={open.series.title}
                entries={[...actions.seriesMenu(open.series), menuAction('want', wantedLabel('Comic', isWanted), () => { void toggle(); }), ...open.last]}
                onClose={() => setOpen(null)}
            />
        ),
    };
}
