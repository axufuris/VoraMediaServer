import { resolveAdminPath } from './Shell/adminNavData';

export function logPath(about: { itemId: string; item: string } | { search: string }, serverId?: string): string {
    return `${resolveAdminPath('/admin/tasks/logs', serverId)}?${new URLSearchParams(about)}`;
}
