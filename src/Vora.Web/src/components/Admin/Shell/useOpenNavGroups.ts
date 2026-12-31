import { useState } from 'react';
import type { NavSection } from './adminNavData';

const OPEN_GROUPS_KEY = 'admin_nav_open_groups';

function readOpen(): string[] {
    try {
        const saved: unknown = JSON.parse(localStorage.getItem(OPEN_GROUPS_KEY) ?? 'null');
        return Array.isArray(saved) ? saved.filter((name): name is string => typeof name === 'string') : ['Overview'];
    } catch {
        return ['Overview'];
    }
}

export function useOpenNavGroups(current: NavSection | undefined, pathname: string) {
    const [open, setOpen] = useState<string[]>(readOpen);
    const [closedAt, setClosedAt] = useState<string | null>(null);

    const isOpen = (section: NavSection) => open.includes(section) || (section === current && closedAt !== pathname);

    const toggle = (section: NavSection) => {
        const closing = isOpen(section);
        const next = closing ? open.filter(name => name !== section) : [...open.filter(name => name !== section), section];
        if (section === current) setClosedAt(closing ? pathname : null);
        setOpen(next);
        localStorage.setItem(OPEN_GROUPS_KEY, JSON.stringify(next));
    };

    return { isOpen, toggle };
}
