import { useEffect, useRef, useState } from 'react';
import { libraryService } from '../../api/Media/libraryService';
import { readingImportService, type ReadingImport } from '../../api/Books/readingImportService';
import { errorDetail, resolveReason } from '../../utils/apiError';
import Button from '../Client/Primitives/Button';
import ReadingImportResult from './ReadingImportResult';

interface ReadingImportPanelProps {
    serverId?: string;
}

const BOOK_LIBRARIES = new Set(['Audiobook', 'EBook']);

/** Brings reading history and ratings over from a file exported at Goodreads, StoryGraph or Calibre. */
export default function ReadingImportPanel({ serverId }: ReadingImportPanelProps) {
    const [hasBooks, setHasBooks] = useState(false);
    const [file, setFile] = useState<File | null>(null);
    const [replaceRatings, setReplaceRatings] = useState(false);
    const [result, setResult] = useState<ReadingImport | null>(null);
    const [busy, setBusy] = useState<'reading' | 'saving' | null>(null);
    const [error, setError] = useState<string | null>(null);
    const input = useRef<HTMLInputElement>(null);

    useEffect(() => {
        let isCurrent = true;
        libraryService.getLibraries(serverId)
            .then(libraries => { if (isCurrent) setHasBooks(libraries.some(library => BOOK_LIBRARIES.has(library.type))); })
            .catch(reason => console.error('Failed to load the libraries', reason));
        return () => { isCurrent = false; };
    }, [serverId]);

    if (!hasBooks) return null;

    const preview = async (picked: File, replaces: boolean) => {
        setFile(picked);
        setReplaceRatings(replaces);
        setBusy('reading');
        setError(null);
        try {
            setResult(await readingImportService.preview(picked, replaces, serverId));
        } catch (reason) {
            setResult(null);
            setFile(null);
            setError(resolveReason(reason) ?? 'The file couldn’t be read. Try again in a moment.');
        } finally {
            setBusy(null);
        }
    };

    const save = async (picked: File) => {
        setBusy('saving');
        setError(null);
        try {
            setResult(await readingImportService.save(picked, replaceRatings, serverId));
            setFile(null);
        } catch (reason) {
            setError(errorDetail(reason, 'The import wasn’t saved'));
        } finally {
            setBusy(null);
        }
    };

    return (
        <section className="flex flex-col gap-4 rounded-lg border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-surface)] p-6 shadow-[var(--vora-shadow-lg)]">
            <h2 className="m-0 border-b border-[var(--vora-border-subtle)] pb-2 text-xl font-bold" style={{ color: 'var(--vora-text-primary)' }}>Import from Goodreads, StoryGraph or Calibre</h2>
            <div className="flex flex-col gap-3 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                <p className="m-0">Bring over the books you have read, when you read them, your star ratings, and the books you want to read. Reviews are not imported.</p>
                <ul className="m-0 flex list-disc flex-col gap-1 pl-5">
                    <li>Goodreads: My Books, then Import and export, then Export library.</li>
                    <li>StoryGraph: Manage account, then Export StoryGraph library.</li>
                    <li>Calibre: Create a catalog of the books in your library, as CSV. It brings your ratings, and the books a Yes/No column named #read marks as read.</li>
                </ul>
                <p className="m-0">Pick the CSV file here. You see what it changes before anything is saved, and the file isn’t kept.</p>
            </div>

            <Button className="self-start" variant={file ? 'secondary' : 'primary'} size="sm" type="button" disabled={busy !== null} onClick={() => input.current?.click()}>
                {busy === 'reading' ? 'Reading the file…' : file || result ? 'Choose another file' : 'Choose a file'}
            </Button>
            <input
                ref={input}
                type="file"
                accept=".csv,text/csv"
                aria-label="Goodreads, StoryGraph or Calibre export"
                hidden
                onChange={event => {
                    const picked = event.target.files?.[0];
                    event.target.value = '';
                    if (picked) void preview(picked, replaceRatings);
                }}
            />

            {result && (
                <ReadingImportResult
                    result={result}
                    from={`your ${result.source ?? 'exported'} file`}
                    replaceRatings={replaceRatings}
                    busy={busy}
                    onReplaceRatings={file ? replaces => void preview(file, replaces) : undefined}
                    onImport={file ? () => void save(file) : undefined}
                />
            )}

            {error && <p role="alert" className="m-0 text-sm" style={{ color: 'var(--vora-danger-text)' }}>{error}</p>}
        </section>
    );
}
