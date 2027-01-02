import { vi } from 'vitest';
import type { DesktopDownloads, DownloadChange, SavedDownload } from '../desktop/desktopBridge';
import type { DownloadInfo } from '../offline/downloadInfo';
import { serverVault } from '../utils/serverVault';
import { fakeDesktopBridge } from './fakeDesktopBridge';

export const PROFILE = '11111111-1111-4111-8111-111111111111';
export const BOOK = '22222222-2222-4222-8222-222222222222';
export const OTHER = '33333333-3333-4333-8333-333333333333';

export const bookInfo = (change: Partial<DownloadInfo> = {}): DownloadInfo => ({
    id: BOOK, type: 'Audiobook', title: 'Night Train', line: 'Mara Field', version: 'v1', serverState: 'Ok', group: null, coverUrl: null, coverName: 'cover',
    packageName: null, parts: [{ name: 'part-1.mp3', startSeconds: 0, durationSeconds: 600 }, { name: 'part-2.mp3', startSeconds: 600, durationSeconds: 400 }],
    lengthSeconds: 1000, timesFinished: 0, ...change,
});

export const savedDownload = (info: DownloadInfo, change: Partial<SavedDownload> = {}): SavedDownload => ({
    profileId: PROFILE, key: `media-${info.id}`, info: JSON.stringify(info), state: 'saved', hold: null, savedBytes: 1000, totalBytes: 1000,
    addedAt: '2027-01-01T10:00:00Z', files: [], ...change,
});

export interface FakeDownloads {
    bridge: DesktopDownloads;
    texts: Map<string, string>;
    records: Map<string, SavedDownload>;
    put: (download: SavedDownload, texts?: Record<string, object>) => void;
    change: (change: DownloadChange) => void;
    read: <T>(key: string | null, name: string, profileId?: string | null) => T | null;
}

export function fakeDownloads(isOffline = false): FakeDownloads {
    const texts = new Map<string, string>();
    const records = new Map<string, SavedDownload>();
    const handlers = new Set<(change: DownloadChange) => void>();
    const at = (profileId: string | null, key: string | null, name: string) => `${profileId ?? ''}/${key ?? ''}/${name}`;
    const change = (next: DownloadChange) => { for (const handler of handlers) handler(next); };
    let limitBytes: number | null = null;
    const space = () => ({ freeBytes: 100 * 1024 ** 3, usedBytes: [...records.values()].reduce((sum, { savedBytes }) => sum + savedBytes, 0), limitBytes });
    const remove = (key: string) => {
        const record = records.get(key);
        records.delete(key);
        for (const name of [...texts.keys()]) if (name.includes(`/${key}/`)) texts.delete(name);
        if (record) change({ type: 'removed', profileId: record.profileId, key });
    };
    const bridge: DesktopDownloads = {
        isOffline,
        list: profileId => Promise.resolve([...records.values()].filter(record => record.profileId === profileId)),
        profiles: () => Promise.resolve([...new Set([...records.values()].map(record => record.profileId))]),
        space: () => Promise.resolve(space()),
        setLimit: vi.fn((_profileId: string, limit: number | null) => {
            limitBytes = limit;
            return Promise.resolve(space());
        }),
        save: vi.fn((profileId, key, info, files) => {
            const record: SavedDownload = { profileId, key, info, state: 'waiting', hold: null, savedBytes: 0, totalBytes: 1000, addedAt: '2027-01-01T10:00:00Z', files: files.map(file => file.name) };
            records.set(key, record);
            return Promise.resolve(record);
        }),
        setInfo: vi.fn((_profileId, key, info) => {
            const record = records.get(key);
            if (record) {
                records.set(key, { ...record, info });
                change({ type: 'changed', download: { ...record, info } });
            }
            return Promise.resolve();
        }),
        pause: vi.fn(() => Promise.resolve()),
        resume: vi.fn(() => Promise.resolve()),
        remove: vi.fn((_profileId, key) => {
            remove(key);
            return Promise.resolve();
        }),
        removeProfile: vi.fn(() => Promise.resolve()),
        removeAll: vi.fn(() => {
            for (const key of [...records.keys()]) remove(key);
            texts.clear();
            return Promise.resolve();
        }),
        readText: (profileId, key, name) => Promise.resolve(texts.get(at(profileId, key, name)) ?? null),
        writeText: (profileId, key, name, text) => {
            texts.set(at(profileId, key, name), text);
            return Promise.resolve();
        },
        rememberPin: vi.fn(() => Promise.resolve()),
        checkPin: vi.fn(() => Promise.resolve({ kind: 'right' as const })),
        saveApp: vi.fn(() => Promise.resolve()),
        serverAnswers: vi.fn(() => Promise.resolve(false)),
        goOffline: vi.fn(() => Promise.resolve(true)),
        goOnline: vi.fn(),
        onChange: handler => {
            handlers.add(handler);
            return () => { handlers.delete(handler); };
        },
    };
    window.voraDesktop = fakeDesktopBridge({ downloads: bridge }).bridge;
    serverVault.addOrUpdateServer({ id: 'home', name: 'Home', url: window.location.origin, token: '', profileId: PROFILE, isAdmin: false });
    serverVault.setActiveServerId('home');
    return {
        bridge,
        texts,
        records,
        change,
        put: (download, each = {}) => {
            records.set(download.key, download);
            for (const [name, value] of Object.entries(each)) texts.set(at(download.profileId, download.key, name), JSON.stringify(value));
        },
        read: <T,>(key: string | null, name: string, profileId: string | null = PROFILE) => {
            const text = texts.get(at(profileId, key, name));
            return text ? JSON.parse(text) as T : null;
        },
    };
}

export const allowAccess = (fake: FakeDownloads): void => {
    fake.texts.set(`${PROFILE}//check.json`, JSON.stringify({ checkedAt: Date.now(), validForSeconds: null, allowed: true, blocked: false }));
};
