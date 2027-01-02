import { describe, it, expect } from 'vitest';
import { ADMIN_NAV } from './adminNavData';
import { searchAdmin } from './adminSearch';

const paths = (text: string) => searchAdmin(text).map(entry => entry.path);

describe('searching the admin', () => {
    it('lists the pages when nothing is typed', () => {
        expect(searchAdmin('  ').map(entry => entry.label)).toEqual(ADMIN_NAV.map(entry => entry.label));
    });

    it.each([
        ['hardware', '/admin/settings/playback'],
        ['gpu', '/admin/settings/playback'],
        ['time zone', '/admin/settings'],
        ['smtp', '/admin/settings/email'],
        ['public address', '/admin/settings/remote'],
        ['nightly scan', '/admin/scanning'],
        ['skip intro', '/admin/scanning/markers'],
        ['thumbnails', '/admin/scanning/thumbnails'],
        ['ldap', '/admin/users/sign-in'],
        ['invite', '/admin/users/sign-up'],
        ['comskip', '/admin/live-tv/dvr'],
        ['timeshift', '/admin/live-tv'],
        ['logs', '/admin/tasks/logs'],
        ['retention', '/admin/media-trash'],
        ['discord', '/admin/external-connections/outgoing-webhooks'],
        ['lidarr', '/admin/external-connections'],
        ['tokens', '/admin/ai/usage'],
        ['backup', '/admin/backups'],
    ])('finds "%s"', (text, path) => {
        expect(paths(text)).toContain(path);
    });

    it.each([
        ['system settings', '/admin/settings'],
        ['background tasks', '/admin/tasks'],
        ['request queue', '/admin/requests'],
        ['request servers', '/admin/requests/servers'],
        ['radarr', '/admin/requests/servers'],
        ['sonarr', '/admin/requests/servers'],
        ['external connections', '/admin/external-connections'],
        ['library updates', '/admin/external-connections'],
        ['smart lists', '/admin/smart-lists'],
        ['client defaults', '/admin/client-defaults'],
        ['media deduplication', '/admin/dedupe'],
        ['authorized devices', '/admin/devices'],
        ['sign-in providers', '/admin/users/sign-in'],
        ['appearance', '/admin/appearance'],
    ])('still finds a page by its old name, "%s"', (text, path) => {
        expect(paths(text)).toContain(path);
    });

    it('puts the closest name first', () => {
        expect(searchAdmin('settings')[0].label).toBe('Settings');
        expect(searchAdmin('time zone')[0].label).toBe('Server time zone');
    });

    it('finds words typed in another order', () => {
        expect(paths('episodes playback nothing')).toEqual([]);
        expect(paths('markers online')).toContain('/admin/scanning/markers');
    });
});
