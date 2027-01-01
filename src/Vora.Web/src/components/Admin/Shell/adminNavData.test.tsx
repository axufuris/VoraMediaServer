import { describe, it, expect } from 'vitest';
import { ADMIN_NAV, Icons, NAV_SECTIONS, navEntryAt, resolveAdminPath } from './adminNavData';

describe('the admin menu', () => {
    it('lists every page once, in six groups', () => {
        const groups = NAV_SECTIONS.map(section => [section, ADMIN_NAV.filter(entry => entry.section === section).map(entry => entry.label)]);

        expect(groups).toEqual([
            ['Overview', ['Dashboard', 'History', 'Requests']],
            ['Media', ['Libraries', 'Scanning & Analysis', 'Home Screen Rows', 'Poster Overlays', 'Duplicates', 'Media Trash']],
            ['Features', ['Live TV & DVR', 'Internet Radio', 'Podcasts', 'Read-Along', 'Discover', 'For You']],
            ['People', ['Users & Access', 'Devices', 'New Profile Defaults']],
            ['Appearance', ['Client Templates', 'Admin Themes']],
            ['Server', ['Settings', 'AI', 'Plugins', 'Webhooks & API Keys', 'Tasks & Logs', 'Backup & Restore']],
        ]);
        expect(new Set(ADMIN_NAV.map(entry => entry.pathTemplate)).size).toBe(ADMIN_NAV.length);
    });

    it('uses icons that exist', () => {
        ADMIN_NAV.forEach(entry => expect(Icons[entry.icon]).toBeTruthy());
    });

    it('moves under the server on the multi-server form', () => {
        expect(resolveAdminPath('/admin/external-connections', 's1')).toBe('/admin/server/s1/external-connections');
        expect(resolveAdminPath('/admin/external-connections')).toBe('/admin/external-connections');
        expect(resolveAdminPath('/admin/history/music', 's1')).toBe('/admin/server/s1/history/music');
    });

    it.each([
        ['/admin', undefined, 'Dashboard'],
        ['/admin/history/music', undefined, 'History'],
        ['/admin/libraries/1/manage', undefined, 'Libraries'],
        ['/admin/server/s1', 's1', 'Dashboard'],
        ['/admin/server/s1/tasks/logs', 's1', 'Tasks & Logs'],
    ])('knows which entry %s belongs to', (pathname, serverId, label) => {
        expect(navEntryAt(pathname, serverId)?.label).toBe(label);
    });
});
