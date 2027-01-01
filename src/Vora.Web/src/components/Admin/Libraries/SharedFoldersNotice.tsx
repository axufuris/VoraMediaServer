import { useEffect, useState } from 'react';
import { libraryAdminService, type SharedFolderVM } from '../../../api/Media/libraryAdminService';
import { LIBRARY_TYPE_LABELS } from '../../../utils/libraryTypes';
import Checkbox from '../Primitives/Checkbox';

export interface LeftOutElsewhere {
    libraryId: string;
    folderPath: string;
}

interface SharedFoldersNoticeProps {
    type: string;
    folderPaths: string[];
    excludeFilters?: string[];
    libraryId?: string;
    leftOutElsewhere: LeftOutElsewhere[];
    onLeaveOutElsewhere: (folders: LeftOutElsewhere[]) => void;
    onLeaveOutHere: (folderPath: string) => void;
    serverId?: string;
}

export default function SharedFoldersNotice({ type, folderPaths, excludeFilters, libraryId, leftOutElsewhere, onLeaveOutElsewhere, onLeaveOutHere, serverId }: SharedFoldersNoticeProps) {
    const [shared, setShared] = useState<SharedFolderVM[]>([]);
    const question = JSON.stringify({ type, folderPaths, excludeFilters, libraryId });

    useEffect(() => {
        let current = true;
        const asked = JSON.parse(question) as { type: string; folderPaths: string[]; excludeFilters?: string[]; libraryId?: string };
        const answer = asked.folderPaths.length === 0 ? Promise.resolve([]) : libraryAdminService.findSharedFolders(asked, serverId);
        answer
            .then(found => { if (current) setShared(found); })
            .catch(error => console.error('Failed to compare the library folders', error));
        return () => { current = false; };
    }, [question, serverId]);

    if (shared.length === 0) return null;
    const toggle = (folder: SharedFolderVM, leaveOut: boolean) => {
        const others = leftOutElsewhere.filter(each => each.libraryId !== folder.libraryId || each.folderPath !== folder.folderPath);
        onLeaveOutElsewhere(leaveOut ? [...others, { libraryId: folder.libraryId, folderPath: folder.folderPath }] : others);
    };

    return (
        <ul className="m-0 list-none space-y-3 rounded-md border border-[var(--vora-warning-500)]/40 bg-[var(--vora-warning-soft)] p-4 text-sm text-[var(--vora-text-primary)]" aria-label="Folders another library reads too">
            {shared.map(folder => {
                const where = <><span className="break-all font-mono">{folder.overlap === 'Around' ? folder.otherFolderPath : folder.folderPath}</span> is also read by the {LIBRARY_TYPE_LABELS[folder.libraryType] ?? folder.libraryType} library “{folder.libraryName}”.</>;
                const key = `${folder.libraryId}|${folder.folderPath}|${folder.otherFolderPath}`;
                if (folder.overlap === 'Same') {
                    return <li key={key}>{where} Some files would show up in both. Give each library its own folder, or leave out the parts it shouldn’t have.</li>;
                }
                const isInside = folder.overlap === 'Inside';
                return (
                    <li key={key} className="space-y-2">
                        <p className="m-0">{where} Its files would show up in both.</p>
                        <label className="flex w-fit cursor-pointer items-start gap-3">
                            <Checkbox
                                className="mt-0.5"
                                checked={isInside && leftOutElsewhere.some(each => each.libraryId === folder.libraryId && each.folderPath === folder.folderPath)}
                                onChange={event => (isInside ? toggle(folder, event.target.checked) : onLeaveOutHere(folder.otherFolderPath))}
                            />
                            <span>
                                {isInside ? `Leave this folder out of “${folder.libraryName}” when I save` : 'Leave that folder out of this library'}
                                {isInside && <span className="block text-xs text-[var(--vora-text-muted)]">Titles from this folder leave “{folder.libraryName}”. The files aren’t touched.</span>}
                            </span>
                        </label>
                    </li>
                );
            })}
        </ul>
    );
}
