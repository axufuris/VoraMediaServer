import { ADMIN_NAV, type IconName } from './adminNavData';
import { TAB_PAGES, tabPath, type AdminTabPage, type TabPageKey } from './adminTabPages';

export interface AdminSearchEntry {
    label: string;
    path: string;
    icon: IconName;
    /** Where it is, shown beside the label: a menu group for a page, the page for a tab or setting. */
    place: string;
    keywords: string[];
}

const iconAt = (path: string): IconName => ADMIN_NAV.find(entry => entry.pathTemplate === path)?.icon ?? 'settings';

const PAGES: AdminSearchEntry[] = ADMIN_NAV.map(entry => ({
    label: entry.label,
    path: entry.pathTemplate,
    icon: entry.icon,
    place: entry.section,
    keywords: entry.keywords ?? [],
}));

const TAB_KEYWORDS: Record<string, string[]> = {
    'tasks/logs': ['server logs', 'errors', 'troubleshooting'],
    'users/sign-in': ['sso', 'oidc', 'ldap', 'openid', 'single sign-on'],
    'users/sign-up': ['register', 'registration', 'invite', 'email invitations', 'access code'],
    'users/templates': ['permissions', 'book downloads', 'offline downloads'],
    'liveTv/dvr': ['recording', 'recordings', 'commercials', 'comskip'],
    'ai/usage': ['ai cost', 'tokens', 'stats'],
    'discover/rows': ['trending', 'popular', 'books', 'audiobooks', 'comics', 'open library', 'librivox', 'anilist'],
    'discover/calendar': ['upcoming', 'calendar'],
    'requests/servers': ['external connections', 'radarr', 'sonarr', 'arr', 'chaptarr', 'kapowarr', 'mylar', 'lazylibrarian', 'books', 'audiobooks', 'comics'],
    'settings/email': ['smtp', 'mail', 'gmail'],
    'settings/remote': ['port', 'upnp', 'reverse proxy', 'domain', 'https'],
    'settings/storage': ['disk space', 'clean up'],
    'connections/webhooks': ['library updates', 'lidarr', 'chaptarr'],
    'connections/outgoing-webhooks': ['discord', 'home assistant', 'notifications'],
    'connections/api-docs': ['openapi', 'swagger', 'api reference', 'endpoints', 'developer', 'integrations'],
    'connections/reading-apps': ['opds', 'koreader', 'kobo', 'e-reader', 'ebook', 'comics', 'progress sync'],
};

const TABS: AdminSearchEntry[] = (Object.keys(TAB_PAGES) as TabPageKey[]).flatMap(pageKey => {
    const page: AdminTabPage = TAB_PAGES[pageKey];
    return page.tabs.filter(tab => tab.label !== page.title).map(tab => ({
        label: tab.label === 'Settings' || tab.label === 'Usage' || tab.label === 'Queue' ? `${page.title} ${tab.label.toLowerCase()}` : tab.label,
        path: tabPath(page, tab.key),
        icon: iconAt(page.path),
        place: page.title,
        keywords: TAB_KEYWORDS[`${pageKey}/${tab.key}`] ?? [],
    }));
});

function setting(label: string, page: TabPageKey, tab: string, keywords: string[] = []): AdminSearchEntry {
    const target: AdminTabPage = TAB_PAGES[page];
    const tabLabel = target.tabs.find(t => t.key === tab)?.label;
    return { label, path: tabPath(target, tab), icon: iconAt(target.path), place: tabLabel ? `${target.title} · ${tabLabel}` : target.title, keywords };
}

const SETTINGS: AdminSearchEntry[] = [
    setting('Server name', 'settings', 'general', ['rename']),
    setting('Language for titles and descriptions', 'settings', 'general', ['metadata language']),
    setting('Server time zone', 'settings', 'general', ['clock', 'time zone for schedules']),
    setting('Server updates', 'settings', 'general', ['version', 'upgrade', 'automatic updates']),
    setting('Setup guide', 'settings', 'general', ['wizard', 'first run']),
    setting('Which version plays', 'settings', 'playback', ['streaming profile', 'direct play', 'bitrate', 'quality']),
    setting('Hardware acceleration', 'settings', 'playback', ['gpu', 'nvidia', 'nvenc', 'quick sync', 'intel', 'amd', 'vaapi', 'transcoding']),
    setting('Converting video', 'settings', 'playback', ['transcoding', 'transcoder', 'hevc', 'encoder', 'throttle']),
    setting('HDR and Dolby Vision', 'settings', 'playback', ['tone mapping', 'hdr10']),
    setting('Subtitles for foreign audio', 'settings', 'playback', ['forced subtitles']),
    setting('How long downloads work without the server', 'settings', 'playback', ['offline', 'downloads', 'save for offline']),
    setting('Space for smaller copies', 'settings', 'playback', ['offline', 'downloads', 'save for offline', '720p', '1080p', 'disk space']),
    setting('Public address', 'settings', 'remote', ['external url', 'domain', 'website address']),
    setting('Storage used', 'settings', 'storage', ['disk space']),
    setting('Unused files', 'settings', 'storage', ['clean up', 'delete files']),
    setting('Let people choose the format of a book', 'requests', 'servers', ['ebook', 'audiobook', 'chaptarr']),
    setting('Approve books and comics automatically', 'requests', 'approval', ['ebook', 'audiobook', 'auto approve']),
    setting('Scan every night', 'scanning', 'scans', ['nightly scan', 'schedule', 'automatic scan']),
    setting('Watch folders for new files', 'scanning', 'scans', ['file watcher', 'real-time', 'polling']),
    setting('Folders to skip', 'scanning', 'scans', ['ignored folders', 'exclude', 'recycle bin']),
    setting('More artwork from TVDB', 'scanning', 'scans', ['tvdb ids', 'posters']),
    setting('Find intros and credits', 'scanning', 'markers', ['skip intro', 'marker detection', 'analysis']),
    setting('Get skip markers online', 'scanning', 'markers', ['theintrodb', 'online markers']),
    setting('Preview pictures on the seek bar', 'scanning', 'thumbnails', ['thumbnails', 'scrub', 'trickplay']),
    setting('Get subtitles ready', 'scanning', 'thumbnails', ['extract subtitles', 'pre-extract']),
    { label: 'Delete titles that stay missing', path: '/admin/media-trash', icon: 'trash', place: 'Media Trash', keywords: ['retention', 'auto delete', 'purge', 'keep missing media'] },
    { label: 'Speech model', path: '/admin/read-along', icon: 'mic', place: 'Read-Along', keywords: ['whisper', 'download', 'audiobook'] },
    { label: 'Comics read aloud', path: '/admin/read-along', icon: 'mic', place: 'Read-Along', keywords: ['speech balloons', 'ocr', 'download'] },
    { label: 'Read comics ahead for Read aloud', path: '/admin/libraries', icon: 'folder', place: 'Libraries · Manage a comic library', keywords: ['ocr', 'comic text', 'speech balloons', 'text read'] },
    { label: 'Default voices for reading aloud', path: '/admin/read-along', icon: 'mic', place: 'Read-Along', keywords: ['narrator', 'speech', 'comics', 'e-books', 'tts'] },
    { label: "Vora's voices", path: '/admin/read-along', icon: 'mic', place: 'Read-Along', keywords: ['text to speech', 'tts', 'kokoro', 'download'] },
    { label: 'Merge duplicate TV shows', path: '/admin/dedupe', icon: 'copy', place: 'Duplicates', keywords: ['two entries'] },
    { label: 'Pause and rewind live TV', path: '/admin/live-tv', icon: 'tv', place: 'Live TV & DVR · Live TV', keywords: ['timeshift'] },
    { label: 'Check for channels that do not work', path: '/admin/live-tv', icon: 'tv', place: 'Live TV & DVR · Live TV', keywords: ['health check', 'dead channels'] },
];

const ENTRIES: AdminSearchEntry[] = [...PAGES, ...TABS, ...SETTINGS];

function score(entry: AdminSearchEntry, query: string): number {
    const label = entry.label.toLowerCase();
    if (label === query) return 1000;
    if (label.startsWith(query)) return 500;
    if (label.includes(query)) return 250;
    if (entry.keywords.some(keyword => keyword.startsWith(query))) return 150;
    if (entry.keywords.some(keyword => keyword.includes(query))) return 100;
    if (entry.place.toLowerCase().includes(query)) return 50;
    const words = query.split(/\s+/);
    const haystack = `${label} ${entry.keywords.join(' ')} ${entry.place.toLowerCase()}`;
    return words.length > 1 && words.every(word => haystack.includes(word)) ? 25 : 0;
}

/** Every page when nothing is typed, else the pages, tabs and settings that match, best first. */
export function searchAdmin(text: string): AdminSearchEntry[] {
    const query = text.trim().toLowerCase();
    if (!query) return PAGES;
    return ENTRIES
        .map(entry => ({ entry, score: score(entry, query) }))
        .filter(result => result.score > 0)
        .sort((a, b) => b.score - a.score)
        .map(result => result.entry);
}
