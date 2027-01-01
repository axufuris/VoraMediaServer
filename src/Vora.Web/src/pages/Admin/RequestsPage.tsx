import { useEffect, useState, useCallback } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { isAxiosError } from 'axios';
import { requestAdminService, type MediaRequestVM, type RequestServerVM, type ProviderOptionDto } from '../../api/Discovery/requestAdminService';
import { useDialog } from '../../dialogs';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import EmptyState from '../../components/Admin/Primitives/EmptyState';
import { MORE_CARDS } from '../../components/Admin/Primitives/wideLayout';
import { useActionToast } from '../../components/Admin/Primitives/ActionToast';
import RequestCard from '../../components/Admin/Requests/RequestCard';
import { isReadingType, orderRequestTypes, requestTypeLabel, requestTypesOf, sameRequestType, serverForRequest } from '../../components/Admin/Requests/requestTypes';
import Tabs from '../../components/Client/Primitives/Tabs';
import Chip from '../../components/Client/Primitives/Chip';

const ALL = 'all';
const PENDING = 0;

const NO_PROFILES: ProviderOptionDto[] = [];

const profilesFor = (profiles: ProviderOptionDto[] | undefined, type: string) =>
    profiles?.filter(p => !p.mediaTypes?.length || p.mediaTypes.some(t => sameRequestType(t, type))) ?? NO_PROFILES;

const savedProfileId = (providerSettingsJson: string, type: string): number | undefined => {
    const settings = JSON.parse(providerSettingsJson || '{}');
    if (sameRequestType(type, 'EBook')) return settings.ebookQualityProfileId;
    if (sameRequestType(type, 'Audiobook')) return settings.audiobookQualityProfileId;
    return settings.qualityProfileId;
};

const sendFailure = (err: unknown) => {
    const data: { message?: string } | undefined = isAxiosError(err) ? err.response?.data : undefined;
    return data?.message || 'Failed to send request to the provider. Check your server settings!';
};

export default function RequestsPage() {
    const dialog = useDialog();
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const [requests, setRequests] = useState<MediaRequestVM[]>([]);
    const [isLoading, setIsLoading] = useState(true);
    const [activeStatus, setActiveStatus] = useState<number>(PENDING);
    const [pickedType, setPickedType] = useState<string>(ALL);
    const { toast, showToast } = useActionToast();

    const [servers, setServers] = useState<RequestServerVM[]>([]);
    const [profilesMap, setProfilesMap] = useState<Record<string, ProviderOptionDto[]>>({});
    const [selectedProfiles, setSelectedProfiles] = useState<Record<string, number>>({});

    const loadData = useCallback(async () => {
        setIsLoading(true);
        try {
            const [reqs, srvs] = await Promise.all([
                requestAdminService.getRequests(serverId),
                requestAdminService.getServers(serverId),
            ]);
            setRequests(reqs);
            setServers(srvs);

            const defaults = srvs.filter(s => s.isEnabled && s.isDefault);
            const newProfileMap: Record<string, ProviderOptionDto[]> = {};

            for (const s of defaults) {
                if (s.id && s.hostname && s.apiKey) {
                    try {
                        const opts = await requestAdminService.getProviderOptions({
                            providerId: s.providerId, optionType: 'qualityProfiles', hostname: s.hostname,
                            port: s.port, useSsl: s.useSsl, apiKey: s.apiKey, urlBase: s.urlBase,
                        }, serverId);
                        newProfileMap[s.id] = opts;
                    } catch (err) {
                        console.warn(`Failed to fetch profiles for ${s.name}:`, err);
                    }
                }
            }
            setProfilesMap(newProfileMap);

            const initialSelected: Record<string, number> = {};
            reqs.filter(r => r.status === 0).forEach(req => {
                const srv = serverForRequest(defaults, req.type);
                if (srv?.id) {
                    try {
                        const validProfiles = profilesFor(newProfileMap[srv.id], req.type);

                        let targetProfileId = savedProfileId(srv.providerSettingsJson, req.type);
                        if (!validProfiles.some(p => parseInt(p.id) === targetProfileId)) {
                            targetProfileId = validProfiles.length > 0 && !isReadingType(req.type) ? parseInt(validProfiles[0].id) : undefined;
                        }

                        if (targetProfileId) initialSelected[req.id] = targetProfileId;
                    } catch (err) {
                        console.warn(`Failed to parse default settings for request ${req.id}:`, err);
                    }
                }
            });
            setSelectedProfiles(initialSelected);
        } catch {
            console.error('Failed to load queue data.');
        } finally {
            setIsLoading(false);
        }
    }, [serverId]);

    useEffect(() => {
        loadData();
    }, [loadData]);

    const handleApprove = async (request: MediaRequestVM) => {
        try {
            const profileId = selectedProfiles[request.id];
            await requestAdminService.approveRequest(request.id, profileId, serverId);
            const sentTo = serverForRequest(servers, request.type)?.name;
            showToast(sentTo ? `Approved "${request.title}" and sent to ${sentTo}.` : `Approved "${request.title}" and sent.`);
            await loadData();
        } catch (err) {
            await dialog.alert(sendFailure(err));
            if (isReadingType(request.type)) await loadData();
        }
    };

    const handleDelete = async (requestId: string) => {
        if (!await dialog.confirm('Are you sure you want to delete this request?')) return;
        try {
            await requestAdminService.deleteRequest(requestId, serverId);
            await loadData();
        } catch {
            await dialog.alert('Failed to delete request.');
        }
    };

    const openRequest = (request: MediaRequestVM) => {
        const path = `/discovery/${request.providerId}/${request.type}/${request.externalId}`;
        navigate(serverId ? `/server/${serverId}${path}` : path);
    };

    // A type can be requested once a server that is on takes it. One that no longer can keeps its tab while it has requests.
    const types = orderRequestTypes([...servers.filter(s => s.isEnabled).flatMap(s => requestTypesOf(s.mediaType)), ...requests.map(r => r.type)]);
    const activeType = types.find(type => sameRequestType(type, pickedType)) ?? ALL;
    const ofType = (type: string) => type === ALL ? requests : requests.filter(r => sameRequestType(r.type, type));

    const typeRequests = ofType(activeType);
    const groups = (activeType === ALL ? types : [activeType])
        .map(type => ({ type, requests: ofType(type).filter(r => r.status === activeStatus) }))
        .filter(group => group.requests.length > 0);

    const typeTabs = [ALL, ...types].map(type => {
        const pending = ofType(type).filter(r => r.status === PENDING).length;
        return {
            key: type,
            label: type === ALL ? 'All' : requestTypeLabel(type),
            badge: <span className="text-xs tabular-nums opacity-70" title={`${pending} pending`}>({pending})</span>,
        };
    });

    const statusPills: { value: number, label: string }[] = [
        { value: PENDING, label: 'Pending' },
        { value: 3, label: 'Processing' },
        { value: 4, label: 'Available' },
    ];

    return (
        <div data-vora-page="">
            <PageHeader
                title="Requests"
                description="What people asked for, and how far each one has got."
            />

            <div className="px-8 max-md:px-4 pb-10 pt-6">
                <Tabs tabs={typeTabs} active={activeType} onChange={setPickedType} className="mb-5" />

                <div className="flex gap-2 mb-6 max-md:flex-wrap">
                    {statusPills.map(pill => {
                        const count = typeRequests.filter(r => r.status === pill.value).length;
                        return (
                            <Chip key={pill.value} type="button" selected={activeStatus === pill.value} size="lg" onClick={() => setActiveStatus(pill.value)}>
                                {pill.label} <span className="opacity-70 tabular-nums">({count})</span>
                            </Chip>
                        );
                    })}
                </div>

                {isLoading ? (
                    <div className="vora-skeleton h-48" />
                ) : groups.length === 0 ? (
                    <div className="vora-card">
                        <EmptyState
                            title="No requests in this category"
                            description="When users request new media it'll appear here for you to approve or monitor."
                        />
                    </div>
                ) : (
                    <div className="space-y-8">
                        {groups.map(group => (
                            <section key={group.type} aria-label={requestTypeLabel(group.type)}>
                                {activeType === ALL && (
                                    <h2 className="mb-3 text-base font-semibold text-[var(--vora-text-primary)]">
                                        {requestTypeLabel(group.type)} <span className="text-sm font-normal tabular-nums text-[var(--vora-text-muted)]">({group.requests.length})</span>
                                    </h2>
                                )}
                                <div className={`grid grid-cols-1 lg:grid-cols-2 xl:grid-cols-3 gap-4 ${MORE_CARDS}`}>
                                    {group.requests.map(request => (
                                        <RequestCard
                                            key={request.id}
                                            request={request}
                                            serverId={serverId}
                                            profiles={profilesFor(profilesMap[serverForRequest(servers, request.type)?.id ?? ''], request.type)}
                                            selectedProfile={selectedProfiles[request.id]}
                                            onSelectProfile={profileId => setSelectedProfiles(prev => ({ ...prev, [request.id]: profileId }))}
                                            onOpen={isReadingType(request.type) ? undefined : () => openRequest(request)}
                                            onApprove={() => handleApprove(request)}
                                            onDelete={() => handleDelete(request.id)}
                                        />
                                    ))}
                                </div>
                            </section>
                        ))}
                    </div>
                )}
            </div>
            {toast}
        </div>
    );
}
