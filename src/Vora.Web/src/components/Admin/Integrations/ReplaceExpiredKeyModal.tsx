import { useState } from 'react';
import { integrationsService, type ApiKey, type CreatedApiKey } from '../../../api/Integrations/integrationsService';
import { FieldLabel, Hint } from '../../../pages/Admin/SetupGuide/SetupParts';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../../Common/Modal';
import { webhookErrorMessage } from '../ExternalConnections/connectionForm';
import { FOCUS_FILL, FOCUS_FILL_PRIMARY } from '../ExternalConnections/libraryUpdates';
import { fromDateInput, todayInput } from './integrations';

interface ReplaceExpiredKeyModalProps {
    apiKey: ApiKey;
    now: number;
    serverId?: string;
    onReplaced: (replaced: CreatedApiKey) => void;
    onClose: () => void;
}

export default function ReplaceExpiredKeyModal({ apiKey, now, serverId, onReplaced, onClose }: ReplaceExpiredKeyModalProps) {
    const [expiryDate, setExpiryDate] = useState('');
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const expiresAt = fromDateInput(expiryDate);
    const valid = expiresAt !== null && new Date(expiresAt).getTime() > now;

    const submit = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!valid || saving || expiresAt === null) return;
        setSaving(true);
        setError(null);
        try {
            onReplaced(await integrationsService.replaceApiKey(apiKey.id, serverId, expiresAt));
        } catch (err) {
            setError(webhookErrorMessage(err, 'The API key could not be replaced.'));
            setSaving(false);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="lg" surface="light" cardClassName="flex flex-col max-h-[90vh] max-md:max-h-[calc(100dvh-2rem)]">
            <ModalHeader
                title="Replace this expired key?"
                subtitle={`${apiKey.name} · ${apiKey.prefix}…`}
                onClose={onClose}
                surface="light"
                closeClassName={`rounded-md px-2 ${FOCUS_FILL}`}
            />
            <form onSubmit={submit} className="flex min-h-0 flex-1 flex-col">
                <ModalBody className="min-h-0 space-y-4 max-md:p-4">
                    <p className="text-sm text-[var(--vora-text-secondary)]">
                        {apiKey.name} gets a new key with the same settings and the expiry you pick here. The old key ({apiKey.prefix}…) never works again, so whatever used it must be given the new one.
                    </p>
                    <div>
                        <FieldLabel htmlFor="replace-key-expiry">New expiry <span aria-hidden="true">*</span></FieldLabel>
                        <input
                            id="replace-key-expiry"
                            type="date"
                            value={expiryDate}
                            min={todayInput(now)}
                            onChange={e => setExpiryDate(e.target.value)}
                            aria-required="true"
                            className="vora-input w-auto max-md:w-full"
                        />
                        <Hint>The new key stops working at the end of this day. Edit the key afterwards to change it.</Hint>
                    </div>
                    {error && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{error}</p>}
                </ModalBody>
                <ModalFooter className="flex flex-wrap items-center justify-end gap-2 max-md:p-4">
                    <button type="button" onClick={onClose} className={`vora-button-secondary cursor-pointer ${FOCUS_FILL}`}>Cancel</button>
                    <button type="submit" disabled={!valid || saving} className={`vora-button-primary cursor-pointer disabled:opacity-50 ${FOCUS_FILL_PRIMARY}`}>
                        {saving ? 'Replacing…' : 'Replace key'}
                    </button>
                </ModalFooter>
            </form>
        </Modal>
    );
}
