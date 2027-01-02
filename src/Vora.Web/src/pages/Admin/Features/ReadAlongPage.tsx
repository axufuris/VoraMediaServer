import { useCallback, useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { logPath } from '../../../components/Admin/logLinks';
import { readAlongService, type ReadAlongOverview, type ReadAlongProblem, type SpeechModel } from '../../../api/Books/readAlongService';
import ModelPackCards from '../../../components/Admin/Features/ModelPackCards';
import HealthBadge from '../../../components/Admin/Primitives/HealthBadge';
import VoiceChoicesCard from '../../../components/Voices/VoiceChoicesCard';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import StatCard from '../../../components/Admin/Primitives/StatCard';
import { coverageWarning } from '../../../components/Books/readAlongText';
import Button from '../../../components/Client/Primitives/Button';
import { SelectField } from '../../../components/Client/Primitives/Field';
import Switch from '../../../components/Client/Primitives/Switch';
import { useDialog } from '../../../dialogs';
import { errorDetail } from '../../../utils/apiError';
import { formatBytes } from '../../../utils/formatBytes';

const REFRESH_MS = 15_000;

const MODEL_TEXT: Record<string, { label: string; detail: string }> = {
    base: { label: 'Standard', detail: 'Right for nearly every book, and the fastest.' },
    small: { label: 'Careful', detail: 'For strong accents or noisy recordings. About three times slower.' },
    'large-v3-turbo': { label: 'Best', detail: 'For languages the others get wrong. Many times slower without a fast processor.' },
};

const modelLabel = (id: string): string => MODEL_TEXT[id]?.label ?? id;

export default function ReadAlongPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const dialog = useDialog();
    const [overview, setOverview] = useState<ReadAlongOverview | null>(null);
    const [failure, setFailure] = useState<string | null>(null);
    const [saving, setSaving] = useState(false);
    const [readyPacks, setReadyPacks] = useState('');

    const load = useCallback(async () => {
        try {
            setOverview(await readAlongService.getOverview(serverId));
            setFailure(null);
        } catch (error) {
            setFailure(errorDetail(error, "Couldn't load the read-along settings"));
        }
    }, [serverId]);

    useEffect(() => {
        const first = setTimeout(() => { void load(); });
        const timer = setInterval(() => { void load(); }, REFRESH_MS);
        return () => { clearTimeout(first); clearInterval(timer); };
    }, [load]);

    const run = async (action: () => Promise<void>, problem: string) => {
        setSaving(true);
        try {
            await action();
        } catch (error) {
            await dialog.alert({ title: problem, message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
        } finally {
            setSaving(false);
        }
    };

    const save = (isOn: boolean, model: string) => run(async () => setOverview(await readAlongService.saveSettings(isOn, model, serverId)), "Couldn't save the read-along settings");
    const retry = () => run(async () => { await readAlongService.retryFailed(serverId); await load(); }, "Couldn't try the books again");
    const retryOne = (problem: ReadAlongProblem) => run(async () => { await readAlongService.make(problem.ebookId, problem.audiobookId, serverId); await load(); }, "Couldn't start read-along");

    const removeModel = async (model: SpeechModel) => {
        const sure = await dialog.confirm({
            title: 'Remove this speech model?',
            message: `This frees ${formatBytes(model.sizeBytes)}. Books that are ready keep their read-along. The model is downloaded again when a book needs it.`,
            confirmText: 'Remove',
            tone: 'danger',
        });
        if (sure) await run(async () => { await readAlongService.removeModel(model.id, serverId); await load(); }, "Couldn't remove the model");
    };

    return (
        <div data-vora-page="">
            <PageHeader title="Read-Along" description="Follow the words in an e-book while its audiobook plays, and switch between reading and listening without losing your place. Comics, and e-books without an audiobook, can be read aloud too." />
            <div className="space-y-6 px-8 pb-10 pt-6 max-md:px-4">
                {failure && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{failure}</p>}
                {overview && (
                    <>
                        <section className="vora-card p-5">
                            <div className="flex items-start justify-between gap-6">
                                <div className="min-w-0 flex-1">
                                    <h2 className="mb-0.5 text-base font-semibold text-[var(--vora-text-primary)]">Make read-along for books in both formats</h2>
                                    <p className="text-sm text-[var(--vora-text-secondary)]">
                                        Vora listens to each audiobook that has an e-book and works out when every sentence is spoken. It happens once per book, on this server or on one of your workers, in the background, and waits while someone is watching. It keeps the processor busy, and a long audiobook can take hours. Nothing leaves your own machines.
                                    </p>
                                    {!overview.canListen && (
                                        <p role="status" className="mt-2 text-sm text-[var(--vora-warning-text)]">This server can&apos;t listen to audiobooks, because whisper.cpp isn&apos;t installed. It comes with the Docker image.</p>
                                    )}
                                </div>
                                <Switch checked={overview.isOn} disabled={saving} onChange={() => { void save(!overview.isOn, overview.model); }} aria-label="Make read-along for books in both formats" />
                            </div>
                        </section>

                        <div className="grid grid-cols-2 gap-4 md:grid-cols-4">
                            <StatCard label="Books in both formats" value={overview.books} />
                            <StatCard label="Ready" value={overview.ready} />
                            <StatCard label="Waiting" value={overview.waiting} />
                            <StatCard label="Failed" value={overview.failed} />
                        </div>

                        <section className="vora-card p-5">
                            <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">Speech model</h2>
                            <p className="mt-1 text-sm text-[var(--vora-text-secondary)]">What the server listens with. It is downloaded from Hugging Face the first time a book needs it. Changing it affects books that are made from now on.</p>
                            <div className="mt-4 max-w-md">
                                <SelectField aria-label="Speech model" value={overview.model} disabled={saving} onChange={event => { void save(overview.isOn, event.target.value); }}>
                                    {overview.models.map(model => <option key={model.id} value={model.id}>{modelLabel(model.id)} ({formatBytes(model.sizeBytes)})</option>)}
                                </SelectField>
                                <p className="mt-1.5 text-xs text-[var(--vora-text-muted)]">{MODEL_TEXT[overview.model]?.detail}</p>
                            </div>
                            <ul className="m-0 mt-4 list-none space-y-2 p-0">
                                {overview.models.filter(model => model.isDownloaded).map(model => (
                                    <li key={model.id} className="flex flex-wrap items-center gap-3 text-sm text-[var(--vora-text-primary)]">
                                        {modelLabel(model.id)}
                                        <HealthBadge tone="ok">Downloaded, {formatBytes(model.sizeBytes)}</HealthBadge>
                                        <Button type="button" size="xs" disabled={saving} aria-label={`Remove the ${modelLabel(model.id)} model`} onClick={() => { void removeModel(model); }}>Remove</Button>
                                    </li>
                                ))}
                            </ul>
                            <details className="mt-4 text-sm text-[var(--vora-text-secondary)]">
                                <summary className="cursor-pointer">Install by hand, for a server without internet</summary>
                                <p className="mt-2">Download the file on another computer and put it in <code className="break-all">{overview.modelsFolder}</code> under the same name.</p>
                                <ul className="m-0 mt-2 list-none space-y-2 p-0">
                                    {overview.models.map(model => (
                                        <li key={model.id} className="break-all text-xs">
                                            <a href={model.address} target="_blank" rel="noreferrer" className="text-[var(--vora-accent-text)] hover:underline">{model.fileName}</a>
                                            <span className="block text-[var(--vora-text-muted)]">SHA-256 {model.sha256}</span>
                                        </li>
                                    ))}
                                </ul>
                            </details>
                        </section>

                        <ModelPackCards serverId={serverId} onReady={setReadyPacks} />

                        <VoiceChoicesCard key={readyPacks} owner="defaults" serverId={serverId} description="What everyone hears who hasn't picked a voice of their own. A change here reaches them straight away." />

                        {overview.problems.length > 0 && (
                            <section className="vora-card p-5">
                                <div className="flex flex-wrap items-center justify-between gap-3">
                                    <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">Books to look at</h2>
                                    {overview.isOn && overview.failed > 0 && <Button type="button" size="sm" disabled={saving} onClick={() => { void retry(); }}>Try all failed books again</Button>}
                                </div>
                                <ul className="m-0 mt-3 list-none divide-y divide-[var(--vora-border-subtle)] p-0">
                                    {overview.problems.map(problem => (
                                        <li key={`${problem.ebookId}/${problem.audiobookId}`} className="flex flex-wrap items-center justify-between gap-3 py-3 text-sm">
                                            <span className="min-w-0">
                                                <Link to={`${serverId ? `/server/${serverId}` : ''}/book/${problem.ebookId}`} className="font-medium text-[var(--vora-text-primary)] hover:underline">{problem.title}</Link>
                                                {problem.narrators && <span className="text-[var(--vora-text-muted)]"> · Narrated by {problem.narrators}</span>}
                                                <span className="block text-[var(--vora-text-secondary)]">
                                                    {problem.error ?? (problem.status === 'NoMatch' ? "The audiobook's words don't match the e-book, so read-along isn't offered." : coverageWarning(problem.coverage))}
                                                </span>
                                            </span>
                                            <span className="flex flex-wrap items-center gap-3">
                                            {problem.status === 'Failed' && <Link to={logPath({ itemId: problem.ebookId, item: problem.title }, serverId)} aria-label={`View log of ${problem.title}`} className="text-xs font-semibold text-[var(--vora-text-secondary)] hover:underline">View log</Link>}
                                            {overview.isOn && problem.status !== 'Ready' && (
                                                <Button type="button" size="xs" disabled={saving} aria-label={`Try ${problem.title} again`} onClick={() => { void retryOne(problem); }}>Try again</Button>
                                            )}
                                            </span>
                                        </li>
                                    ))}
                                </ul>
                            </section>
                        )}
                    </>
                )}
            </div>
        </div>
    );
}
