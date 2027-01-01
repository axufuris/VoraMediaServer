import { useEffect, useState } from 'react';
import type { PreparedDownload } from '../../api/Downloads/downloadService';
import { getResponseStatus } from '../../api/client';
import { prepareDownload, startDownload, type DownloadTarget } from '../../offline/downloadManager';
import { resolveReason } from '../../utils/apiError';
import Button from '../Client/Primitives/Button';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../Common/Modal';
import { downloadSize } from './downloadLabels';
import DownloadSettingsDialog from './DownloadSettingsDialog';
import { useDownloads } from './useDownloads';

interface StartDownloadDialogProps {
    target: DownloadTarget;
    onStarted: () => void;
    onClose: () => void;
}

const FAILED = "Your server couldn't prepare this download. Try again in a moment.";

export default function StartDownloadDialog({ target, onStarted, onClose }: StartDownloadDialogProps) {
    const { space } = useDownloads();
    const [prepared, setPrepared] = useState<PreparedDownload | null>(null);
    const [problem, setProblem] = useState<string | null>(null);
    const [isStarting, setIsStarting] = useState(false);
    const [changesSpace, setChangesSpace] = useState(false);

    useEffect(() => {
        let current = true;
        prepareDownload(target)
            .then(answer => {
                if (!current) return;
                if (answer.status === 'NotPossible') setProblem(answer.problem ?? FAILED);
                else if (answer.status === 'NotFound') setProblem('This title is no longer on your server.');
                else setPrepared(answer);
            })
            .catch(error => {
                console.error('Failed to prepare a download', error);
                if (current) setProblem(getResponseStatus(error) === 403 ? 'This profile may not keep titles on a device.' : resolveReason(error) ?? FAILED);
            });
        return () => { current = false; };
    }, [target]);

    if (changesSpace) return <DownloadSettingsDialog onClose={() => setChangesSpace(false)} />;

    const bytes = prepared?.totalBytes ?? null;
    const missing = bytes !== null && space && space.limitBytes !== null ? space.usedBytes + bytes - space.limitBytes : 0;
    const sizeLine = [
        bytes === null ? 'Size unknown' : `${prepared?.isEstimate ? 'About ' : ''}${downloadSize(bytes)}`,
        ...(space ? [`${downloadSize(space.freeBytes)} free`] : []),
    ].join(' · ');

    const start = async () => {
        if (!prepared) return;
        setIsStarting(true);
        try {
            await startDownload(target, prepared);
            onStarted();
            onClose();
        } catch (error) {
            console.error('Failed to start a download', error);
            setProblem(FAILED);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="sm" label={`Download ${target.title}`}>
            <ModalHeader title={`Download ${target.title}`} onClose={onClose} />
            <ModalBody>
                <p role="status" className="m-0 text-sm text-[var(--vora-text-secondary)]">
                    {problem ?? (prepared ? sizeLine : 'Asking your server…')}
                </p>
                {!problem && missing > 0 && <p className="m-0 mt-3 text-sm text-[var(--vora-warning-500)]">This needs {downloadSize(missing)} more than you set aside for Vora.</p>}
            </ModalBody>
            <ModalFooter className="flex justify-end gap-3">
                <Button type="button" onClick={onClose}>{problem ? 'Close' : 'Cancel'}</Button>
                {!problem && (missing > 0
                    ? <Button type="button" variant="primary" onClick={() => setChangesSpace(true)}>Change space</Button>
                    : <Button type="button" variant="primary" disabled={!prepared || isStarting} onClick={() => { void start(); }}>Download</Button>)}
            </ModalFooter>
        </Modal>
    );
}
