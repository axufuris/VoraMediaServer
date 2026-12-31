import { useParams } from 'react-router-dom';
import { useNoticeModal } from '../../components/Admin/Primitives/NoticeModal';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import RequestServersTab from '../../components/Admin/Settings/RequestServersTab';

export default function RequestServersPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const { noticeModal, showModal } = useNoticeModal();

    return (
        <div data-vora-page="">
            <PageHeader title="Radarr & Sonarr" description="Where approved requests are sent, and where the Release Calendar gets its dates." />
            <div className="px-8 max-md:px-4 pt-6 pb-10 max-w-6xl mx-auto">
                <RequestServersTab serverId={serverId} showModal={showModal} />
            </div>
            {noticeModal}
        </div>
    );
}
