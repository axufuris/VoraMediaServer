import { useState, type ReactNode } from 'react';
import type { CalendarEventVM } from '../../api/Discovery/calendarService';
import { watchlistService } from '../../api/Watchlist/watchlistService';
import { useDialog } from '../../dialogs';
import { isReadingType } from '../../utils/readingType';
import { wantedLabel } from '../Books/wantedBook';
import ActionMenu from '../Client/Primitives/ActionMenu';
import { menuAction, type MenuPoint } from '../Client/Primitives/menuEntries';

export interface CalendarBookMenu {
    openerFor: (ev: CalendarEventVM) => ((at: MenuPoint) => void) | undefined;
    menu: ReactNode;
}

const canBeWanted = (ev: CalendarEventVM) =>
    isReadingType(ev.mediaType) && Boolean(ev.libraryItemId || (ev.externalId && ev.externalProviderId));

// The calendar names an issue "Series #3"; the watchlist holds the series.
const seriesOf = (title: string) => title.replace(/ #[^#]*$/, '');

/** Want to Read, or Want to Listen, on a book or comic issue of the release calendar. */
export function useCalendarBookMenu(serverId: string | undefined, onChanged: () => void): CalendarBookMenu {
    const dialog = useDialog();
    const [open, setOpen] = useState<{ ev: CalendarEventVM; at: MenuPoint } | null>(null);

    const toggle = async (ev: CalendarEventVM) => {
        try {
            await watchlistService.toggle(
                ev.libraryItemId ? { mediaItemId: ev.libraryItemId } : { externalId: ev.externalId ?? '', providerId: ev.externalProviderId ?? '' },
                ev.mediaType === 'Comic'
                    ? { type: ev.mediaType, title: seriesOf(ev.title), posterUrl: ev.posterUrl }
                    : { type: ev.mediaType, title: ev.title, author: ev.subTitle, posterUrl: ev.posterUrl, releaseDate: ev.releaseDate.slice(0, 10) },
                serverId,
            );
            onChanged();
        } catch (error) {
            console.error('Failed to change the watchlist', error);
            await dialog.alert({ title: 'Could not save that', message: 'Please try again.', tone: 'danger' });
        }
    };

    return {
        openerFor: ev => (canBeWanted(ev) ? at => setOpen({ ev, at }) : undefined),
        menu: open && (
            <ActionMenu
                at={open.at}
                title={open.ev.title}
                entries={[menuAction('want', wantedLabel(open.ev.mediaType, open.ev.isWatchlisted), () => { void toggle(open.ev); })]}
                onClose={() => setOpen(null)}
            />
        ),
    };
}
