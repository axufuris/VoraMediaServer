import { describe, expect, it } from 'vitest';
import type { SavedDownload } from '../../desktop/desktopBridge';
import { bookInfo, savedDownload } from '../../test/fakeDownloads';
import type { DownloadInfo } from '../../offline/downloadInfo';
import { downloadSize, groupsOf, pageNotice, statusOf } from './downloadLabels';

const title = (change: Partial<SavedDownload> = {}, info: Partial<DownloadInfo> = {}) => {
    const full = bookInfo(info);
    return { info: full, download: savedDownload(full, change), state: { bookId: full.id, positionSeconds: 400, progress: 0.4, isFinished: false, timesFinished: 0 } };
};

describe('what a download says', () => {
    it('names a size', () => {
        expect(downloadSize(20 * 1024 ** 3)).toBe('20 GB');
        expect(downloadSize(1.24 * 1024 ** 3)).toBe('1.2 GB');
        expect(downloadSize(10)).toBe('1 MB');
    });

    it('says how far a download is and why it waits', () => {
        expect(statusOf(title({ state: 'saving', savedBytes: 50 * 1024 ** 2, totalBytes: 100 * 1024 ** 2 }), false)).toMatchObject({ text: '50% · 50 MB of 100 MB', percent: 50 });
        expect(statusOf(title({ state: 'paused', hold: 'connection', savedBytes: 250 }), false).text).toBe('Paused: no connection · 25%');
        expect(statusOf(title({ state: 'paused', hold: 'person', savedBytes: 250 }), false).text).toBe('Paused · 25%');
    });

    it('says what is left to hear, unless the download is locked', () => {
        expect(statusOf(title(), false).text).toBe('10 min left');
        expect(statusOf(title(), true).text).toContain('Connect to your server');
    });

    it('puts titles of one series together only when there are several', () => {
        const group = { id: 'series', title: 'Harbour' };
        const groups = groupsOf([title({}, { id: 'a', group }), title({}, { id: 'b', group }), title({ savedBytes: 5000 }, { id: 'c', group: { id: 'alone', title: 'Alone' } }), title({ state: 'saving' }, { id: 'd' })]);

        expect(groups.map(({ title: name, titles }) => [name, titles.length])).toEqual([[null, 1], ['Harbour', 2]]);
    });

    it('explains a stop for space', () => {
        const space = { freeBytes: 50 * 1024 ** 3, usedBytes: 0, limitBytes: 20 * 1024 ** 3 };
        const held = [title({ state: 'paused', hold: 'limit' })];
        expect(pageNotice({ titles: held, space, isLocked: false }, false)).toMatchObject({ action: 'change-space' });
        expect(pageNotice({ titles: held, space: { ...space, freeBytes: 1024 }, isLocked: false }, false)?.text).toContain('less than 2 GB');
        expect(pageNotice({ titles: [title()], space, isLocked: false }, false)).toBeNull();
    });
});
