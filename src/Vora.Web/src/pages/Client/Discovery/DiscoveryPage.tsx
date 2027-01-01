import { useCallback, useEffect, useState } from 'react';
import { useParams, useNavigate, useSearchParams } from 'react-router-dom';
import { discoveryService, type DiscoveryRowConfig, type DiscoveryItem } from '../../../api/Discovery/discoveryService';
import { watchlistService } from '../../../api/Watchlist/watchlistService';
import { useWatchlistUpdated } from '../../../hooks/useWatchlistUpdated';
import { profileDeviceSettingsService } from '../../../api/Users/profileDeviceSettingsService';
import { serverVault } from '../../../utils/serverVault';
import ClientDiscoveryCustomizeModal, { type ClientLayoutItem } from '../../../components/Discovery/DiscoveryCustomizeModal';
import PageHeader from '../../../components/Client/Primitives/PageHeader';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import MediaRow, { MediaRowItem } from '../../../components/Client/Primitives/MediaRow';
import { TabStrip } from '../../../components/Client/Primitives/Tabs';
import DiscoveryCard from '../../../components/Discovery/DiscoveryCard';
import ReadingSearch from '../../../components/Discovery/ReadingSearch';
import { SessionKeys, StorageKeys } from '../../../utils/storageKeys';
import { profileIdForServer } from '../../../api/client';
import { watchlistKey } from '../../../utils/watchlistKey';
import { readingRequestService } from '../../../api/Discovery/readingRequestService';
import Button from '../../../components/Client/Primitives/Button';
import { SECTION_NAMES, isReadingType, sectionOf, type DiscoverSection } from '../../../utils/readingType';

const SECTIONS: DiscoverSection[] = ['Screen', 'EBook', 'Audiobook', 'Comic'];

// The server's own rows come from what the profile has read, so a new reader has none yet.
const OWN_ROWS = 'vora_reading';

interface DiscoveryPageProps {
    embedded?: boolean;
}

export default function DiscoveryPage({ embedded = false }: DiscoveryPageProps = {}) {
    const { serverId } = useParams<{ serverId?: string }>();
    const [configs, setConfigs] = useState<(DiscoveryRowConfig & { uniqueId: string, serverId?: string, serverName?: string })[]>([]);
    const [clientLayout, setClientLayout] = useState<ClientLayoutItem[]>([]);
    const [watchlistIds, setWatchlistIds] = useState<Set<string>>(new Set());

    // Added or removed anywhere on this profile.
    useWatchlistUpdated(serverId, useCallback(() => {
        watchlistService.getWatchlist(serverId)
            .then(items => setWatchlistIds(new Set(items.map(i => watchlistKey(i.providerId, i.externalId)))))
            .catch(() => { /* the posters keep what they showed */ });
    }, [serverId]));
    const [isLoading, setIsLoading] = useState(true);
    const [canRequestBooks, setCanRequestBooks] = useState(false);
    const navigate = useNavigate();
    const [params, setParams] = useSearchParams();
    const [isCustomizeOpen, setIsCustomizeOpen] = useState(false);

    const activeProfileId = profileIdForServer(serverId) ?? '';
    const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';

    useEffect(() => {
        let cancelled = false;
        readingRequestService.getTypes(serverId).then(types => { if (!cancelled) setCanRequestBooks(types.length > 0); });
        return () => { cancelled = true; };
    }, [serverId]);

    useEffect(() => {
        const fetchData = async () => {
            try {
                const [layoutResult, configsResult, watchlistResult] = await Promise.allSettled([
                    activeProfileId && deviceId !== 'unknown'
                        ? profileDeviceSettingsService.getDiscoveryLayout(activeProfileId, deviceId, serverId)
                        : Promise.resolve(null),
                    discoveryService.getAdminConfigs(serverId),
                    activeProfileId ? watchlistService.getWatchlist(serverId) : Promise.resolve([]),
                ]);
                if (configsResult.status === 'rejected') throw configsResult.reason;
                if (layoutResult.status === 'rejected') console.error('Failed to load the Discover layout', layoutResult.reason);

                let savedLayoutJson = layoutResult.status === 'fulfilled' ? layoutResult.value : null;
                if (!savedLayoutJson) {
                    savedLayoutJson = localStorage.getItem(`client_discovery_layout_${activeProfileId}_${deviceId}`);
                }
                const savedLayout: ClientLayoutItem[] = savedLayoutJson ? JSON.parse(savedLayoutJson) : [];
                setClientLayout(savedLayout);

                const server = serverId ? serverVault.getServer(serverId) : serverVault.getActiveServer();
                const serverNameStr = server?.name || 'Local Server';

                const mappedConfigs = configsResult.value
                    .filter(c => c.isEnabled)
                    .map(c => ({
                        ...c,
                        serverId,
                        serverName: serverNameStr,
                        uniqueId: `${c.providerId}_${c.rowId}`,
                    }));
                setConfigs(mappedConfigs);

                if (watchlistResult.status === 'rejected') throw watchlistResult.reason;
                setWatchlistIds(new Set(watchlistResult.value.map(i => watchlistKey(i.providerId, i.externalId))));
            } catch (error) {
                console.error('Failed to load discovery data', error);
            } finally {
                setIsLoading(false);
            }
        };
        fetchData();
    }, [serverId, activeProfileId, deviceId]);

    const handleSaveLayout = async (sectionLayout: ClientLayoutItem[]) => {
        const changed = new Set(sectionLayout.map(item => item.uniqueId));
        const newLayout = [...clientLayout.filter(item => !changed.has(item.uniqueId)), ...sectionLayout];
        const layoutJson = JSON.stringify(newLayout);
        setClientLayout(newLayout);
        setIsCustomizeOpen(false);
        localStorage.setItem(`client_discovery_layout_${activeProfileId}_${deviceId}`, layoutJson);
        try {
            if (activeProfileId && deviceId !== 'unknown') {
                await profileDeviceSettingsService.saveDiscoveryLayout(activeProfileId, deviceId, layoutJson, serverId);
            }
        } catch (error) {
            console.error('Failed to sync discovery layout to server:', error);
        }
    };

    const sections = SECTIONS.filter(known => configs.some(config => sectionOf(config) === known));
    const keptSection = params.get('kind') ?? sessionStorage.getItem(SessionKeys.discoverSection);
    const section = sections.find(known => known === keptSection) ?? sections[0] ?? 'Screen';
    const query = params.get('q') ?? '';

    const showIn = (kind: DiscoverSection, search: string, replace: boolean) => {
        sessionStorage.setItem(SessionKeys.discoverSection, kind);
        setParams(current => {
            const next = new URLSearchParams(current);
            next.set('kind', kind);
            if (search) next.set('q', search);
            else next.delete('q');
            return next;
        }, { replace });
    };

    const sectionConfigs = configs.filter(config => sectionOf(config) === section);
    const displayConfigs = sectionConfigs.map(config => {
        const layoutPref = clientLayout.find(l => l.uniqueId === config.uniqueId);
        if (layoutPref) {
            return { ...config, isEnabled: layoutPref.isEnabled, orderIndex: layoutPref.orderIndex };
        }
        return config;
    }).filter(c => c.isEnabled).sort((a, b) => a.orderIndex - b.orderIndex);

    const customizeAction = (<>
        {canRequestBooks && (
            <Button variant="secondary" type="button" onClick={() => navigate(serverId ? `/server/${serverId}/discovery/books` : '/discovery/books')}>
                Request a book
            </Button>
        )}
        <Button variant="secondary"
            type="button"
            onClick={() => setIsCustomizeOpen(true)}
        >
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75">
                <line x1="4" y1="21" x2="4" y2="14" />
                <line x1="4" y1="10" x2="4" y2="3" />
                <line x1="12" y1="21" x2="12" y2="12" />
                <line x1="12" y1="8" x2="12" y2="3" />
                <line x1="20" y1="21" x2="20" y2="16" />
                <line x1="20" y1="12" x2="20" y2="3" />
                <line x1="1" y1="14" x2="7" y2="14" />
                <line x1="9" y1="8" x2="15" y2="8" />
                <line x1="17" y1="16" x2="23" y2="16" />
            </svg>
            Customize
        </Button>
    </>);

    return (
        <>
            <ClientDiscoveryCustomizeModal
                isOpen={isCustomizeOpen}
                onClose={() => setIsCustomizeOpen(false)}
                configs={sectionConfigs}
                savedLayout={clientLayout}
                onSave={handleSaveLayout}
            />

            <div className="min-h-full pb-20">
                {embedded ? (
                    <div className="flex justify-end gap-2 px-8 max-md:px-4 pt-4">
                        {customizeAction}
                    </div>
                ) : (
                    <PageHeader
                        title="Discover"
                        subtitle="What's out there: trending, popular and picked titles from outside your library."
                        actions={customizeAction}
                    />
                )}

                {!isLoading && sections.length > 1 && (
                    <div className="px-8 max-md:px-4 pb-6 pt-2">
                        <TabStrip tabs={sections.map(key => ({ key, label: SECTION_NAMES[key] }))} active={section} onChange={key => showIn(key, '', true)} />
                    </div>
                )}

                {!isLoading && isReadingType(section) && (
                    <div className="pb-8">
                        <ReadingSearch type={section} query={query} serverId={serverId} watchlistIds={watchlistIds} onSearch={typed => showIn(section, typed, false)} />
                    </div>
                )}

                {!(isReadingType(section) && query) && <div className="space-y-10 pt-2">
                    {isLoading ? (
                        <>
                            {[1, 2, 3].map(i => (
                                <div key={i} className="px-8 max-md:px-4">
                                    <div className="vora-skeleton mb-4 h-6 w-48" />
                                    <div className="flex gap-4 overflow-hidden">
                                        {Array.from({ length: 6 }, (_, j) => <div key={j} className="vora-skeleton h-72 w-48 flex-none" />)}
                                    </div>
                                </div>
                            ))}
                        </>
                    ) : displayConfigs.length === 0 ? (
                        <EmptyState
                            title="No discovery rows enabled"
                            description="Tap Customize to turn on rows you'd like to see, or ask your server admin to configure providers."
                            icon={(
                                <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5">
                                    <circle cx="12" cy="12" r="9" />
                                    <path d="m15 9-2 6-6 2 2-6 6-2z" />
                                </svg>
                            )}
                        />
                    ) : (
                        displayConfigs.map(config => (
                            <DiscoveryRow
                                key={config.uniqueId}
                                config={config}
                                serverId={config.serverId}
                                watchlistIds={watchlistIds}
                            />
                        ))
                    )}
                </div>}
            </div>
        </>
    );
}

function DiscoveryRow({ config, serverId, watchlistIds }: { config: DiscoveryRowConfig, serverId?: string, watchlistIds: Set<string> }) {
    const navigate = useNavigate();
    const [items, setItems] = useState<DiscoveryItem[]>([]);
    const [loading, setLoading] = useState(true);
    const [errorMessage, setErrorMessage] = useState<string | null>(null);

    useEffect(() => {
        let cancelled = false;
        discoveryService.getRowItems(config.providerId, config.rowId, 1, serverId)
            .then(data => {
                if (cancelled) return;
                setItems(data);
                setErrorMessage(null);
                setLoading(false);
            })
            .catch(err => {
                if (cancelled) return;
                console.error(`Discovery row "${config.name}" (${config.providerId}/${config.rowId}) failed to load`, err);
                const data = err?.response?.data;
                const msg = (typeof data === 'string' ? data : data?.error || data?.detail || data?.title) || err?.message || 'Unknown error';
                setErrorMessage(msg);
                setLoading(false);
            });
        return () => { cancelled = true; };
    }, [config, serverId]);

    if (loading) {
        return (
            <div className="px-8 max-md:px-4">
                <div className="vora-skeleton mb-4 h-6 w-48" />
                <div className="flex gap-4 overflow-hidden">
                    {Array.from({ length: 6 }, (_, i) => <div key={i} className="vora-skeleton h-72 w-48 flex-none" />)}
                </div>
            </div>
        );
    }
    if (errorMessage) {
        return (
            <div className="px-8 max-md:px-4">
                <h3 className="m-0 mb-2 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>
                    {config.name} <span style={{ color: 'var(--vora-text-muted)' }}>· {config.providerName || config.providerId}</span>
                </h3>
                <p className="m-0 text-sm" style={{ color: 'var(--vora-danger-text)' }}>
                    Couldn't load this row: {errorMessage}
                </p>
                {sectionOf(config) === 'Screen' && (
                    <p className="m-0 mt-1 text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                        Check the provider's API key and connectivity in admin Plugins settings.
                    </p>
                )}
            </div>
        );
    }
    if (items.length === 0 && config.providerId === OWN_ROWS) return null;
    if (items.length === 0) {
        return (
            <div className="px-8 max-md:px-4">
                <h3 className="m-0 mb-2 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>
                    {config.name} <span style={{ color: 'var(--vora-text-muted)' }}>· {config.providerName || config.providerId}</span>
                </h3>
                <p className="m-0 text-sm" style={{ color: 'var(--vora-text-muted)' }}>No items right now.</p>
            </div>
        );
    }

    const providerLabel = config.providerName || config.providerId;

    return (
        <MediaRow
            title={config.name}
            subtitle={providerLabel}
            onMore={() => navigate(serverId ? `/server/${serverId}/discovery/${config.providerId}/row/${config.rowId}` : `/discovery/${config.providerId}/row/${config.rowId}`)}
        >
            {items.map(item => {
                const inWatchlist = watchlistIds.has(watchlistKey(item.providerId, item.externalId));
                return (
                    <MediaRowItem key={item.externalId}>
                        <DiscoveryCard item={item} serverId={serverId} onWatchlist={inWatchlist} />
                    </MediaRowItem>
                );
            })}
        </MediaRow>
    );
}
