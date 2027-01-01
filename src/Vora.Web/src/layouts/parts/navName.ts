import type { NavItem } from '../MainLayout';

/** The entry's title, with its server beside it only where another server has a library of the same name. */
export function navName(item: NavItem, all: NavItem[]): string {
    const title = item.title.trim().toLowerCase();
    const hasTwin = all.some(other => other.serverId && other.serverId !== item.serverId && other.title.trim().toLowerCase() === title);
    return item.serverId && item.serverName && hasTwin ? `${item.title} · ${item.serverName}` : item.title;
}
