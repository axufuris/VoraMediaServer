import type { ReadingImport } from '../../api/Books/readingImportService';
import Button from '../Client/Primitives/Button';
import Switch from '../Client/Primitives/Switch';
import { changesSomething, readingImportLines, SHELF_NAMES } from './readingImportText';

interface ReadingImportResultProps {
    result: ReadingImport;
    from: string;
    replaceRatings: boolean;
    busy: 'reading' | 'saving' | null;
    onReplaceRatings?: (replaces: boolean) => void;
    onImport?: () => void;
}

export default function ReadingImportResult({ result, from, replaceRatings, busy, onReplaceRatings, onImport }: ReadingImportResultProps) {
    return (
        <div className="flex flex-col gap-3 rounded-[var(--vora-radius-md)] p-4" style={{ border: '1px solid var(--vora-border-subtle)' }}>
            <p role="status" className="m-0 text-sm font-semibold" style={{ color: 'var(--vora-text-primary)' }}>
                {result.isSaved ? 'Import complete.' : `From ${from}`}
            </p>
            <ul className="m-0 flex list-none flex-col gap-1 p-0 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                {readingImportLines(result).map(line => <li key={line}>{line}</li>)}
            </ul>
            {result.missing.length > 0 && (
                <details>
                    <summary className="cursor-pointer text-sm" style={{ color: 'var(--vora-text-muted)' }}>{`Not in your library (${result.notInLibrary.toLocaleString()})`}</summary>
                    <ul className="custom-scrollbar mt-2 max-h-60 list-none space-y-1 overflow-y-auto p-0 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                        {result.missing.map((book, index) => (
                            <li key={index}>{[book.title, book.author, SHELF_NAMES[book.shelf]].filter(Boolean).join(' · ')}</li>
                        ))}
                    </ul>
                    {result.notInLibrary > result.missing.length && (
                        <p className="m-0 mt-1 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{`The first ${result.missing.length.toLocaleString()} are listed.`}</p>
                    )}
                </details>
            )}
            {onImport && (
                <div className="flex flex-wrap items-center justify-between gap-3 border-t border-[var(--vora-border-subtle)] pt-3">
                    <label className="flex items-center gap-3 text-sm" style={{ color: 'var(--vora-text-primary)' }}>
                        <Switch checked={replaceRatings} disabled={busy !== null} aria-label="Replace my ratings" onChange={replaces => onReplaceRatings?.(replaces)} />
                        Replace my ratings
                    </label>
                    {changesSomething(result)
                        ? <Button variant="primary" size="sm" type="button" disabled={busy !== null} onClick={onImport}>{busy === 'saving' ? 'Importing…' : 'Import'}</Button>
                        : <span className="text-sm" style={{ color: 'var(--vora-text-muted)' }}>There is nothing new to import.</span>}
                </div>
            )}
        </div>
    );
}
