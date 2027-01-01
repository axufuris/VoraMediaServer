import { useEffect, useState } from 'react';
import { readingImportService, type ReadingImport, type ReadingServer } from '../../api/Books/readingImportService';
import { errorDetail, resolveReason } from '../../utils/apiError';
import Button from '../Client/Primitives/Button';
import Chip from '../Client/Primitives/Chip';
import { TextField } from '../Client/Primitives/Field';
import ReadingImportResult from './ReadingImportResult';

interface ReadingServerImportPanelProps {
    serverId?: string;
}

const KEY_FIELD = 'reading-server-key';

/** Brings reading history and places over from an Audiobookshelf, Komga or Kavita server, with the person's own key. */
export default function ReadingServerImportPanel({ serverId }: ReadingServerImportPanelProps) {
    const [servers, setServers] = useState<ReadingServer[]>([]);
    const [pickedId, setPickedId] = useState<string | null>(null);
    const [key, setKey] = useState('');
    const [replaceRatings, setReplaceRatings] = useState(false);
    const [result, setResult] = useState<ReadingImport | null>(null);
    const [busy, setBusy] = useState<'reading' | 'saving' | null>(null);
    const [error, setError] = useState<string | null>(null);

    useEffect(() => {
        let isCurrent = true;
        readingImportService.getServers(serverId)
            .then(found => { if (isCurrent) setServers(found); })
            .catch(reason => console.error('Failed to load the servers to import from', reason));
        return () => { isCurrent = false; };
    }, [serverId]);

    const server = servers.find(one => one.id === pickedId) ?? servers[0];
    if (!server) return null;

    const pick = (id: string) => {
        setPickedId(id);
        setKey('');
        setResult(null);
        setError(null);
    };

    const preview = async (replaces: boolean, readAgain: boolean) => {
        setReplaceRatings(replaces);
        setBusy('reading');
        setError(null);
        try {
            setResult(await readingImportService.previewServer(server.id, { key: key.trim(), replaceRatings: replaces, readAgain }, serverId));
        } catch (reason) {
            setResult(null);
            setError(resolveReason(reason) ?? `${server.name} couldn’t be read. Try again in a moment.`);
        } finally {
            setBusy(null);
        }
    };

    const save = async () => {
        setBusy('saving');
        setError(null);
        try {
            setResult(await readingImportService.saveServer(server.id, { key: key.trim(), replaceRatings }, serverId));
            setKey('');
        } catch (reason) {
            setError(errorDetail(reason, 'The import wasn’t saved'));
        } finally {
            setBusy(null);
        }
    };

    return (
        <section className="flex flex-col gap-4 rounded-lg border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-surface)] p-6 shadow-[var(--vora-shadow-lg)]">
            <h2 className="m-0 border-b border-[var(--vora-border-subtle)] pb-2 text-xl font-bold" style={{ color: 'var(--vora-text-primary)' }}>
                {servers.length === 1 ? `Import from ${server.name}` : 'Import from another book server'}
            </h2>
            <p className="m-0 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                Bring over what you have finished and your place in what you are in the middle of. You see what it changes before anything is saved.
            </p>
            {servers.length > 1 && (
                <div role="group" aria-label="Server to import from" className="flex flex-wrap gap-2">
                    {servers.map(one => <Chip key={one.id} type="button" aria-pressed={one.id === server.id} selected={one.id === server.id} disabled={busy !== null} onClick={() => pick(one.id)}>{one.name}</Chip>)}
                </div>
            )}
            <form
                className="flex flex-col gap-2"
                onSubmit={event => {
                    event.preventDefault();
                    if (key.trim() && busy === null) void preview(replaceRatings, true);
                }}
            >
                <label htmlFor={KEY_FIELD} className="text-sm font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{`Your ${server.name} key`}</label>
                <div className="flex flex-wrap items-center gap-3">
                    <TextField
                        id={KEY_FIELD}
                        type="password"
                        autoComplete="off"
                        className="min-w-0 max-w-md flex-1"
                        value={key}
                        disabled={busy !== null}
                        aria-describedby={`${KEY_FIELD}-help`}
                        onChange={event => {
                            setKey(event.target.value);
                            setResult(null);
                        }}
                    />
                    <Button variant={result && !result.isSaved ? 'secondary' : 'primary'} size="sm" type="submit" disabled={busy !== null || !key.trim()}>
                        {busy === 'reading' ? `Reading ${server.name}…` : 'Check'}
                    </Button>
                </div>
                <p id={`${KEY_FIELD}-help`} className="m-0 text-sm" style={{ color: 'var(--vora-text-muted)' }}>{`${server.whereToFindTheKey} Vora uses it for this import only and doesn’t keep it.`}</p>
            </form>

            {result && (
                <ReadingImportResult
                    result={result}
                    from={server.name}
                    replaceRatings={replaceRatings}
                    busy={busy}
                    onReplaceRatings={result.isSaved ? undefined : replaces => void preview(replaces, false)}
                    onImport={result.isSaved ? undefined : () => void save()}
                />
            )}

            {error && <p role="alert" className="m-0 text-sm" style={{ color: 'var(--vora-danger-text)' }}>{error}</p>}
        </section>
    );
}
