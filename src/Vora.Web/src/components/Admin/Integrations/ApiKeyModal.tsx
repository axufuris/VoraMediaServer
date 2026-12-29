import { useState } from 'react';
import { integrationsService, type ApiKey, type ApiScope, type CreatedApiKey, type SaveApiKey } from '../../../api/Integrations/integrationsService';
import type { UserVM } from '../../../api/Users/userService';
import { FieldLabel, Hint } from '../../../pages/Admin/SetupGuide/SetupParts';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../../Common/Modal';
import ConnectionSwitch from '../ExternalConnections/ConnectionSwitch';
import { webhookErrorMessage } from '../ExternalConnections/connectionForm';
import { FOCUS_FILL, FOCUS_FILL_PRIMARY } from '../ExternalConnections/libraryUpdates';
import OptionRow from './OptionRow';
import Pill from './Pill';
import { NETWORK_PLACEHOLDER, REQUESTS_WRITE_SCOPE, fromDateInput, hasAccessHours, isAdminAccountProfile, isLimitedProfile, parseNetworks, profileChoices, toDateInput, todayInput } from './integrations';

interface ApiKeyModalProps {
    apiKey: ApiKey | null;
    scopes: ApiScope[];
    users: UserVM[] | null;
    now: number;
    serverId?: string;
    onCreated: (created: CreatedApiKey) => void;
    onSaved: () => void;
    onClose: () => void;
}

type Expiry = 'never' | 'date';

const CARD = 'flex flex-col max-h-[90vh] max-md:max-h-[calc(100dvh-2rem)]';

export default function ApiKeyModal({ apiKey, scopes, users, now, serverId, onCreated, onSaved, onClose }: ApiKeyModalProps) {
    const editing = apiKey !== null;
    const [name, setName] = useState(apiKey?.name ?? '');
    const [profileId, setProfileId] = useState(apiKey?.profileId ?? '');
    const [isEnabled, setIsEnabled] = useState(apiKey?.isEnabled ?? true);
    const [picked, setPicked] = useState<string[]>(apiKey?.scopes ?? []);
    const [networks, setNetworks] = useState((apiKey?.allowedNetworks ?? []).join('\n'));
    const [expiry, setExpiry] = useState<Expiry>(apiKey?.expiresAt ? 'date' : 'never');
    const [expiryDate, setExpiryDate] = useState(toDateInput(apiKey?.expiresAt ?? null));
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const accounts = profileChoices(users ?? []);
    const knownProfile = accounts.some(account => account.profiles.some(profile => profile.id === profileId));
    const actsAsAdminAccount = isAdminAccountProfile(users ?? [], profileId);
    const ignoresAccessHours = hasAccessHours(users ?? [], profileId);
    const requestsRevealHidden = picked.includes(REQUESTS_WRITE_SCOPE) && isLimitedProfile(users ?? [], profileId);
    const expiresAt = expiry === 'date' ? fromDateInput(expiryDate) : null;
    const valid = name.trim().length > 0 && profileId.length > 0 && picked.length > 0 && (expiry === 'never' || expiresAt !== null);

    const toggleScope = (id: string, on: boolean) => setPicked(current => on
        ? scopes.filter(scope => scope.id === id || current.includes(scope.id)).map(scope => scope.id)
        : current.filter(scope => scope !== id));

    const submit = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!valid || saving) return;
        setSaving(true);
        setError(null);
        const body: SaveApiKey = {
            name: name.trim(),
            scopes: picked,
            allowedNetworks: parseNetworks(networks),
            profileId,
            isEnabled,
            expiresAt
        };
        try {
            if (apiKey) {
                await integrationsService.updateApiKey(apiKey.id, body, serverId);
                onSaved();
            } else {
                onCreated(await integrationsService.createApiKey(body, serverId));
            }
        } catch (err) {
            setError(webhookErrorMessage(err, 'The API key could not be saved.'));
            setSaving(false);
        }
    };

    return (
        <Modal isOpen onClose={onClose} size="2xl" surface="light" cardClassName={CARD}>
            <ModalHeader
                title={editing ? 'Edit API key' : 'Create API key'}
                subtitle={editing ? `${apiKey.name} · ${apiKey.prefix}…` : undefined}
                onClose={onClose}
                surface="light"
                closeClassName={`rounded-md px-2 ${FOCUS_FILL}`}
            />
            <form onSubmit={submit} className="flex min-h-0 flex-1 flex-col">
                <ModalBody className="min-h-0 space-y-5 max-md:p-4">
                    <div>
                        <FieldLabel htmlFor="api-key-name">Name <span aria-hidden="true">*</span></FieldLabel>
                        <input
                            id="api-key-name"
                            type="text"
                            value={name}
                            onChange={e => setName(e.target.value)}
                            aria-required="true"
                            placeholder="Home Assistant"
                            className="vora-input w-full"
                        />
                    </div>

                    <div>
                        <FieldLabel htmlFor="api-key-profile">Acts as <span aria-hidden="true">*</span></FieldLabel>
                        <select
                            id="api-key-profile"
                            value={profileId}
                            onChange={e => setProfileId(e.target.value)}
                            disabled={users === null}
                            aria-required="true"
                            aria-describedby={[actsAsAdminAccount ? 'api-key-profile-warning' : '', ignoresAccessHours ? 'api-key-hours-warning' : ''].filter(Boolean).join(' ') || undefined}
                            className="vora-input w-full cursor-pointer"
                        >
                            {users === null && <option value={profileId}>Loading profiles…</option>}
                            {users !== null && !profileId && <option value="" disabled>Choose a profile…</option>}
                            {users !== null && !knownProfile && apiKey && (
                                <option value={apiKey.profileId}>{apiKey.profileName} ({apiKey.accountName})</option>
                            )}
                            {accounts.map(account => (
                                <optgroup key={account.accountId} label={account.accountName}>
                                    {account.profiles.map(profile => <option key={profile.id} value={profile.id}>{profile.label}</option>)}
                                </optgroup>
                            ))}
                        </select>
                        {users !== null && accounts.length === 0 && (
                            <p role="alert" className="mt-1.5 text-xs text-[var(--vora-danger-text)]">The profiles could not be loaded. Close this and try again.</p>
                        )}
                        {actsAsAdminAccount && (
                            <p id="api-key-profile-warning" role="note" className="mt-1.5 rounded-[var(--vora-radius-md)] bg-[var(--vora-warning-soft)] px-3 py-2 text-xs text-[var(--vora-warning-text)]">
                                This profile is on the admin's account: the key sees every library, and its requests go through the admin's approval settings. A profile made for the key, with only the libraries it needs, is safer.
                            </p>
                        )}
                        {ignoresAccessHours && (
                            <p id="api-key-hours-warning" role="note" className="mt-1.5 rounded-[var(--vora-radius-md)] bg-[var(--vora-warning-soft)] px-3 py-2 text-xs text-[var(--vora-warning-text)]">
                                This profile has access hours. The server doesn't check them, so a key acting as this profile works at any hour.
                            </p>
                        )}
                        <Hint>The key sees the libraries this profile can open, and its requests follow this profile's approval rules.</Hint>
                    </div>

                    <ConnectionSwitch
                        id="api-key-enabled"
                        label="On"
                        description="When this is off, the key is refused as paused until it is turned back on."
                        checked={isEnabled}
                        onChange={setIsEnabled}
                    />

                    <fieldset>
                        <legend className="mb-1.5 block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">What it can do <span aria-hidden="true">*</span></legend>
                        <div className="space-y-2">
                            {scopes.map(scope => (
                                <OptionRow
                                    key={scope.id}
                                    id={`api-scope-${scope.id}`}
                                    type="checkbox"
                                    checked={picked.includes(scope.id)}
                                    onChange={on => toggleScope(scope.id, on)}
                                    label={scope.name}
                                    description={scope.description}
                                    tag={scope.serverWide ? <Pill tone="warn" title="Sees or acts for every account, whichever profile the key acts as">Every account</Pill> : undefined}
                                />
                            ))}
                        </div>
                        {requestsRevealHidden && (
                            <p id="api-key-requests-warning" role="note" className="mt-1.5 rounded-[var(--vora-radius-md)] bg-[var(--vora-warning-soft)] px-3 py-2 text-xs text-[var(--vora-warning-text)]">
                                This profile can't open every library or rating. A request through this key can still show that a title is on the server when the profile can't open it: the answer is NotAllowed, and the title goes on the profile's watchlist.
                            </p>
                        )}
                        <Hint>Scopes marked Every account reach every account on the server, whichever profile the key acts as: a key acting as a child's profile still sees everyone's activity if it may read activity.</Hint>
                    </fieldset>

                    <div>
                        <FieldLabel htmlFor="api-key-networks">Allowed networks</FieldLabel>
                        <textarea
                            id="api-key-networks"
                            rows={3}
                            value={networks}
                            onChange={e => setNetworks(e.target.value)}
                            spellCheck={false}
                            placeholder={NETWORK_PLACEHOLDER}
                            className="vora-input w-full font-mono text-xs"
                        />
                        <Hint>One address or range per line. Leave this empty to accept the key from any address.</Hint>
                        <p role="note" className="mt-1.5 max-w-[72ch] text-xs text-[var(--vora-warning-text)]">
                            Behind a reverse proxy, Vora checks the proxy's own address unless the proxy is named in the server's ForwardedHeaders KnownProxies or KnownNetworks setting. Name it there to check the address the proxy forwards, or list the proxy here.
                        </p>
                    </div>

                    <fieldset>
                        <legend className="mb-1.5 block text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)]">Expires</legend>
                        <div className="grid grid-cols-2 gap-2 max-md:grid-cols-1">
                            <OptionRow id="api-key-expiry-never" type="radio" name="api-key-expiry" checked={expiry === 'never'} onChange={() => setExpiry('never')} label="Never" />
                            <OptionRow id="api-key-expiry-date" type="radio" name="api-key-expiry" checked={expiry === 'date'} onChange={() => setExpiry('date')} label="On a date" />
                        </div>
                        {expiry === 'date' && (
                            <div className="mt-2">
                                <label htmlFor="api-key-expiry-day" className="sr-only">Expiry date</label>
                                <input
                                    id="api-key-expiry-day"
                                    type="date"
                                    value={expiryDate}
                                    min={todayInput(now)}
                                    onChange={e => setExpiryDate(e.target.value)}
                                    className="vora-input w-auto max-md:w-full"
                                />
                                <Hint>The key stops working at the end of this day.</Hint>
                            </div>
                        )}
                    </fieldset>

                    {error && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{error}</p>}
                </ModalBody>
                <ModalFooter className="flex flex-wrap items-center justify-end gap-2 max-md:p-4">
                    <button type="button" onClick={onClose} className={`vora-button-secondary cursor-pointer ${FOCUS_FILL}`}>Cancel</button>
                    <button type="submit" disabled={!valid || saving} className={`vora-button-primary cursor-pointer disabled:opacity-50 ${FOCUS_FILL_PRIMARY}`}>
                        {saving ? 'Saving…' : editing ? 'Save' : 'Create key'}
                    </button>
                </ModalFooter>
            </form>
        </Modal>
    );
}
