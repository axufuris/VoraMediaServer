import { useEffect, useState, useCallback } from 'react';
import { requestAdminService, type RequestProviderVM, type RequestServerVM, type ProviderOptionDto } from '../../../api/Discovery/requestAdminService';
import { isAxiosError } from 'axios';
import { useDialog } from '../../../dialogs';
import EntityCard from '../Primitives/EntityCard';
import HealthBadge from '../Primitives/HealthBadge';
import EmptyState from '../Primitives/EmptyState';
import { MINIMUM_AVAILABILITY_HINT, offersSearchOnAdd, REQUEST_SERVER_INFO, searchHintFor } from './requestServerText';
import { isReadingType, requestTypeLabel, requestTypesLabel, requestTypesOf, sameRequestType } from '../Requests/requestTypes';
import ReadingServerFields from './ReadingServerFields';
import FieldLabel from '../Primitives/FieldLabel';
import WithInfo from '../Primitives/WithInfo';
import Button from '../../Client/Primitives/Button';
import { SelectField, TextField } from '../../Client/Primitives/Field';
import Checkbox from '../Primitives/Checkbox';
import { CARD_COLUMNS } from '../Primitives/wideLayout';

// For a managed server too old to say which apps it can send requests to.
const OLDER_SERVER_PROVIDERS: RequestProviderVM[] = [
    { id: 'radarr_requester', name: 'Radarr', mediaTypes: ['Movie'], defaultPort: 7878 },
    { id: 'sonarr_requester', name: 'Sonarr', mediaTypes: ['TvShow'], defaultPort: 8989 },
];

interface RequestServersTabProps {
    serverId?: string;
    showModal: (title: string, message: string, isError?: boolean) => void;
}

export default function RequestServersTab({ serverId, showModal }: RequestServersTabProps) {
    const dialog = useDialog();
    const [requestServers, setRequestServers] = useState<RequestServerVM[]>([]);
    const [providers, setProviders] = useState<RequestProviderVM[]>([]);
    const [editingRequestServer, setEditingRequestServer] = useState<RequestServerVM | null>(null);
    const [dynamicSettings, setDynamicSettings] = useState<Record<string, string | number | boolean>>({});
    const [qualityProfiles, setQualityProfiles] = useState<ProviderOptionDto[]>([]);
    const [rootFolders, setRootFolders] = useState<ProviderOptionDto[]>([]);
    const [isTestingServer, setIsTestingServer] = useState(false);
    const [isSaving, setIsSaving] = useState(false);

    const loadRequestServers = useCallback(async () => {
        try {
            const data = await requestAdminService.getServers(serverId);
            setRequestServers(data);
        } catch {
            showModal('Error', 'Failed to load request servers.', true);
        }
    }, [serverId, showModal]);

    useEffect(() => {
        loadRequestServers();
    }, [loadRequestServers]);

    useEffect(() => {
        let cancelled = false;
        requestAdminService.getProviders(serverId)
            .catch(() => OLDER_SERVER_PROVIDERS)
            .then(loaded => { if (!cancelled) setProviders(loaded); });
        return () => { cancelled = true; };
    }, [serverId]);

    const provider = providers.find(p => p.id === editingRequestServer?.providerId);

    const takesReading = !!editingRequestServer && requestTypesOf(editingRequestServer.mediaType).every(isReadingType);

    const handlePickProvider = (providerId: string) => {
        const picked = providers.find(p => p.id === providerId);
        if (!editingRequestServer || !picked) return;
        const keepsPort = !!provider && editingRequestServer.port !== provider.defaultPort;
        setEditingRequestServer({
            ...editingRequestServer,
            providerId,
            mediaType: picked.mediaTypes[0] ?? '',
            port: keepsPort || !picked.defaultPort ? editingRequestServer.port : picked.defaultPort,
        });
        setDynamicSettings({ ...(providerId === 'radarr_requester' ? { minimumAvailability: 'announced' } : {}), searchOnAdd: dynamicSettings.searchOnAdd ?? true });
        setQualityProfiles([]);
        setRootFolders([]);
    };

    const handleAddRequestServer = () => {
        const first = providers[0];
        if (!first) return;
        setEditingRequestServer({
            name: 'New Server',
            providerId: first.id,
            mediaType: first.mediaTypes[0] ?? '',
            hostname: '192.168.',
            port: first.defaultPort,
            useSsl: false,
            apiKey: '',
            urlBase: '',
            isDefault: true,
            is4K: false,
            isEnabled: true,
            providesReleaseCalendar: false,
            providerSettingsJson: '{}',
        });
        setDynamicSettings({ minimumAvailability: 'announced', searchOnAdd: true });
        setQualityProfiles([]);
        setRootFolders([]);
    };

    const handleEditRequestServer = async (server: RequestServerVM) => {
        setEditingRequestServer({ ...server });
        try {
            setDynamicSettings(JSON.parse(server.providerSettingsJson || '{}'));
        } catch {
            setDynamicSettings({});
        }
        setQualityProfiles([]);
        setRootFolders([]);

        if (server.hostname && server.apiKey) {
            setIsTestingServer(true);
            try {
                const baseReq = {
                    providerId: server.providerId,
                    hostname: server.hostname,
                    port: server.port,
                    useSsl: server.useSsl,
                    apiKey: server.apiKey,
                    urlBase: server.urlBase,
                };
                const profiles = await requestAdminService.getProviderOptions({ ...baseReq, optionType: 'qualityProfiles' }, serverId);
                const folders = await requestAdminService.getProviderOptions({ ...baseReq, optionType: 'rootFolders' }, serverId);
                setQualityProfiles(profiles);
                setRootFolders(folders);
            } catch (err: unknown) {
                let errorMsg = "Could not auto-fetch options. Click 'Test connection' to see why.";
                if (isAxiosError(err)) errorMsg = err.response?.data?.message || errorMsg;
                else if (err instanceof Error) errorMsg = err.message;
                showModal('Warning', errorMsg, true);
            } finally {
                setIsTestingServer(false);
            }
        }
    };

    const handleDeleteRequestServer = async (id: string) => {
        if (!await dialog.confirm('Are you sure you want to remove this request server?')) return;
        try {
            await requestAdminService.deleteServer(id, serverId);
            loadRequestServers();
        } catch {
            showModal('Error', 'Failed to delete server.', true);
        }
    };

    const handleTestRequestServer = async () => {
        if (!editingRequestServer) return;
        setIsTestingServer(true);
        try {
            const baseReq = {
                providerId: editingRequestServer.providerId,
                hostname: editingRequestServer.hostname,
                port: editingRequestServer.port,
                useSsl: editingRequestServer.useSsl,
                apiKey: editingRequestServer.apiKey,
                urlBase: editingRequestServer.urlBase,
            };

            const profiles = await requestAdminService.getProviderOptions({ ...baseReq, optionType: 'qualityProfiles' }, serverId);
            const folders = await requestAdminService.getProviderOptions({ ...baseReq, optionType: 'rootFolders' }, serverId);

            setQualityProfiles(profiles);
            setRootFolders(folders);

            if (!takesReading) setDynamicSettings(prev => {
                let newProfileId = typeof prev.qualityProfileId === 'number' ? prev.qualityProfileId : 0;
                let newRootPath = typeof prev.rootFolderPath === 'string' ? prev.rootFolderPath : '';

                if (!profiles.some(p => parseInt(p.id) === newProfileId)) {
                    newProfileId = profiles.length > 0 ? parseInt(profiles[0].id) : 0;
                }
                if (!folders.some(f => f.name === newRootPath)) {
                    newRootPath = folders.length > 0 ? folders[0].name : '';
                }

                return { ...prev, qualityProfileId: newProfileId, rootFolderPath: newRootPath };
            });

            showModal('Success', profiles.length + folders.length > 0 ? 'Connection successful — settings populated.' : 'Connection successful.');
        } catch (err: unknown) {
            let errorMsg = 'Failed to connect. Please check your URL and API Key.';
            if (isAxiosError(err)) errorMsg = err.response?.data?.message || errorMsg;
            else if (err instanceof Error) errorMsg = err.message;
            showModal('Connection failed', errorMsg, true);
        } finally {
            setIsTestingServer(false);
        }
    };

    const handleSaveRequestServer = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!editingRequestServer) return;
        setIsSaving(true);
        try {
            const serverToSave = {
                ...editingRequestServer,
                providerSettingsJson: JSON.stringify(dynamicSettings),
            };
            await requestAdminService.saveServer(serverToSave, serverId);
            setEditingRequestServer(null);
            loadRequestServers();
            showModal('Success', 'Request server saved.');
        } catch {
            showModal('Error', 'Failed to save request server.', true);
        } finally {
            setIsSaving(false);
        }
    };

    if (!editingRequestServer) {
        return (
            <div className="pt-2">
                <div className="flex items-end justify-between gap-4 mb-4 max-md:flex-col max-md:items-start">
                    <p className="text-sm text-[var(--vora-text-muted)]">
                        Approved requests go to these servers to be downloaded. They can also give the Release Calendar its dates.
                    </p>
                    <Button type="button" onClick={handleAddRequestServer} disabled={providers.length === 0} variant="primary">
                        Add server
                    </Button>
                </div>

                {requestServers.length === 0 ? (
                    <div className="vora-card">
                        <EmptyState
                            title="No servers yet"
                            description={`Click "Add server" above to connect one${providers.length > 0 ? `, such as ${providers.map(p => p.name).join(' or ')}` : ''}.`}
                        />
                    </div>
                ) : (
                    <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                        {[...requestServers].sort((a, b) => a.name.localeCompare(b.name)).map(server => (
                            <EntityCard
                                key={server.id}
                                title={server.name}
                                subtitle={`${server.useSsl ? 'https://' : 'http://'}${server.hostname}:${server.port}`}
                                badge={
                                    <div className="flex gap-1.5 flex-wrap justify-end">
                                        <HealthBadge tone="neutral" showDot={false}>{requestTypeLabel(server.mediaType)}</HealthBadge>
                                        {server.isDefault && <HealthBadge tone="info" showDot={false}>Default</HealthBadge>}
                                        {server.is4K && <HealthBadge tone="warn" showDot={false}>4K</HealthBadge>}
                                        {server.providesReleaseCalendar && <HealthBadge tone="info" showDot={false}>Calendar</HealthBadge>}
                                        <HealthBadge tone={server.isEnabled ? 'ok' : 'error'}>{server.isEnabled ? 'On' : 'Off'}</HealthBadge>
                                    </div>
                                }
                                footer={
                                    <div className="flex justify-end gap-3 text-xs font-semibold">
                                        <Button type="button" onClick={() => handleEditRequestServer(server)} variant="link">Edit</Button>
                                        <Button type="button" onClick={() => handleDeleteRequestServer(server.id!)} variant="link" data-tone="danger">Delete</Button>
                                    </div>
                                }
                            />
                        ))}
                    </div>
                )}
            </div>
        );
    }

    return (
        <div className="pt-2">
            <div className="flex items-center gap-3 mb-6">
                <Button type="button" onClick={() => setEditingRequestServer(null)} variant="ghost" size="sm">
                    <svg className="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M15 19l-7-7 7-7" /></svg>
                    Back
                </Button>
                <span className="text-sm font-semibold text-[var(--vora-text-primary)]">
                    {editingRequestServer.id ? 'Edit request server' : 'Add request server'}
                </span>
            </div>

            <form onSubmit={handleSaveRequestServer} className="space-y-6">
                <div className={CARD_COLUMNS}>
                    <section className="vora-card p-6">
                        <h3 className="text-base font-semibold text-[var(--vora-text-primary)] mb-4">Connection</h3>
                        <div className="space-y-4">
                            <div className="flex gap-4 max-md:flex-col">
                                <div className="flex-1">
                                    <FieldLabel info={REQUEST_SERVER_INFO.name} infoLabel="Server name">Server name *</FieldLabel>
                                    <TextField
                                        required
                                        type="text"
                                        value={editingRequestServer.name}
                                        onChange={e => setEditingRequestServer({ ...editingRequestServer, name: e.target.value })}
                                        placeholder={takesReading ? 'e.g. Books' : 'e.g. Movies 1080p'}
                                    />
                                </div>
                                <div className="w-56 max-md:w-full">
                                    <FieldLabel info={REQUEST_SERVER_INFO.provider} infoLabel="Provider">Provider *</FieldLabel>
                                    <SelectField
                                        value={editingRequestServer.providerId}
                                        onChange={e => handlePickProvider(e.target.value)}
                                    >
                                        {!provider && <option value={editingRequestServer.providerId}>{editingRequestServer.providerId}</option>}
                                        {providers.map(p => <option key={p.id} value={p.id}>{p.name} ({requestTypesLabel(p.mediaTypes)})</option>)}
                                    </SelectField>
                                </div>
                                {provider && provider.mediaTypes.length > 1 && (
                                    <div className="w-48 max-md:w-full">
                                        <FieldLabel info={REQUEST_SERVER_INFO.mediaType} infoLabel="Requests for">Requests for *</FieldLabel>
                                        <SelectField
                                            value={provider.mediaTypes.find(type => sameRequestType(type, editingRequestServer.mediaType)) ?? ''}
                                            onChange={e => setEditingRequestServer({ ...editingRequestServer, mediaType: e.target.value })}
                                        >
                                            {provider.mediaTypes.map(type => <option key={type} value={type}>{sameRequestType(type, 'Book') ? 'E-books and audiobooks' : requestTypeLabel(type)}</option>)}
                                        </SelectField>
                                    </div>
                                )}
                            </div>

                            <div className="flex gap-4">
                                <div className="w-24">
                                    <FieldLabel info={REQUEST_SERVER_INFO.protocol}>Protocol</FieldLabel>
                                    <SelectField
                                        value={editingRequestServer.useSsl ? 'https' : 'http'}
                                        onChange={e => setEditingRequestServer({ ...editingRequestServer, useSsl: e.target.value === 'https' })}
                                    >
                                        <option value="http">HTTP</option>
                                        <option value="https">HTTPS</option>
                                    </SelectField>
                                </div>
                                <div className="flex-1">
                                    <FieldLabel info={REQUEST_SERVER_INFO.hostname} infoLabel="Hostname or IP">Hostname or IP *</FieldLabel>
                                    <TextField
                                        required
                                        type="text"
                                        value={editingRequestServer.hostname}
                                        onChange={e => setEditingRequestServer({ ...editingRequestServer, hostname: e.target.value })}
                                        className="font-mono"
                                        placeholder="192.168.1.50"
                                    />
                                </div>
                                <div className="w-24">
                                    <FieldLabel info={REQUEST_SERVER_INFO.port} infoLabel="Port">Port *</FieldLabel>
                                    <TextField
                                        required
                                        type="number"
                                        value={editingRequestServer.port}
                                        onChange={e => setEditingRequestServer({ ...editingRequestServer, port: parseInt(e.target.value) || 0 })}
                                        className="font-mono"
                                    />
                                </div>
                            </div>

                            <div className="flex gap-4">
                                <div className="flex-1">
                                    <FieldLabel info={REQUEST_SERVER_INFO.apiKey} infoLabel="API Key">API Key *</FieldLabel>
                                    <TextField
                                        required
                                        type="password"
                                        value={editingRequestServer.apiKey}
                                        onChange={e => setEditingRequestServer({ ...editingRequestServer, apiKey: e.target.value })}
                                        className="font-mono tracking-widest"
                                    />
                                </div>
                                <div className="flex-1">
                                    <FieldLabel info={REQUEST_SERVER_INFO.urlBase}>URL Base</FieldLabel>
                                    <TextField
                                        type="text"
                                        value={editingRequestServer.urlBase}
                                        onChange={e => setEditingRequestServer({ ...editingRequestServer, urlBase: e.target.value })}
                                        className="font-mono"
                                        placeholder={`/${(provider?.name ?? 'radarr').toLowerCase()}`}
                                    />
                                </div>
                            </div>

                            <Button
                                type="button"
                                onClick={handleTestRequestServer}
                                disabled={isTestingServer}
                            >
                                {isTestingServer ? 'Testing…' : 'Test connection & fetch options'}
                            </Button>
                        </div>
                    </section>

                    <section className="vora-card p-6">
                        <h3 className="text-base font-semibold text-[var(--vora-text-primary)] mb-4">Request defaults</h3>
                        <div className="space-y-5">
                            <div className="pb-5 border-b border-[var(--vora-border-subtle)]">
                                <WithInfo label="Enable server connection" info={REQUEST_SERVER_INFO.enabled}>
                                    <label className="flex items-center gap-3 cursor-pointer group select-none">
                                        <Checkbox
                                            checked={editingRequestServer.isEnabled}
                                            onChange={e => setEditingRequestServer({ ...editingRequestServer, isEnabled: e.target.checked })}
                                        />
                                        <span className="text-sm font-semibold text-[var(--vora-text-primary)]">Enable server connection</span>
                                    </label>
                                </WithInfo>
                            </div>

                            <div className="grid grid-cols-2 gap-4">
                                <WithInfo label="Default server" info={REQUEST_SERVER_INFO.isDefault}>
                                    <label className="flex items-center gap-3 cursor-pointer group select-none">
                                        <Checkbox
                                            checked={editingRequestServer.isDefault}
                                            onChange={e => setEditingRequestServer({ ...editingRequestServer, isDefault: e.target.checked })}
                                        />
                                        <span className="text-sm text-[var(--vora-text-primary)]">Default server</span>
                                    </label>
                                </WithInfo>
                                {!takesReading && <WithInfo label="4K server" info={REQUEST_SERVER_INFO.is4K}>
                                    <label className="flex items-center gap-3 cursor-pointer group select-none">
                                        <Checkbox
                                            checked={editingRequestServer.is4K}
                                            onChange={e => setEditingRequestServer({ ...editingRequestServer, is4K: e.target.checked })}
                                        />
                                        <span className="text-sm text-[var(--vora-text-primary)]">4K server</span>
                                    </label>
                                </WithInfo>}
                                <label className="flex items-center gap-3 cursor-pointer group select-none col-span-2">
                                    <Checkbox
                                        checked={editingRequestServer.providesReleaseCalendar}
                                        onChange={e => setEditingRequestServer({ ...editingRequestServer, providesReleaseCalendar: e.target.checked })}
                                        className="mt-0.5"
                                    />
                                    <span className="min-w-0">
                                        <span className="block text-sm text-[var(--vora-text-primary)]">Use for Release Calendar</span>
                                        <span className="block text-xs text-[var(--vora-text-muted)]">When on, the Release Calendar pulls upcoming releases from this server. You can leave “Enable server connection” off if you only want this server for calendar data.</span>
                                    </span>
                                </label>
                            </div>

                            {takesReading && (
                                <ReadingServerFields
                                    providerId={editingRequestServer.providerId}
                                    mediaType={editingRequestServer.mediaType}
                                    settings={dynamicSettings}
                                    onChange={setDynamicSettings}
                                    qualityProfiles={qualityProfiles}
                                    rootFolders={rootFolders}
                                />
                            )}

                            {!takesReading && (qualityProfiles.length > 0 || dynamicSettings.qualityProfileId !== undefined) && (
                                <div>
                                    <FieldLabel info={REQUEST_SERVER_INFO.qualityProfile} infoLabel="Quality profile">Quality profile *</FieldLabel>
                                    <SelectField
                                        value={(dynamicSettings.qualityProfileId as number) || ''}
                                        onChange={e => setDynamicSettings({ ...dynamicSettings, qualityProfileId: parseInt(e.target.value) })}
                                        className="max-w-md"
                                    >
                                        {qualityProfiles.length === 0 && (
                                            <option value={(dynamicSettings.qualityProfileId as number) || ''}>
                                                Saved ID: {dynamicSettings.qualityProfileId as number} (test to load names)
                                            </option>
                                        )}
                                        {qualityProfiles.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
                                    </SelectField>
                                </div>
                            )}

                            {!takesReading && (rootFolders.length > 0 || dynamicSettings.rootFolderPath !== undefined) && (
                                <div>
                                    <FieldLabel info={REQUEST_SERVER_INFO.rootFolder} infoLabel="Root folder">Root folder *</FieldLabel>
                                    <SelectField
                                        value={(dynamicSettings.rootFolderPath as string) || ''}
                                        onChange={e => setDynamicSettings({ ...dynamicSettings, rootFolderPath: e.target.value })}
                                        className="max-w-md"
                                    >
                                        {rootFolders.length === 0 && (
                                            <option value={(dynamicSettings.rootFolderPath as string) || ''}>
                                                Saved path: {dynamicSettings.rootFolderPath as string} (test to load names)
                                            </option>
                                        )}
                                        {rootFolders.map(f => <option key={f.id} value={f.name}>{f.name}</option>)}
                                    </SelectField>
                                </div>
                            )}

                            {editingRequestServer.providerId === 'radarr_requester' && (
                                <div>
                                    <FieldLabel>Minimum availability *</FieldLabel>
                                    <SelectField
                                        value={(dynamicSettings.minimumAvailability as string) || 'announced'}
                                        onChange={e => setDynamicSettings({ ...dynamicSettings, minimumAvailability: e.target.value })}
                                        className="max-w-md"
                                    >
                                        <option value="announced">Announced</option>
                                        <option value="inCinemas">In Cinemas</option>
                                        <option value="released">Released</option>
                                        <option value="preDB">PreDB</option>
                                    </SelectField>
                                    <p className="mt-1.5 max-w-xl text-xs text-[var(--vora-text-muted)]">{MINIMUM_AVAILABILITY_HINT}</p>
                                </div>
                            )}

                            {offersSearchOnAdd(editingRequestServer.providerId) && <label className="flex items-start gap-3 cursor-pointer group select-none pt-2">
                                <Checkbox
                                    checked={(dynamicSettings.searchOnAdd as boolean) ?? true}
                                    onChange={e => setDynamicSettings({ ...dynamicSettings, searchOnAdd: e.target.checked })}
                                    className="mt-0.5"
                                />
                                <span className="min-w-0">
                                    <span className="block text-sm text-[var(--vora-text-primary)]">Enable automatic search</span>
                                    <span className="block text-xs text-[var(--vora-text-muted)]">{searchHintFor(editingRequestServer.providerId, provider?.name ?? 'the server')}</span>
                                </span>
                            </label>}
                        </div>
                    </section>
                </div>

                <Button type="submit" disabled={isSaving} variant="primary">
                    {isSaving ? 'Saving…' : 'Save request server'}
                </Button>
            </form>
        </div>
    );
}
