import { resolveAdminPath } from './adminNavData';

export interface AdminTab {
    key: string;
    label: string;
}

export interface AdminTabPage {
    title: string;
    path: string;
    tabs: AdminTab[];
}

export const TAB_PAGES = {
    history: {
        title: 'History',
        path: '/admin/history',
        tabs: [{ key: 'watch', label: 'Watch History' }, { key: 'music', label: 'Music History' }],
    },
    requests: {
        title: 'Requests',
        path: '/admin/requests',
        tabs: [{ key: 'queue', label: 'Queue' }, { key: 'approval', label: 'Approval Rules' }, { key: 'servers', label: 'Request Servers' }],
    },
    scanning: {
        title: 'Scanning & Analysis',
        path: '/admin/scanning',
        tabs: [{ key: 'scans', label: 'Scanning' }, { key: 'markers', label: 'Intros & Credits' }, { key: 'thumbnails', label: 'Previews & Subtitles' }],
    },
    liveTv: {
        title: 'Live TV & DVR',
        path: '/admin/live-tv',
        tabs: [{ key: 'channels', label: 'Live TV' }, { key: 'dvr', label: 'DVR' }],
    },
    discover: {
        title: 'Discover',
        path: '/admin/discovery',
        tabs: [{ key: 'rows', label: 'Discover Rows' }, { key: 'calendar', label: 'Release Calendar' }],
    },
    users: {
        title: 'Users & Access',
        path: '/admin/users',
        tabs: [
            { key: 'accounts', label: 'Accounts' },
            { key: 'templates', label: 'Access Templates' },
            { key: 'sign-up', label: 'Sign-up & Invitations' },
            { key: 'sign-in', label: 'Sign-in Providers' },
        ],
    },
    settings: {
        title: 'Settings',
        path: '/admin/settings',
        tabs: [
            { key: 'general', label: 'General' },
            { key: 'playback', label: 'Playback' },
            { key: 'remote', label: 'Remote Access' },
            { key: 'email', label: 'Email' },
            { key: 'storage', label: 'Storage' },
        ],
    },
    ai: {
        title: 'AI',
        path: '/admin/ai',
        tabs: [{ key: 'settings', label: 'Settings' }, { key: 'usage', label: 'Usage' }],
    },
    connections: {
        title: 'Webhooks & API Keys',
        path: '/admin/external-connections',
        tabs: [
            { key: 'webhooks', label: 'Incoming Webhooks' },
            { key: 'outgoing-webhooks', label: 'Outgoing Webhooks' },
            { key: 'api-keys', label: 'API Keys' },
            { key: 'api-docs', label: 'API Documentation' },
            { key: 'reading-apps', label: 'Reading Apps' },
        ],
    },
    tasks: {
        title: 'Tasks & Logs',
        path: '/admin/tasks',
        tabs: [{ key: 'running', label: 'Tasks' }, { key: 'logs', label: 'Logs' }],
    },
} satisfies Record<string, AdminTabPage>;

export type TabPageKey = keyof typeof TAB_PAGES;

/** The first tab is the page's own address; the others add their key to it. */
export function tabPath(page: AdminTabPage, key: string, serverId?: string): string {
    return resolveAdminPath(key === page.tabs[0].key ? page.path : `${page.path}/${key}`, serverId);
}
