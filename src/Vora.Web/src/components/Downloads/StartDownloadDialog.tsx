import { useEffect, useState } from 'react';
import { getResponseStatus } from '../../api/client';
import { findDownload, isQueued, prepareDownloads, startDownloads, type PreparedTarget } from '../../offline/downloadManager';
import { resolveReason } from '../../utils/apiError';
import Button from '../Client/Primitives/Button';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../Common/Modal';
import { downloadSize, leftOutLine, sizeLine } from './downloadLabels';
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
    const wanted = targets.filter(({ id }) => !findDownload(id) && !isQueued(id));
    if (wanted.length === 0) return targets.length > 0 ? 'Everything in it is already downloaded or on its way.' : 'There is nothing in it to download.';
    const answers = await prepareDownloads(wanted);
    const chosen = answers.filter(({ prepared }) => prepared.status === 'Ready' || prepared.status === 'Preparing');
    if (chosen.length > 0) return { chosen, leftOut: wanted.length - chosen.length };
    const [first] = answers;
    return first?.prepared.status === 'NotFound' ? 'This title is no longer on your server.' : first?.prepared.problem ?? FAILED;
}

export default function StartDownloadDialog({ request, onStarted, onClose }: StartDownloadDialogProps) {
    const { space } = useDownloads();
    const [answer, setAnswer] = useState<Answer | null>(null);
    const [problem, setProblem] = useState<string | null>(null);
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
                if (current) setProblem(getResponseStatus(error) === 403 ? 'This profile may not keep titles on a device.' : resolveReason(error) ?? FAILED);
            });
        return () => { current = false; };
    }, [request]);

    if (changesSpace) return <DownloadSettingsDialog onClose={() => setChangesSpace(false)} />;

    const bytes = answer?.chosen.reduce((sum, { prepared }) => sum + (prepared.totalBytes ?? 0), 0) ?? 0;
    const missing = bytes > 0 && space && space.limitBytes !== null ? space.usedBytes + bytes - space.limitBytes : 0;

    const start = async () => {
        if (!answer) return;
        setIsStarting(true);
        try {
            await startDownloads(answer.chosen);
            onStarted();
            onClose();
        } catch (error) {
            console.error('Failed to start a download', error);
            setProblem(FAILED);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="sm" label={`Download ${request.title}`}>
            <ModalHeader title={`Download ${request.title}`} onClose={onClose} />
            <ModalBody>
                <p role="status" className="m-0 text-sm text-[var(--vora-text-secondary)]">
                    {problem ?? (answer ? sizeLine(answer.chosen, space) : 'Asking your server…')}
                </p>
                {!problem && answer && answer.leftOut > 0 && <p className="m-0 mt-3 text-sm text-[var(--vora-text-secondary)]">{leftOutLine(answer.leftOut)}</p>}
                {!problem && missing > 0 && <p className="m-0 mt-3 text-sm text-[var(--vora-warning-500)]">This needs {downloadSize(missing)} more than you set aside for Vora.</p>}
            </ModalBody>
            <ModalFooter className="flex justify-end gap-3">
                <Button type="button" onClick={onClose}>{problem ? 'Close' : 'Cancel'}</Button>
                {!problem && (missing > 0
                    ? <Button type="button" variant="primary" onClick={() => setChangesSpace(true)}>Change space</Button>
                    : <Button type="button" variant="primary" disabled={!answer || isStarting} onClick={() => { void start(); }}>Download</Button>)}
            </ModalFooter>
        </Modal>
    );
}
