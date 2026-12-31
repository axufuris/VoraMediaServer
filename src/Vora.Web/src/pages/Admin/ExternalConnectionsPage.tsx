import { useParams } from 'react-router-dom';
import WebhooksTab from '../../components/Admin/ExternalConnections/WebhooksTab';
import ApiDocsTab from '../../components/Admin/Integrations/ApiDocs/ApiDocsTab';
import ApiKeysTab from '../../components/Admin/Integrations/ApiKeysTab';
import OutgoingWebhooksTab from '../../components/Admin/Integrations/OutgoingWebhooksTab';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import { useAdminTabs } from '../../components/Admin/Shell/useAdminTabs';

const DESCRIPTIONS: Record<string, string> = {
    webhooks: 'Apps that tell Vora when files arrive or change, such as Radarr, Sonarr and Lidarr.',
    'outgoing-webhooks': 'Apps Vora tells when something happens, such as Discord or Home Assistant.',
    'api-keys': "Keys other apps use to reach this server's API.",
    'api-docs': 'What an app can ask this server for or tell it to do with an API key.',
};

export default function ExternalConnectionsPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const { active, tabs, redirect } = useAdminTabs('connections');
    if (redirect) return redirect;

    return (
        <div data-vora-page="">
            <PageHeader title="Webhooks & API Keys" description={DESCRIPTIONS[active]} tabs={tabs} />

            <div className={`px-8 max-md:px-4 pt-6 pb-10 ${active === 'api-docs' ? '' : 'max-w-6xl'}`}>
                {active === 'webhooks' && <WebhooksTab serverId={serverId} />}
                {active === 'outgoing-webhooks' && <OutgoingWebhooksTab serverId={serverId} />}
                {active === 'api-keys' && <ApiKeysTab serverId={serverId} />}
                {active === 'api-docs' && <ApiDocsTab key={serverId ?? ''} serverId={serverId} />}
            </div>
        </div>
    );
}
