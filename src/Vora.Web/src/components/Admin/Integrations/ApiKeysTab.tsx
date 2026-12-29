import { useCallback, useEffect, useState } from 'react';
import { integrationsService, type ApiKey, type ApiScope, type CreatedApiKey } from '../../../api/Integrations/integrationsService';
import { userService, type UserVM } from '../../../api/Users/userService';
import { useDialog } from '../../../dialogs';
import HealthBadge from '../Primitives/HealthBadge';
import { webhookErrorMessage } from '../ExternalConnections/connectionForm';
import { FOCUS_FILL, FOCUS_FILL_PRIMARY } from '../ExternalConnections/libraryUpdates';
import ApiKeyModal from './ApiKeyModal';
import Pill from './Pill';
import ReplaceExpiredKeyModal from './ReplaceExpiredKeyModal';
import SecretOnceModal from './SecretOnceModal';
import { apiBaseUrl, expiryText, lastUsedText, saveFile } from './integrations';

const MINUTE = 60_000;

type ModalState = { kind: 'add' } | { kind: 'edit'; id: string } | { kind: 'replace-expired'; id: string } | null;

interface ApiKeysTabProps {
    serverId?: string;
}

const DT = 'text-[10px] font-bold uppercase tracking-wider text-[var(--vora-text-muted)]';
const DD = 'mt-1 text-sm text-[var(--vora-text-secondary)]';

export default function ApiKeysTab({ serverId }: ApiKeysTabProps) {
    const dialog = useDialog();
    const [keys, setKeys] = useState<ApiKey[] | null>(null);
    const [scopes, setScopes] = useState<ApiScope[] | null>(null);
    const [users, setUsers] = useState<UserVM[] | null>(null);
    const [modal, setModal] = useState<ModalState>(null);
    const [created, setCreated] = useState<{ result: CreatedApiKey; replaced: boolean } | null>(null);
    const [downloading, setDownloading] = useState(false);
    const [now, setNow] = useState(() => Date.now());

    const reloadKeys = useCallback(() => integrationsService.getApiKeys(serverId)
        .then(list => {
            setKeys(list);
            setNow(Date.now());
        })
        .catch(() => dialog.alert('Failed to load the API keys.')), [serverId, dialog]);

    useEffect(() => {
        let cancelled = false;
        integrationsService.getApiKeys(serverId)
            .then(list => {
                if (cancelled) return;
                setKeys(list);
                setNow(Date.now());
            })
            .catch(() => {
                if (cancelled) return;
                setKeys([]);
                dialog.alert('Failed to load the API keys.');
            });
        integrationsService.getApiScopes(serverId)
            .then(list => { if (!cancelled) setScopes(list); })
            .catch(() => { if (!cancelled) setScopes([]); });
        userService.getAllUsers(serverId)
            .then(list => { if (!cancelled) setUsers(list); })
            .catch(() => { if (!cancelled) setUsers([]); });
        return () => { cancelled = true; };
    }, [serverId, dialog]);

    useEffect(() => {
        const timer = window.setInterval(() => setNow(Date.now()), MINUTE);
        return () => window.clearInterval(timer);
    }, []);

    const scopeName = (id: string) => scopes?.find(scope => scope.id === id)?.name ?? id;
    const isServerWide = (id: string) => scopes?.find(scope => scope.id === id)?.serverWide ?? false;

    const replace = async (key: ApiKey) => {
        if (key.isExpired) {
            setModal({ kind: 'replace-expired', id: key.id });
            return;
        }
        const confirmed = await dialog.confirm({
            title: 'Replace this API key?',
            message: `${key.name} gets a new key with the same settings. The old one (${key.prefix}…) stops working at once, so whatever uses it must be given the new one.`,
            confirmText: 'Replace key',
            cancelText: 'Cancel',
            tone: 'danger'
        });
        if (!confirmed) return;
        try {
            setCreated({ result: await integrationsService.replaceApiKey(key.id, serverId), replaced: true });
            await reloadKeys();
        } catch (err) {
            await dialog.alert(webhookErrorMessage(err, 'The API key could not be replaced.'));
        }
    };

    const remove = async (key: ApiKey) => {
        const confirmed = await dialog.confirm({
            title: 'Delete this API key?',
            message: `${key.name} (${key.prefix}…) stops working at once. Anything that uses it will be refused.`,
            confirmText: 'Delete key',
            cancelText: 'Cancel',
            tone: 'danger'
        });
        if (!confirmed) return;
        try {
            await integrationsService.deleteApiKey(key.id, serverId);
            await reloadKeys();
        } catch (err) {
            await dialog.alert(webhookErrorMessage(err, 'The API key could not be deleted.'));
        }
    };

    const download = async () => {
        setDownloading(true);
        try {
            saveFile(await integrationsService.downloadApiDescription(serverId), 'vora-openapi.json');
        } catch (err) {
            await dialog.alert(webhookErrorMessage(err, 'The API description could not be downloaded.'));
        } finally {
            setDownloading(false);
        }
    };

    const add = () => {
        if (!scopes || scopes.length === 0) {
            dialog.alert('This server has no API scopes to give a key.');
            return;
        }
        setModal({ kind: 'add' });
    };

    const editing = modal?.kind === 'edit' ? keys?.find(key => key.id === modal.id) ?? null : null;
    const replacingExpired = modal?.kind === 'replace-expired' ? keys?.find(key => key.id === modal.id) ?? null : null;
    const closeModal = () => setModal(null);

    return (
        <>
            <div className="space-y-6">
                <p className="max-w-2xl text-sm text-[var(--vora-text-secondary)]">
                    An API key lets a script, Home Assistant or another app use Vora without signing in. Each key acts as one profile and can only do what its scopes allow.
                </p>

                <section aria-labelledby="api-how-title" className="vora-card space-y-2 p-4">
                    <h2 id="api-how-title" className="text-sm font-semibold text-[var(--vora-text-primary)]">How to use a key</h2>
                    <p className="text-sm text-[var(--vora-text-secondary)]">
                        Send it in the <code className="rounded bg-[var(--vora-bg-sunken)] px-1 font-mono text-xs text-[var(--vora-text-primary)]">X-Api-Key</code> header
                        to <code className="break-all rounded bg-[var(--vora-bg-sunken)] px-1 font-mono text-xs text-[var(--vora-text-primary)]">{apiBaseUrl(serverId)}/…</code>
                    </p>
                    <button type="button" onClick={download} disabled={downloading} className={`vora-button-secondary cursor-pointer text-xs disabled:opacity-50 ${FOCUS_FILL}`}>
                        {downloading ? 'Downloading…' : 'Download the API description (OpenAPI)'}
                    </button>
                </section>

                <section aria-labelledby="api-keys-title" className="vora-card overflow-hidden p-0">
                    <header className="flex flex-wrap items-center justify-between gap-3 border-b border-[var(--vora-border-subtle)] px-6 py-4 max-md:px-4">
                        <div className="min-w-0">
                            <h2 id="api-keys-title" className="text-base font-semibold text-[var(--vora-text-primary)]">API keys</h2>
                            <p className="mt-0.5 text-xs text-[var(--vora-text-muted)]">A key's secret is shown once, when it is made.</p>
                        </div>
                        <button type="button" onClick={add} disabled={scopes === null} className={`vora-button-primary cursor-pointer disabled:opacity-50 ${FOCUS_FILL_PRIMARY}`}>
                            Create key
                        </button>
                    </header>

                    {keys === null ? (
                        <div className="p-6"><div className="vora-skeleton h-24" /></div>
                    ) : keys.length === 0 ? (
                        <div className="p-8 text-center text-sm text-[var(--vora-text-muted)]">No API keys yet.</div>
                    ) : (
                        <ul aria-label="API keys" className="divide-y divide-[var(--vora-border-subtle)]">
                            {keys.map(key => (
                                <li key={key.id} aria-label={key.name} className="space-y-3 px-6 py-4 max-md:px-4">
                                    <div className="flex items-start justify-between gap-3 max-md:flex-wrap">
                                        <div className="min-w-0 max-md:basis-full">
                                            <div className="flex flex-wrap items-center gap-2">
                                                <span className="truncate text-sm font-semibold text-[var(--vora-text-primary)]">{key.name}</span>
                                                <code className="font-mono text-xs text-[var(--vora-text-muted)]">{key.prefix}…</code>
                                                {key.isExpired && <HealthBadge tone="error" showDot={false}>Expired</HealthBadge>}
                                                {!key.isEnabled && <HealthBadge tone="warn" showDot={false}>Paused</HealthBadge>}
                                            </div>
                                        </div>
                                        <div className="flex shrink-0 items-center gap-2">
                                            <button type="button" onClick={() => setModal({ kind: 'edit', id: key.id })} aria-label={`Edit ${key.name}`} className={`vora-button-secondary cursor-pointer text-xs ${FOCUS_FILL}`}>
                                                Edit
                                            </button>
                                            <button type="button" onClick={() => replace(key)} aria-label={`Replace ${key.name}`} className={`vora-button-secondary cursor-pointer text-xs ${FOCUS_FILL}`}>
                                                Replace key
                                            </button>
                                            <button type="button" onClick={() => remove(key)} aria-label={`Delete ${key.name}`} className={`vora-button-secondary cursor-pointer text-xs text-[var(--vora-danger-text)] ${FOCUS_FILL}`}>
                                                Delete
                                            </button>
                                        </div>
                                    </div>
                                    <dl className="grid grid-cols-5 gap-4 max-md:grid-cols-1 max-md:gap-3">
                                        <div className="min-w-0">
                                            <dt className={DT}>Acts as</dt>
                                            <dd className={`${DD} truncate`}>{key.profileName} ({key.accountName})</dd>
                                        </div>
                                        <div className="min-w-0">
                                            <dt className={DT}>Scopes</dt>
                                            <dd className="mt-1 flex flex-wrap gap-1">
                                                {key.scopes.length === 0
                                                    ? <span className="text-sm text-[var(--vora-text-muted)]">None</span>
                                                    : key.scopes.map(scope => (
                                                        <Pill key={scope} tone={isServerWide(scope) ? 'warn' : 'neutral'} title={isServerWide(scope) ? 'Every account' : undefined}>{scopeName(scope)}</Pill>
                                                    ))}
                                            </dd>
                                        </div>
                                        <div className="min-w-0">
                                            <dt className={DT}>Networks</dt>
                                            <dd className={`${DD} break-words font-mono text-xs`}>
                                                {key.allowedNetworks.length === 0 ? <span className="font-sans text-sm">Any address</span> : key.allowedNetworks.join(', ')}
                                            </dd>
                                        </div>
                                        <div className="min-w-0">
                                            <dt className={DT}>Last used</dt>
                                            <dd className={DD}>{lastUsedText(key, now)}</dd>
                                        </div>
                                        <div className="min-w-0">
                                            <dt className={DT}>Expiry</dt>
                                            <dd className={`${DD} ${key.isExpired ? 'font-semibold text-[var(--vora-danger-text)]!' : ''}`}>{expiryText(key)}</dd>
                                        </div>
                                    </dl>
                                </li>
                            ))}
                        </ul>
                    )}
                </section>
            </div>

            {modal?.kind === 'add' && scopes && (
                <ApiKeyModal
                    key="add"
                    apiKey={null}
                    scopes={scopes}
                    users={users}
                    now={now}
                    serverId={serverId}
                    onCreated={result => {
                        closeModal();
                        setCreated({ result, replaced: false });
                        reloadKeys();
                    }}
                    onSaved={closeModal}
                    onClose={closeModal}
                />
            )}
            {editing && scopes && (
                <ApiKeyModal
                    key={editing.id}
                    apiKey={editing}
                    scopes={scopes}
                    users={users}
                    now={now}
                    serverId={serverId}
                    onCreated={closeModal}
                    onSaved={() => {
                        closeModal();
                        reloadKeys();
                    }}
                    onClose={closeModal}
                />
            )}
            {replacingExpired && (
                <ReplaceExpiredKeyModal
                    key={replacingExpired.id}
                    apiKey={replacingExpired}
                    now={now}
                    serverId={serverId}
                    onReplaced={result => {
                        closeModal();
                        setCreated({ result, replaced: true });
                        reloadKeys();
                    }}
                    onClose={closeModal}
                />
            )}
            {created && (
                <SecretOnceModal
                    title={created.replaced ? 'API key replaced' : 'API key created'}
                    subtitle={created.result.key.name}
                    label="API key"
                    noun="API key"
                    secret={created.result.secret}
                    onClose={() => setCreated(null)}
                >
                    <p className="text-sm text-[var(--vora-text-secondary)]">
                        {created.replaced
                            ? 'The old key no longer works. Send this one in the X-Api-Key header instead.'
                            : 'Send it in the X-Api-Key header. If it is lost, replace the key to get a new one.'}
                    </p>
                </SecretOnceModal>
            )}
        </>
    );
}
