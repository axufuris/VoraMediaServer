import { useState, type ReactNode } from 'react';
import { libraryAdminService, type BookNameOutcome, type BookNamePreviewFileVM, type BookNamePreviewVM } from '../../../api/Media/libraryAdminService';
import { errorDetail } from '../../../utils/apiError';
import Button from '../../Client/Primitives/Button';
import Checkbox from '../Primitives/Checkbox';
import NamePatternChoice from './NamePatternChoice';

export type BookLibraryType = 'EBook' | 'Audiobook' | 'Comic';

interface BookFileNamesFieldsProps {
    type: BookLibraryType;
    folderPaths: string[];
    excludeFilters: string[];
    scannerRegex?: string;
    onScannerRegexChange: (pattern: string | undefined) => void;
    serverId?: string;
}

interface Wording {
    automatic: string;
    needs: string;
    groups: string[];
    placeholder: string;
    readFrom: string;
    titleOnly: string;
    title: string;
}

const WORDS: Record<BookLibraryType, Wording> = {
    EBook: {
        automatic: 'Reads the author, series and number from the folders and the file name, such as Author/Series/02 - Title.epub.',
        needs: 'Title',
        groups: ['Author', 'Series', 'SeriesIndex', 'Year'],
        placeholder: '^(?<Author>[^/]+)/(?<Series>[^/]+)/(?<SeriesIndex>\\d+) - (?<Title>[^/]+)$',
        readFrom: 'the path of the file inside the library folder, without the file ending',
        titleOnly: 'only give a title',
        title: 'Title',
    },
    Audiobook: {
        automatic: 'Reads the author, series, number and narrator from the folders, such as Author/Series/02 - Title. All files in one folder are one book.',
        needs: 'Title',
        groups: ['Author', 'Series', 'SeriesIndex', 'Year', 'Narrator'],
        placeholder: '^(?<Author>[^/]+)/(?<Series>[^/]+)/(?<SeriesIndex>\\d+) - (?<Title>[^/]+)$',
        readFrom: 'the path of the book’s folder inside the library folder',
        titleOnly: 'only give a title',
        title: 'Title',
    },
    Comic: {
        automatic: 'Reads the series, volume, issue number and year from the names that Mylar, Kapowarr and most comic files use, such as Series (2016) #007.cbz.',
        needs: 'Series',
        groups: ['Issue', 'IssueEnd', 'Volume', 'VolumeYear', 'Year', 'Special', 'IssueTitle'],
        placeholder: '^(?<Series>[^/]+)/(?<Year>\\d{4}) no (?<Issue>\\d+)$',
        readFrom: 'the path of the file inside the library folder, without the file ending',
        titleOnly: 'have no issue number',
        title: 'Comic',
    },
};

const HOW: Record<BookNameOutcome, string> = { Pattern: 'Your pattern', Automatic: 'Automatic', TitleOnly: 'Title only' };

const count = (found: number) => `${found.toLocaleString()} ${found === 1 ? 'title' : 'titles'}`;

const mono = (name: string): ReactNode => <span key={name} className="font-mono">{name}</span>;
const joined = (names: string[]): ReactNode[] => names.flatMap((name, index) => (index === 0 ? [mono(name)] : [', ', mono(name)]));

const seriesOf = ({ series, number }: BookNamePreviewFileVM) => [series, number && `#${number}`].filter(Boolean).join(' ');

function summary(preview: BookNamePreviewVM, words: Wording): string {
    const parts = [
        preview.readByPattern > 0 && `${preview.readByPattern.toLocaleString()} read by your pattern`,
        preview.readAutomatically > 0 && `${preview.readAutomatically.toLocaleString()} read automatically`,
        preview.titleOnly > 0 && `${preview.titleOnly.toLocaleString()} ${words.titleOnly}`,
    ].filter(Boolean);
    return `Found ${count(preview.titlesFound)}${parts.length > 0 ? `: ${parts.join(', ')}` : ''}.`;
}

export default function BookFileNamesFields({ type, folderPaths, excludeFilters, scannerRegex, onScannerRegexChange, serverId }: BookFileNamesFieldsProps) {
    const words = WORDS[type];
    const [draft, setDraft] = useState(scannerRegex ?? '');
    const [usesPattern, setUsesPattern] = useState(draft.trim() !== '');
    const [checked, setChecked] = useState<{ pattern: string; preview: BookNamePreviewVM } | null>(null);
    const [checking, setChecking] = useState(false);
    const [failure, setFailure] = useState<string | null>(null);
    const [onlyTitles, setOnlyTitles] = useState(false);

    const pattern = usesPattern ? draft.trim() : '';
    const preview = checked?.preview;
    const isStale = checked !== null && checked.pattern !== pattern;
    const shown = preview?.files.filter(file => !onlyTitles || file.outcome === 'TitleOnly') ?? [];
    const differs = preview?.automaticReadsDifferently ?? 0;

    const choose = (own: boolean, text = draft) => {
        setUsesPattern(own);
        setDraft(text);
        onScannerRegexChange(own ? text.trim() || undefined : undefined);
    };

    const check = async () => {
        setChecking(true);
        setFailure(null);
        try {
            const found = await libraryAdminService.previewBookFileNames({ type, folderPaths, scannerRegex: pattern || null, excludeFilters }, serverId);
            setChecked({ pattern, preview: found });
            setOnlyTitles(false);
        } catch (error) {
            setFailure(errorDetail(error, "Couldn't check the files"));
        } finally {
            setChecking(false);
        }
    };

    return (
        <div className="space-y-4">
            <NamePatternChoice
                label="File names"
                automatic={words.automatic}
                custom={<>Your own regular expression, tried first on {words.readFrom}. It needs a {mono(words.needs)} group, and can have {joined(words.groups)}.</>}
                placeholder={words.placeholder}
                pattern={draft}
                usesPattern={usesPattern}
                onAutomatic={() => choose(false)}
                onCustom={() => choose(true)}
                onPatternChange={text => choose(true, text)}
            />

            <div className="flex flex-wrap items-center gap-3">
                <Button type="button" onClick={() => { void check(); }} disabled={checking || folderPaths.length === 0}>
                    {checking ? 'Checking…' : preview ? 'Check again' : 'Check my files'}
                </Button>
                <span className="min-w-0 flex-1 basis-60 text-xs text-[var(--vora-text-muted)]">
                    {folderPaths.length === 0 ? 'Add a folder first.' : 'Shows what Vora reads from the names. Details inside the files still win when the library is scanned. Nothing is changed.'}
                </span>
            </div>

            {failure && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{failure}</p>}

            {preview && (
                <div className={'space-y-3 rounded-md border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-4' + (isStale ? ' opacity-60' : '')}>
                    {isStale && <p className="text-xs font-semibold text-[var(--vora-warning-text)]">The pattern changed since this check. Check again to see what it does.</p>}
                    {preview.patternProblem && <p className="text-sm text-[var(--vora-danger-text)]">{preview.patternProblem} Until it's fixed, files are read automatically.</p>}
                    <p className="text-sm text-[var(--vora-text-primary)]" role="status">{summary(preview, words)}</p>
                    {preview.moreFilesThanChecked && <p className="text-xs text-[var(--vora-text-muted)]">Only the first 50,000 files were checked.</p>}
                    {differs > 0 && (
                        <div className="flex flex-wrap items-center gap-3 text-sm text-[var(--vora-text-primary)]">
                            <span>Automatic would read {count(differs)} differently.</span>
                            <Button type="button" onClick={() => choose(false)}>Use Automatic</Button>
                        </div>
                    )}
                    {preview.titleOnly > 0 && preview.titleOnly < preview.titlesFound && (
                        <label className="flex w-fit cursor-pointer items-center gap-2 text-xs text-[var(--vora-text-secondary)]">
                            <Checkbox checked={onlyTitles} onChange={event => setOnlyTitles(event.target.checked)} />
                            Only those that {words.titleOnly}
                        </label>
                    )}
                    {shown.length > 0 && <FoundNames files={shown} type={type} titleHeading={words.title} />}
                    {preview.files.length < preview.titlesFound && (
                        <p className="text-xs text-[var(--vora-text-muted)]">Showing {preview.files.length.toLocaleString()} of {preview.titlesFound.toLocaleString()}, the ones with the least in their names first.</p>
                    )}
                </div>
            )}
        </div>
    );
}

function FoundNames({ files, type, titleHeading }: { files: BookNamePreviewFileVM[]; type: BookLibraryType; titleHeading: string }) {
    const columns: [heading: string, read: (file: BookNamePreviewFileVM) => string | number | null | undefined][] = [
        [titleHeading, file => file.title],
        ...(type === 'Comic' ? [] : [
            ['Author', file => file.author],
            ['Series', seriesOf],
        ] satisfies [string, (file: BookNamePreviewFileVM) => string | null | undefined][]),
        ...(type === 'Audiobook' ? [['Narrator', file => file.narrator]] satisfies [string, (file: BookNamePreviewFileVM) => string | null | undefined][] : []),
        ['Year', file => file.year],
        ['How', file => HOW[file.outcome]],
    ];
    return (
        <div className="max-h-80 overflow-auto rounded-md border border-[var(--vora-border-subtle)]">
            <table className="w-full min-w-[36rem] text-left text-xs">
                <thead className="sticky top-0 bg-[var(--vora-bg-surface)] text-[var(--vora-text-muted)]">
                    <tr>
                        <th className="px-3 py-2 font-semibold">{type === 'Audiobook' ? 'Folder or file' : 'File'}</th>
                        {columns.map(([heading]) => <th key={heading} className="px-3 py-2 font-semibold">{heading}</th>)}
                    </tr>
                </thead>
                <tbody>
                    {files.map(file => (
                        <tr key={file.path} className="border-t border-[var(--vora-border-subtle)]">
                            <td className="break-all px-3 py-1.5 font-mono text-[var(--vora-text-secondary)]">{file.path}</td>
                            {columns.map(([heading, read]) => <td key={heading} className="px-3 py-1.5 text-[var(--vora-text-primary)]">{read(file) ?? ''}</td>)}
                        </tr>
                    ))}
                </tbody>
            </table>
        </div>
    );
}
