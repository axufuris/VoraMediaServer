import { useState } from 'react';
import Button from '../../Client/Primitives/Button';
import { TextField } from '../../Client/Primitives/Field';
import FolderPathInput from '../FolderBrowser/FolderPathInput';
import FieldLabel from '../Primitives/FieldLabel';
import { splitFilters } from './excludedFolders';
import { LIBRARY_INFO } from './libraryFieldInfo';

interface ExcludeFiltersFieldsProps {
    filters: string[] | undefined;
    onChange: (filters: string[]) => void;
    serverId?: string;
    forBooks?: boolean;
}

const wordsIn = (text: string) => text.split(',').map(word => word.trim()).filter(Boolean);

export default function ExcludeFiltersFields({ filters, onChange, serverId, forBooks = false }: ExcludeFiltersFieldsProps) {
    const { words, folders } = splitFilters(filters);
    const [text, setText] = useState(words.join(', '));
    const [folder, setFolder] = useState('');

    const leaveOut = (path: string) => {
        const wanted = path.trim();
        if (splitFilters([wanted]).folders.length === 0) return;
        if (!folders.includes(wanted)) onChange([...words, ...folders, wanted]);
        setFolder('');
    };

    return (
        <div className="space-y-5">
            <div className="space-y-2">
                <TextField
                    type="text"
                    aria-label="Exclude filters"
                    value={text}
                    onChange={event => {
                        setText(event.target.value);
                        onChange([...splitFilters(wordsIn(event.target.value)).words, ...folders]);
                    }}
                    spellCheck={false}
                    placeholder={forBooks ? 'e.g. .part, sample, WIP' : 'e.g. .TDARR, .sample, WIP'}
                    className="font-mono text-xs"
                />
                <p className="text-xs text-[var(--vora-text-muted)]">
                    Comma-separated. Any file whose name contains one of these (case-insensitive) is skipped by the scanner, which is useful for {forBooks ? 'samples, or files still being downloaded or converted' : <>files still being transcoded (e.g. <span className="font-mono">.TDARR</span>)</>}. Rename the file to have it picked up.
                </p>
            </div>
            <div className="space-y-3">
                <FieldLabel info={LIBRARY_INFO.leftOutFolders}>Left out folders</FieldLabel>
                {folders.map(path => (
                    <div key={path} className="flex items-center justify-between gap-3 rounded-md border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-3">
                        <span className="break-all font-mono text-sm text-[var(--vora-text-secondary)]">{path}</span>
                        <Button type="button" variant="danger-soft" size="xs" className="shrink-0" aria-label={`Scan ${path} again`} onClick={() => onChange([...words, ...folders.filter(each => each !== path)])}>Remove</Button>
                    </div>
                ))}
                <div className="flex flex-wrap gap-2">
                    <div className="min-w-[260px] flex-1">
                        <FolderPathInput value={folder} onChange={setFolder} onBrowseSelect={leaveOut} onEnter={() => leaveOut(folder)} placeholder="Pick or paste a folder to skip" serverId={serverId} browseLabel="Find folder" modalTitle="Leave out a folder" />
                    </div>
                    <Button type="button" onClick={() => leaveOut(folder)}>Leave out</Button>
                </div>
            </div>
        </div>
    );
}
