import { Navigate, useNavigate, useParams } from 'react-router-dom';
import WebhooksTab from '../../components/Admin/ExternalConnections/WebhooksTab';
import ApiKeysTab from '../../components/Admin/Integrations/ApiKeysTab';
import OutgoingWebhooksTab from '../../components/Admin/Integrations/OutgoingWebhooksTab';
import FeatureTabs from '../../components/Admin/Features/FeatureTabs';
import { useNoticeModal } from '../../components/Admin/Primitives/NoticeModal';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import RequestServersTab from '../../components/Admin/Settings/RequestServersTab';
import { resolveAdminPath } from '../../components/Admin/Shell/adminNavData';

type ExternalConnectionsTabKey = 'request-servers' | 'webhooks' | 'outgoing-webhooks' | 'api-keys';

const TABS: { key: ExternalConnectionsTabKey; label: string }[] = [
    { key: 'request-servers', label: 'Request Servers' },
    { key: 'webhooks', label: 'Incoming Webhooks' },
    { key: 'outgoing-webhooks', label: 'Outgoing Webhooks' },
    { key: 'api-keys', label: 'API Keys' },
];

const DEFAULT_TAB: ExternalConnectionsTabKey = 'request-servers';

const tabPath = (tab: ExternalConnectionsTabKey, serverId?: string) => resolveAdminPath(`/admin/external-connections/${tab}`, serverId);

const isTabKey = (value?: string): value is ExternalConnectionsTabKey => TABS.some(tab => tab.key === value);

export default function ExternalConnectionsPage() {
    const { serverId, tab } = useParams<{ serverId?: string; tab?: string }>();
    const navigate = useNavigate();
    const { noticeModal, showModal } = useNoticeModal();

    if (!isTabKey(tab)) {
        return <Navigate to={tabPath(DEFAULT_TAB, serverId)} replace />;
    }

    return (
        <div data-vora-page="">
            <PageHeader
                title="External Connections"
                description="The services Vora talks to: where requests are sent, the apps that tell Vora about new files, the apps Vora tells about events, and the keys other apps use for its API."
            />

            <div className="px-8 max-md:px-4 pt-2 pb-10 max-w-6xl mx-auto">
                <FeatureTabs
                    tabs={TABS}
                    activeKey={tab}
                    onChange={key => { if (isTabKey(key)) navigate(tabPath(key, serverId)); }}
                />

                {tab === 'request-servers' && (
                    <RequestServersTab serverId={serverId} showModal={showModal} />
                )}
                {tab === 'webhooks' && (
                    <WebhooksTab serverId={serverId} />
                )}
                {tab === 'outgoing-webhooks' && (
                    <OutgoingWebhooksTab serverId={serverId} />
                )}
                {tab === 'api-keys' && (
                    <ApiKeysTab serverId={serverId} />
                )}
            </div>

            {noticeModal}
        </div>
    );
}
