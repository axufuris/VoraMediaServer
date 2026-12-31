import { useEffect, useState } from 'react';
import { Link, Navigate, useParams, useSearchParams } from 'react-router-dom';
import { systemSettingsAdminService, type HardwareCapabilities } from '../../api/System/systemSettingsAdminService';
import { useNoticeModal } from '../../components/Admin/Primitives/NoticeModal';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import EmailTab from '../../components/Admin/Settings/EmailTab';
import RemoteAccessTab from '../../components/Admin/Settings/RemoteAccessTab';
import GeneralSettings from '../../components/Admin/Settings/Server/GeneralSettings';
import PlaybackSettings from '../../components/Admin/Settings/Server/PlaybackSettings';
import ServerSettingsFormFrame from '../../components/Admin/Settings/Server/ServerSettingsFormFrame';
import { useServerSettingsForm } from '../../components/Admin/Settings/Server/useServerSettingsForm';
import ServerUpdateCard from '../../components/Admin/Settings/ServerUpdateCard';
import StorageTab from '../../components/Admin/Settings/StorageTab';
import { resolveAdminPath } from '../../components/Admin/Shell/adminNavData';
import { TAB_PAGES, tabPath } from '../../components/Admin/Shell/adminTabPages';
import { useAdminTabs } from '../../components/Admin/Shell/useAdminTabs';
import { buttonClass } from '../../components/Client/Primitives/controlClasses';

const DESCRIPTIONS: Record<string, string> = {
    general: "This server's name, language and time zone.",
    playback: 'How Vora picks, converts and sends video.',
    remote: 'Watching away from home, and the address people use to reach this server.',
    email: 'The account Vora sends invitations, password resets and request updates from.',
    storage: 'What Vora keeps on disk, and files it no longer needs.',
};

export default function SettingsPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const [searchParams] = useSearchParams();
    const { active, tabs, redirect } = useAdminTabs('settings');
    const [hardware, setHardware] = useState<HardwareCapabilities | null>(null);
    const { noticeModal, showModal } = useNoticeModal();
    const form = useServerSettingsForm(serverId, showModal);

    useEffect(() => {
        let cancelled = false;
        systemSettingsAdminService.getHardware(serverId)
            .then(data => { if (!cancelled) setHardware(data); })
            .catch(console.error);
        return () => { cancelled = true; };
    }, [serverId]);

    const asked = searchParams.get('tab');
    if (asked) return <Navigate to={tabPath(TAB_PAGES.settings, TAB_PAGES.settings.tabs.some(t => t.key === asked) ? asked : 'general', serverId)} replace />;
    if (redirect) return redirect;

    return (
        <div data-vora-page="">
            <PageHeader title="Settings" description={DESCRIPTIONS[active]} tabs={tabs} />

            <div className="px-8 max-md:px-4 pt-6 pb-10 max-w-6xl mx-auto space-y-6">
                {active === 'general' && <ServerUpdateCard serverId={serverId} />}

                {(active === 'general' || active === 'playback') && (
                    form.settings ? (
                        <ServerSettingsFormFrame form={form}>
                            {active === 'general'
                                ? <GeneralSettings settings={form.settings} patch={form.patch} serverId={serverId} showModal={showModal} />
                                : <PlaybackSettings settings={form.settings} patch={form.patch} serverId={serverId} showModal={showModal} hardware={hardware} />}
                        </ServerSettingsFormFrame>
                    ) : <div className="vora-skeleton h-32" />
                )}

                {active === 'general' && (
                    <section aria-labelledby="setup-guide-card-heading" className="vora-card flex flex-wrap items-center justify-between gap-4 p-5">
                        <div className="min-w-0">
                            <h2 id="setup-guide-card-heading" className="text-base font-semibold text-[var(--vora-text-primary)]">Setup guide</h2>
                            <p className="mt-0.5 max-w-2xl text-sm text-[var(--vora-text-muted)]">
                                Go through the main settings one step at a time: playback, remote access, sign-ups and email, plugins, AI and backups. Each step shows what the server has now.
                            </p>
                        </div>
                        <Link to={resolveAdminPath('/admin/setup', serverId)} className={buttonClass('secondary', 'md', 'shrink-0')}>Run setup guide</Link>
                    </section>
                )}

                {active === 'remote' && <RemoteAccessTab serverId={serverId} showModal={showModal} />}
                {active === 'email' && <EmailTab serverId={serverId} />}
                {active === 'storage' && <StorageTab serverId={serverId} />}
            </div>

            {noticeModal}
        </div>
    );
}
