import { useState } from 'react';
import {
    integrationsService,
    type CreatedOutgoingWebhook,
    type OutgoingWebhook,
    type OutgoingWebhookEvent,
    type OutgoingWebhookFormat,
    type SaveOutgoingWebhook
} from '../../../api/Integrations/integrationsService';
import { useDialog, type ConfirmOptions } from '../../../dialogs';
import { FieldLabel, Hint } from '../../../pages/Admin/SetupGuide/SetupParts';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../../Common/Modal';
import ConnectionSwitch from '../ExternalConnections/ConnectionSwitch';
import { webhookErrorMessage } from '../ExternalConnections/connectionForm';
import { FOCUS_FILL, FOCUS_FILL_PRIMARY } from '../ExternalConnections/libraryUpdates';
import OptionRow from './OptionRow';
import { groupEvents, isWebAddress } from './integrations';

interface OutgoingWebhookModalProps {
    webhook: OutgoingWebhook | null;
    events: OutgoingWebhookEvent[];
    serverId?: string;
    onCreated: (created: CreatedOutgoingWebhook) => void;
    onSaved: () => void;
    onSecret: (secret: string) => void;
    covered: boolean;
    onClose: () => void;
}

const CARD = 'flex flex-col max-h-[90vh] max-md:max-h-[calc(100dvh-2rem)]';
const SMALL_BUTTON = `vora-button-secondary cursor-pointer text-xs disabled:opacity-50 ${FOCUS_FILL}`;

const FORMAT_HINTS: Record<OutgoingWebhookFormat, string> = {
    Json: 'Vora posts the event as JSON, signed with the webhook secret. For Home Assistant, n8n, Node-RED or your own script.',
    Discord: 'Vora posts a Discord message. Paste the address of a Discord channel webhook; the secret is not used.'
};

export default function OutgoingWebhookModal({ webhook, events, serverId, onCreated, onSaved, onSecret, covered, onClose }: OutgoingWebhookModalProps) {
    const dialog = useDialog();
    const editing = webhook !== null;
    const [name, setName] = useState(webhook?.name ?? '');
    const [url, setUrl] = useState(webhook?.url ?? '');
    const [format, setFormat] = useState<OutgoingWebhookFormat>(webhook?.format ?? 'Json');
    const [picked, setPicked] = useState<string[]>(webhook?.events ?? []);
    const [isEnabled, setIsEnabled] = useState(webhook?.isEnabled ?? true);
    const [saving, setSaving] = useState(false);
    const [deleting, setDeleting] = useState(false);
    const [regenerating, setRegenerating] = useState(false);
    const [asking, setAsking] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const groups = groupEvents(events);
    const urlOk = isWebAddress(url);
    const valid = name.trim().length > 0 && urlOk && picked.length > 0;
    const busy = saving || deleting || regenerating;

    const ask = async (options: ConfirmOptions) => {
        setAsking(true);
        try {
            return await dialog.confirm(options);
        } finally {
            setAsking(false);
        }
    };

    const inEventOrder = (ids: Set<string>) => events.filter(event => ids.has(event.id)).map(event => event.id);

    const toggleEvent = (id: string, on: boolean) => setPicked(current => {
        const next = new Set(current);
        if (on) next.add(id);
        else next.delete(id);
        return inEventOrder(next);
    });

    const toggleGroup = (members: OutgoingWebhookEvent[], on: boolean) => setPicked(current => {
        const next = new Set(current);
        for (const event of members) {
            if (on) next.add(event.id);
            else next.delete(event.id);
        }
        return inEventOrder(next);
    });

    const submit = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!valid || busy) return;
        setSaving(true);
        setError(null);
        const body: SaveOutgoingWebhook = { name: name.trim(), url: url.trim(), format, events: picked, isEnabled };
        try {
            if (webhook) {
                await integrationsService.updateWebhook(webhook.id, body, serverId);
                onSaved();
            } else {
                onCreated(await integrationsService.createWebhook(body, serverId));
            }
        } catch (err) {
            setError(webhookErrorMessage(err, 'The webhook could not be saved.'));
            setSaving(false);
        }
    };

    const remove = async () => {
        if (!webhook) return;
        const confirmed = await ask({
            title: 'Delete this webhook?',
            message: `${webhook.name} is removed and Vora stops sending it events.`,
            confirmText: 'Delete webhook',
            cancelText: 'Cancel',
            tone: 'danger'
        });
        if (!confirmed) return;
        setDeleting(true);
        setError(null);
        try {
            await integrationsService.deleteWebhook(webhook.id, serverId);
            onSaved();
        } catch (err) {
            setError(webhookErrorMessage(err, 'The webhook could not be deleted.'));
            setDeleting(false);
        }
    };

    const regenerate = async () => {
        if (!webhook) return;
        const confirmed = await ask({
            title: 'Make a new secret?',
            message: 'The current signing secret stops working at once. Whatever checks the signature must be given the new one.',
            confirmText: 'New secret',
            cancelText: 'Cancel',
            tone: 'danger'
        });
        if (!confirmed) return;
        setRegenerating(true);
        setError(null);
        try {
            const generated = await integrationsService.regenerateWebhookSecret(webhook.id, serverId);
            onSecret(generated.secret);
        } catch (err) {
            setError(webhookErrorMessage(err, 'A new secret could not be made.'));
        } finally {
            setRegenerating(false);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="3xl" surface="light" cardClassName={CARD} closeOnEscape={!asking && !covered}>
            <ModalHeader
                title={editing ? 'Edit outgoing webhook' : 'Add outgoing webhook'}
                subtitle={editing ? webhook.name : undefined}
                onClose={onClose}
                surface="light"
                closeClassName={`rounded-md px-2 ${FOCUS_FILL}`}
            />
            <form onSubmit={submit} className="flex min-h-0 flex-1 flex-col">
                <ModalBody className="min-h-0 space-y-5 max-md:p-4">
                    <div>
                        <FieldLabel htmlFor="outgoing-name">Name <span aria-hidden="true">*</span></FieldLabel>
                        <input id="outgoing-name" type="text" value={name} onChange={e => setName(e.target.value)} aria-required="true" placeholder="Discord #media" className="vora-input w-full" />
                    </div>

                    <div>
                        <FieldLabel htmlFor="outgoing-url">Address <span aria-hidden="true">*</span></FieldLabel>
                        <input
                            id="outgoing-url"
                            type="url"
                            value={url}
                            onChange={e => setUrl(e.target.value)}
                            aria-required="true"
                            aria-invalid={url.trim().length > 0 && !urlOk}
                            spellCheck={false}
                            placeholder="https://example.com/hooks/vora"
                            className="vora-input w-full font-mono text-xs"
                        />
                        {url.trim().length > 0 && !urlOk && <Hint>Enter a full http:// or https:// address.</Hint>}
                    </div>

                    <div>
                        <FieldLabel htmlFor="outgoing-format">Format</FieldLabel>
                        <select id="outgoing-format" value={format} onChange={e => setFormat(e.target.value === 'Discord' ? 'Discord' : 'Json')} className="vora-input w-full cursor-pointer">
                            <option value="Json">JSON (signed)</option>
                            <option value="Discord">Discord message</option>
                        </select>
                        <Hint>{FORMAT_HINTS[format]}</Hint>
                    </div>

                    <ConnectionSwitch id="outgoing-enabled" label="On" description="When this is off, Vora sends this webhook nothing." checked={isEnabled} onChange={setIsEnabled} />

                    <div className="space-y-4">
                        <div className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">Events <span aria-hidden="true">*</span></div>
                        {groups.map(group => {
                            const all = group.events.every(event => picked.includes(event.id));
                            return (
                                <fieldset key={group.group} aria-label={group.group} className="space-y-2">
                                    <div className="flex items-center justify-between gap-3">
                                        <span className="text-sm font-semibold text-[var(--vora-text-primary)]">{group.group}</span>
                                        <button
                                            type="button"
                                            onClick={() => toggleGroup(group.events, !all)}
                                            aria-label={`${all ? 'Clear' : 'Select all'} ${group.group}`}
                                            className={SMALL_BUTTON}
                                        >
                                            {all ? 'Clear' : 'Select all'}
                                        </button>
                                    </div>
                                    <div className="grid grid-cols-2 gap-2 max-md:grid-cols-1">
                                        {group.events.map(event => (
                                            <OptionRow
                                                key={event.id}
                                                id={`outgoing-event-${event.id}`}
                                                type="checkbox"
                                                checked={picked.includes(event.id)}
                                                onChange={on => toggleEvent(event.id, on)}
                                                label={event.name}
                                                description={event.description}
                                            />
                                        ))}
                                    </div>
                                </fieldset>
                            );
                        })}
                    </div>

                    {editing && format === 'Json' && (
                        <div className="flex flex-wrap items-center justify-between gap-3 rounded-[var(--vora-radius-md)] border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-3">
                            <div className="min-w-0 max-md:basis-full">
                                <div className="text-sm font-semibold text-[var(--vora-text-primary)]">Signing secret</div>
                                <div className="text-xs text-[var(--vora-text-muted)]">Shown once when it is made. A new one replaces it at once.</div>
                            </div>
                            <button type="button" onClick={regenerate} disabled={busy} className={SMALL_BUTTON}>
                                {regenerating ? 'Making…' : 'New secret'}
                            </button>
                        </div>
                    )}

                    {error && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{error}</p>}
                </ModalBody>
                <ModalFooter className="flex flex-wrap items-center justify-between gap-3 max-md:p-4">
                    {editing ? (
                        <button type="button" onClick={remove} disabled={busy} className={`vora-button-secondary cursor-pointer text-[var(--vora-danger-text)] disabled:opacity-50 ${FOCUS_FILL}`}>
                            {deleting ? 'Deleting…' : 'Delete webhook'}
                        </button>
                    ) : <span />}
                    <div className="flex items-center gap-2">
                        <button type="button" onClick={onClose} className={`vora-button-secondary cursor-pointer ${FOCUS_FILL}`}>Cancel</button>
                        <button type="submit" disabled={!valid || busy} className={`vora-button-primary cursor-pointer disabled:opacity-50 ${FOCUS_FILL_PRIMARY}`}>
                            {saving ? 'Saving…' : 'Save'}
                        </button>
                    </div>
                </ModalFooter>
            </form>
        </Modal>
    );
}
