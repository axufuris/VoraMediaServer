import { useEffect, useId, useState } from 'react';
import { getResponseStatus, isOutsideHours } from '../../api/client';
import type { DownloadQuality } from '../../api/Downloads/downloadService';
import { findDownload, isQueued, keepShow, startDownloads, type PreparedTarget } from '../../offline/downloadManager';
import { resolveReason } from '../../utils/apiError';
import Button from '../Client/Primitives/Button';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../Common/Modal';
import { askChoices, canBeSaved, prepareIn, qualityOptions, usualQuality } from './downloadChoices';
import { downloadSize, freeLine, leftOutLine, sizeLine } from './downloadLabels';
import DownloadSettingsDialog from './DownloadSettingsDialog';
import type { DownloadRequest } from './startDownload';
import { useDownloads } from './useDownloads';

interface StartDownloadDialogProps {
    request: DownloadRequest;
    onStarted: () => void;
    onClose: () => void;
}

interface Answer {
    chosen: PreparedTarget[];
    leftOut: number;
}

const FAILED = "Your server couldn't prepare this download. Try again in a moment.";

async function ask(request: DownloadRequest): Promise<Answer | string> {
    const targets = await request.load();
    const isKept = request.keeps !== undefined;
    const wanted = targets.filter(({ id }) => !findDownload(id) && !isQueued(id));
    if (wanted.length === 0 && isKept) return { chosen: [], leftOut: 0 };
    if (wanted.length === 0) return targets.length > 0 ? 'Everything in it is already downloaded or on its way.' : 'There is nothing in it to download.';
    const answers = await askChoices(wanted);
    const chosen = answers.filter(canBeSaved);
    if (chosen.length > 0 || isKept) return { chosen, leftOut: wanted.length - chosen.length };
    const [first] = answers;
    return first?.prepared.status === 'NotFound' ? 'This title is no longer on your server.' : first?.prepared.problem ?? FAILED;
}

export default function StartDownloadDialog({ request, onStarted, onClose }: StartDownloadDialogProps) {
    const { space } = useDownloads();
    const [answer, setAnswer] = useState<Answer | null>(null);
    const [problem, setProblem] = useState<string | null>(null);
    const [picked, setPicked] = useState<DownloadQuality | null>(null);
    const radioName = useId();
    const [isStarting, setIsStarting] = useState(false);
    const [changesSpace, setChangesSpace] = useState(false);

    useEffect(() => {
        let current = true;
        ask(request)
            .then(found => {
                if (!current) return;
                if (typeof found === 'string') setProblem(found);
                else setAnswer(found);
            })
            .catch(error => {
                console.error('Failed to prepare a download', error);
                if (current) setProblem(isOutsideHours(error) ? "This profile can't use Vora right now." : getResponseStatus(error) === 403 ? 'This profile may not keep titles on a device.' : resolveReason(error) ?? FAILED);
            });
        return () => { current = false; };
    }, [request]);

    if (changesSpace) return <DownloadSettingsDialog onClose={() => setChangesSpace(false)} />;

    const { keeps, title } = request;
    const options = qualityOptions(answer?.chosen ?? []);
    const quality = picked ?? usualQuality(options);
    const bytes = options.find(option => option.quality === quality)?.bytes ?? answer?.chosen.reduce((sum, { prepared }) => sum + (prepared.totalBytes ?? 0), 0) ?? 0;
    const heading = keeps ? `Keep the next 3 episodes of ${title}` : `Download ${title}`;
    const missing = bytes > 0 && space && space.limitBytes !== null ? space.usedBytes + bytes - space.limitBytes : 0;

    const start = async () => {
        if (!answer) return;
        setIsStarting(true);
        try {
            const ready = (await prepareIn(answer.chosen, quality)).map(({ target, prepared }) => ({ target: { ...target, ...(keeps ? { quality } : {}) }, prepared }));
            const refused = ready.find(({ prepared }) => prepared.status === 'NotPossible')?.prepared.problem;
            if (ready.length > 0 && !ready.some(({ prepared }) => prepared.status === 'Ready' || prepared.status === 'Preparing')) {
                setProblem(refused ?? FAILED);
                return;
            }
            if (keeps) await keepShow(keeps, quality);
            await startDownloads(ready);
            onStarted();
            onClose();
        } catch (error) {
            console.error('Failed to start a download', error);
            setProblem(FAILED);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="sm" label={heading}>
            <ModalHeader title={heading} onClose={onClose} />
            <ModalBody>
                {keeps && <p className="m-0 mb-3 text-sm text-[var(--vora-text-secondary)]">Vora downloads the next ones as you watch and removes the ones you have finished.</p>}
                <p role="status" className="m-0 text-sm text-[var(--vora-text-secondary)]">
                    {problem ?? (!answer ? 'Asking your server…' : options.length > 0 ? freeLine(answer.chosen, space) : answer.chosen.length > 0 ? sizeLine(answer.chosen, space) : 'Nothing to download right now.')}
                </p>
                {!problem && options.length > 0 && (
                    <div role="radiogroup" aria-label="Quality" className="mt-3 space-y-1">
                        {options.map(option => (
                            <label key={option.quality} className="vora-row-interactive flex cursor-pointer items-center gap-3 rounded-md p-2 text-sm text-[var(--vora-text-primary)]">
                                <input type="radio" name={radioName} checked={option.quality === quality} disabled={isStarting} onChange={() => setPicked(option.quality)} className="h-4 w-4 accent-[var(--vora-accent-500)]" />
                                <span className="flex flex-col">
                                    <span className="tabular-nums">{option.label}</span>
                                    {option.mayNotPlay && <span className="text-xs opacity-75">May not play on this device</span>}
                                </span>
                            </label>
                        ))}
                    </div>
                )}
                {!problem && answer && answer.leftOut > 0 && <p className="m-0 mt-3 text-sm text-[var(--vora-text-secondary)]">{leftOutLine(answer.leftOut)}</p>}
                {!problem && missing > 0 && <p className="m-0 mt-3 text-sm text-[var(--vora-warning-500)]">This needs {downloadSize(missing)} more than you set aside for Vora.</p>}
            </ModalBody>
            <ModalFooter className="flex justify-end gap-3">
                <Button type="button" onClick={onClose}>{problem ? 'Close' : 'Cancel'}</Button>
                {!problem && (missing > 0
                    ? <Button type="button" variant="primary" onClick={() => setChangesSpace(true)}>Change space</Button>
                    : <Button type="button" variant="primary" disabled={!answer || isStarting} onClick={() => { void start(); }}>{keeps ? 'Keep' : 'Download'}</Button>)}
            </ModalFooter>
        </Modal>
    );
}
