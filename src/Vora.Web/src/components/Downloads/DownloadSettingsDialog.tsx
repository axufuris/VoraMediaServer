import { useId } from 'react';
import { useDialog } from '../../dialogs';
import { removeEveryDownload, setDownloadLimit, setRemovesWhenFinished } from '../../offline/downloadManager';
import Button from '../Client/Primitives/Button';
import { SelectField } from '../Client/Primitives/Field';
import Switch from '../Client/Primitives/Switch';
import { Modal, ModalBody, ModalHeader } from '../Common/Modal';
import { downloadSize, LIMIT_CHOICES } from './downloadLabels';
import { useDownloads } from './useDownloads';

const NO_LIMIT = 'none';

export default function DownloadSettingsDialog({ onClose }: { onClose: () => void }) {
    const dialog = useDialog();
    const id = useId();
    const { space, removesWhenFinished, titles, queue } = useDownloads();
    const limit = space?.limitBytes ?? null;
    const choices = limit !== null && !LIMIT_CHOICES.includes(limit) ? [...LIMIT_CHOICES, limit].sort((a, b) => a - b) : LIMIT_CHOICES;
    const count = titles.length + queue.length;

    const removeAll = async () => {
        const confirmed = await dialog.confirm({
            title: count === 1 ? 'Remove the one download?' : `Remove all ${count} downloads?`,
            message: `This frees ${downloadSize(space?.usedBytes ?? 0)}.`,
            confirmText: 'Remove',
            tone: 'danger',
        });
        if (confirmed) await removeEveryDownload();
    };

    return (
        <Modal isOpen onClose={onClose} size="md" label="Download settings">
            <ModalHeader title="Download settings" onClose={onClose} />
            <ModalBody className="space-y-6">
                <div className="flex items-center justify-between gap-6">
                    <label htmlFor={`${id}-space`} className="font-medium">Space for Vora</label>
                    <div className="w-40 shrink-0">
                        <SelectField id={`${id}-space`} value={limit === null ? NO_LIMIT : String(limit)} onChange={event => { void setDownloadLimit(event.target.value === NO_LIMIT ? null : Number(event.target.value)); }}>
                            {choices.map(bytes => <option key={bytes} value={bytes}>{downloadSize(bytes)}</option>)}
                            <option value={NO_LIMIT}>No limit</option>
                        </SelectField>
                    </div>
                </div>
                <div className="flex items-center justify-between gap-6">
                    <div>
                        <p id={`${id}-finished`} className="m-0 font-medium">Remove when finished</p>
                        <p className="m-0 mt-1 text-sm text-[var(--vora-text-muted)]">Once you have watched, read or listened to a title to the end.</p>
                    </div>
                    <Switch aria-labelledby={`${id}-finished`} checked={removesWhenFinished} onChange={checked => { void setRemovesWhenFinished(checked); }} />
                </div>
                <Button type="button" variant="danger" disabled={count === 0} onClick={() => { void removeAll(); }}>Remove all downloads</Button>
            </ModalBody>
        </Modal>
    );
}
