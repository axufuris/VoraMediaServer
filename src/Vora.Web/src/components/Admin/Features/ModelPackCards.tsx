import { useCallback, useEffect, useState } from 'react';
import { modelPackService, type ModelPack } from '../../../api/Books/modelPackService';
import { useDialog } from '../../../dialogs';
import { errorDetail } from '../../../utils/apiError';
import { formatBytes } from '../../../utils/formatBytes';
import Button from '../../Client/Primitives/Button';
import HealthBadge from '../Primitives/HealthBadge';

const WHILE_DOWNLOADING_MS = 2_000;
const OTHERWISE_MS = 15_000;

const PACK_TEXT: Record<string, { title: string; detail: string }> = {
    'comic-text': {
        title: 'Comics read aloud',
        detail: 'Lets the server read the words in speech balloons, so comics can be read aloud. Each page takes a few seconds the first time. A comic library can also have its comics read ahead: see Text for Read aloud on the library’s Manage page.',
    },
    voices: {
        title: "Vora's voices",
        detail: 'Nine English voices that sound the same on every device. They read comics, and e-books that have no audiobook. Without them, the voices of the browser are used. The speech is made on this server and nothing is sent anywhere.',
    },
};

interface ModelPackCardsProps {
    serverId?: string;
    onReady?: (packIds: string) => void;
}

export default function ModelPackCards({ serverId, onReady }: ModelPackCardsProps) {
    const dialog = useDialog();
    const [packs, setPacks] = useState<ModelPack[]>([]);
    const [failure, setFailure] = useState<string | null>(null);
    const [busy, setBusy] = useState(false);
    const isDownloading = packs.some(pack => pack.progress != null);

    const load = useCallback(async () => {
        try {
            const found = await modelPackService.list(serverId);
            setPacks(found);
            onReady?.(found.filter(pack => pack.isReady).map(pack => pack.id).join());
            setFailure(null);
        } catch (error) {
            setFailure(errorDetail(error, "Couldn't load the files for reading aloud"));
        }
    }, [serverId, onReady]);

    useEffect(() => {
        const first = setTimeout(() => { void load(); });
        const timer = setInterval(() => { void load(); }, isDownloading ? WHILE_DOWNLOADING_MS : OTHERWISE_MS);
        return () => { clearTimeout(first); clearInterval(timer); };
    }, [load, isDownloading]);

    const run = async (action: () => Promise<void>, problem: string) => {
        setBusy(true);
        try {
            await action();
            await load();
        } catch (error) {
            await dialog.alert({ title: problem, message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
        } finally {
            setBusy(false);
        }
    };

    const remove = async (pack: ModelPack, title: string) => {
        const sure = await dialog.confirm({
            title: `Remove the files for ${title}?`,
            message: `This frees up to ${formatBytes(pack.sizeBytes)}. You can download them again at any time.`,
            confirmText: 'Remove',
            tone: 'danger',
        });
        if (sure) await run(() => modelPackService.remove(pack.id, serverId), "Couldn't remove the files");
    };

    return (
        <>
            {failure && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{failure}</p>}
            {packs.map(pack => {
                const { title, detail } = PACK_TEXT[pack.id] ?? { title: pack.id, detail: '' };
                const percent = pack.progress == null ? null : Math.floor(pack.progress * 100);
                return (
                    <section key={pack.id} className="vora-card p-5" aria-label={title}>
                        <div className="flex flex-wrap items-start justify-between gap-4">
                            <div className="min-w-0 flex-1 basis-80">
                                <h2 className="flex flex-wrap items-center gap-3 text-base font-semibold text-[var(--vora-text-primary)]">
                                    {title}
                                    {pack.isReady && percent == null && <HealthBadge tone="ok">Downloaded, {formatBytes(pack.sizeBytes)}</HealthBadge>}
                                </h2>
                                <p className="mt-1 text-sm text-[var(--vora-text-secondary)]">{detail}</p>
                            </div>
                            <div className="flex shrink-0 gap-2">
                                {!pack.isReady && percent == null && (
                                    <Button type="button" size="sm" variant="primary" disabled={busy} aria-label={`Download ${title}`} onClick={() => { void run(() => modelPackService.download(pack.id, serverId), "Couldn't start the download"); }}>
                                        Download ({formatBytes(pack.sizeBytes)})
                                    </Button>
                                )}
                                {pack.hasFiles && percent == null && (
                                    <Button type="button" size="sm" disabled={busy} aria-label={`Remove ${title}`} onClick={() => { void remove(pack, title); }}>Remove</Button>
                                )}
                            </div>
                        </div>
                        {percent != null && (
                            <div className="mt-4">
                                <div role="progressbar" aria-label={`Downloading ${title}`} aria-valuenow={percent} aria-valuemin={0} aria-valuemax={100} className="h-2 overflow-hidden rounded-full bg-[var(--vora-bg-sunken)]">
                                    <div className="h-full rounded-full bg-[var(--vora-accent-500)]" style={{ width: `${percent}%` }} />
                                </div>
                                <p className="mt-1.5 text-xs text-[var(--vora-text-muted)]">Downloading, {percent}% of {formatBytes(pack.sizeBytes)}. You can leave this page.</p>
                            </div>
                        )}
                        {pack.error && percent == null && <p role="status" className="mt-3 break-words text-sm text-[var(--vora-danger-text)]">{pack.error}</p>}
                        {!pack.isReady && (
                            <details className="mt-4 text-sm text-[var(--vora-text-secondary)]">
                                <summary className="cursor-pointer">Install by hand, for a server without internet</summary>
                                <p className="mt-2">Download these files on another computer and put them in <code className="break-all">{pack.folder}</code> under the names shown here.</p>
                                <ul className="m-0 mt-2 list-none space-y-2 p-0">
                                    {pack.files.map(file => (
                                        <li key={file.fileName} className="break-all text-xs">
                                            <a href={file.address} target="_blank" rel="noreferrer" className="text-[var(--vora-accent-text)] hover:underline">{file.fileName}</a>
                                            <span className="block text-[var(--vora-text-muted)]">SHA-256 {file.sha256}</span>
                                        </li>
                                    ))}
                                </ul>
                            </details>
                        )}
                    </section>
                );
            })}
        </>
    );
}
