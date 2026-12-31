import { useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { apiClient } from '../../api/client';
import { useNoticeModal } from '../../components/Admin/Primitives/NoticeModal';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import MarkerSettings from '../../components/Admin/Settings/Server/MarkerSettings';
import ScanningSettings from '../../components/Admin/Settings/Server/ScanningSettings';
import ServerSettingsFormFrame from '../../components/Admin/Settings/Server/ServerSettingsFormFrame';
import ThumbnailSettings from '../../components/Admin/Settings/Server/ThumbnailSettings';
import { useServerSettingsForm } from '../../components/Admin/Settings/Server/useServerSettingsForm';
import { useAdminTabs } from '../../components/Admin/Shell/useAdminTabs';

const DESCRIPTIONS: Record<string, string> = {
    scans: 'When Vora looks for new files, and which folders it skips.',
    markers: 'How Vora finds intros and credits, so people can skip them.',
    thumbnails: 'Pictures on the seek bar, and subtitles prepared ahead of time.',
};

export default function ScanningPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const { active, tabs, redirect } = useAdminTabs('scanning');
    const [scanners, setScanners] = useState<{ id: string; name: string }[]>([]);
    const { noticeModal, showModal } = useNoticeModal();
    const { settings, ...form } = useServerSettingsForm(serverId, showModal);

    useEffect(() => {
        let cancelled = false;
        apiClient.get<{ id: string; name: string }[]>('/plugins/options?type=LocalScanner', { serverId })
            .then(res => { if (!cancelled) setScanners(res.data); })
            .catch(console.error);
        return () => { cancelled = true; };
    }, [serverId]);

    if (redirect) return redirect;

    return (
        <div data-vora-page="">
            <PageHeader title="Scanning & Analysis" description={DESCRIPTIONS[active]} tabs={tabs} />

            <div className="px-8 max-md:px-4 pt-6 pb-10 max-w-6xl mx-auto">
                {!settings ? <div className="vora-skeleton h-32" /> : (
                    <ServerSettingsFormFrame form={{ settings, ...form }}>
                        {active === 'scans' && <ScanningSettings settings={settings} patch={form.patch} serverId={serverId} showModal={showModal} scanners={scanners} />}
                        {active === 'markers' && <MarkerSettings settings={settings} patch={form.patch} serverId={serverId} showModal={showModal} />}
                        {active === 'thumbnails' && <ThumbnailSettings settings={settings} patch={form.patch} serverId={serverId} showModal={showModal} />}
                    </ServerSettingsFormFrame>
                )}
            </div>

            {noticeModal}
        </div>
    );
}
