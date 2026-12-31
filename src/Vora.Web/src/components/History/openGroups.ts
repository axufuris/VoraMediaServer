// A group goes by its newest play's id, which changes when that play is removed.
// So opening one marks every play in it, and any of them keeps it open.
export const isGroupOpen = (open: ReadonlySet<string>, ids: string[]): boolean => ids.some(id => open.has(id));

export function toggleGroup(open: ReadonlySet<string>, ids: string[]): Set<string> {
    const next = new Set(open);
    if (isGroupOpen(open, ids)) ids.forEach(id => next.delete(id));
    else ids.forEach(id => next.add(id));
    return next;
}
