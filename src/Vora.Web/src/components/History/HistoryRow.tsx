import type { HTMLAttributes } from 'react';
import { useMenuTrigger } from '../../hooks/useMenuTrigger';
import IconButton from '../Client/Primitives/IconButton';
import type { HistoryEntry } from './historyRemoval';
import type { HistoryRemoval } from './useHistoryRemoval';

interface HistoryRowProps extends HTMLAttributes<HTMLTableRowElement> {
    entry: HistoryEntry;
    removal: HistoryRemoval | null;
}

// A table row of a history page: a right-click or a long press opens its menu,
// and the button at its end removes it. The row keeps text selection for a
// mouse, so an address or a title can still be copied. Without a removal it is
// a plain row.
export default function HistoryRow({ entry, removal, className, children, ...rest }: HistoryRowProps) {
    const trigger = useMenuTrigger(at => removal?.openMenu(entry, at));
    if (!removal) return <tr {...rest} className={className}>{children}</tr>;
    return (
        <tr {...rest} {...trigger} style={{ WebkitTouchCallout: 'none' }} className={`[@media(pointer:coarse)]:select-none ${className ?? ''}`.trim()}>
            {children}
            <td className="px-3 py-2 text-right">
                <IconButton
                    type="button"
                    aria-label={`Remove ${entry.title} from history`}
                    title="Remove from history"
                    className="h-8 w-8"
                    onClick={() => removal.remove(entry)}
                >
                    <svg aria-hidden="true" className="h-4 w-4" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                        <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M19 7l-.9 12.1a2 2 0 01-2 1.9H7.9a2 2 0 01-2-1.9L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16" />
                    </svg>
                </IconButton>
            </td>
        </tr>
    );
}
