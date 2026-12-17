import { describe, expect, it } from 'vitest';
import type { BackupFolderVM } from '../../../api/System/backupsService';
import { folderMappings, folderNeedsAttention, initialFolderTargets } from './backupFolders';

const folders: BackupFolderVM[] = [
    { path: '/media/Movies', usedBy: ['Library Movies'], existsHere: false, suggested: 'D:\\Media\\Movies' },
    { path: '/recordings', usedBy: ['DVR recordings'], existsHere: false, suggested: null },
    { path: '/media/TV', usedBy: ['Library TV Shows'], existsHere: true, suggested: null }
];

describe('initialFolderTargets', () => {
    it("starts each folder on this server's suggestion, else the backup's own path", () => {
        expect(initialFolderTargets(folders)).toEqual({
            '/media/Movies': 'D:\\Media\\Movies',
            '/recordings': '/recordings',
            '/media/TV': '/media/TV'
        });
    });
});

describe('folderMappings', () => {
    it('sends only the folders that change, trimmed', () => {
        const targets = { ...initialFolderTargets(folders), '/recordings': '  E:\\DVR  ' };
        expect(folderMappings(folders, targets)).toEqual([
            { from: '/media/Movies', to: 'D:\\Media\\Movies' },
            { from: '/recordings', to: 'E:\\DVR' }
        ]);
    });

    it('treats a cleared field as keeping the folder', () => {
        expect(folderMappings(folders, { '/media/Movies': ' ' })).toEqual([]);
    });
});

describe('folderNeedsAttention', () => {
    it("flags a folder this server can't see that is still on its old path", () => {
        expect(folderNeedsAttention(folders[1], '/recordings')).toBe(true);
        expect(folderNeedsAttention(folders[1], 'E:\\DVR')).toBe(false);
        expect(folderNeedsAttention(folders[2], '/media/TV')).toBe(false);
    });
});
