import type { BackupFolderVM } from '../../../api/System/backupsService';
import { folderNeedsAttention, type FolderTargets } from './backupFolders';
import { TextField } from '../../Client/Primitives/Field';

interface BackupFolderMappingProps {
    folders: BackupFolderVM[];
    targets: FolderTargets;
    onChange: (path: string, target: string) => void;
}

export default function BackupFolderMapping({ folders, targets, onChange }: BackupFolderMappingProps) {
    if (folders.length === 0) return null;

    return (
        <div>
            <div className="text-xs font-semibold text-[var(--vora-text-muted)] uppercase tracking-wide mb-2">Folders</div>
            <p className="text-xs text-[var(--vora-text-muted)] mb-2">
                Where each of the backup's folders is on this server. Change a folder this server sees somewhere else, such as <span className="font-mono">D:\Media</span> for <span className="font-mono">/media</span> when moving from Docker to Windows. Library folders, titles found by their file, the DVR and backups folders and library update connections follow it.
            </p>
            <div className="space-y-2">
                {folders.map(folder => {
                    const target = targets[folder.path] ?? folder.path;
                    const attention = folderNeedsAttention(folder, target);
                    return (
                        <div key={folder.path} className="vora-card p-3">
                            <div className="text-sm font-mono text-[var(--vora-text-primary)] break-all">{folder.path}</div>
                            <div className="text-[11px] text-[var(--vora-text-muted)]">{folder.usedBy.join(' · ')}</div>
                            <label className="block mt-2 text-[11px] text-[var(--vora-text-secondary)]">
                                On this server
                                <TextField
                                    type="text"
                                    value={target}
                                    onChange={e => onChange(folder.path, e.target.value)}
                                    className="mt-1 font-mono text-xs"
                                    spellCheck={false}
                                />
                            </label>
                            {folder.existsHere && target.trim() === folder.path && (
                                <div className="mt-1 text-[11px] text-[var(--vora-text-muted)]">This server sees this folder.</div>
                            )}
                            {attention && (
                                <div className="mt-1 text-[11px] text-[var(--vora-warning-text)]">This server can't see this folder. Enter where it is here, or restore it as it is and edit it later.</div>
                            )}
                        </div>
                    );
                })}
            </div>
        </div>
    );
}
