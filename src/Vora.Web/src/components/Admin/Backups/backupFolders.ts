import type { BackupFolderVM, BackupPathMapping } from '../../../api/System/backupsService';

export type FolderTargets = Record<string, string>;

export function initialFolderTargets(folders: BackupFolderVM[]): FolderTargets {
    const targets: FolderTargets = {};
    folders.forEach(folder => { targets[folder.path] = folder.suggested ?? folder.path; });
    return targets;
}

export function folderMappings(folders: BackupFolderVM[], targets: FolderTargets): BackupPathMapping[] {
    return folders
        .map(folder => ({ from: folder.path, to: (targets[folder.path] ?? folder.path).trim() }))
        .filter(mapping => mapping.to.length > 0 && mapping.to !== mapping.from);
}

export function folderNeedsAttention(folder: BackupFolderVM, target: string | undefined): boolean {
    return !folder.existsHere && (target ?? folder.path).trim() === folder.path;
}
