import { useState } from 'react';
import { serverVault } from '../../utils/serverVault';
import { useDialog } from '../../dialogs';
import { useFeatureFlags } from '../../hooks/useFeatureFlags';
import { StorageKeys } from '../../utils/storageKeys';
import PageHeader from '../../components/Client/Primitives/PageHeader';
import Tabs from '../../components/Client/Primitives/Tabs';
import TemplatesTab from './Settings/TemplatesTab';
import PlaybackTab from './Settings/PlaybackTab';
import ProvidersTab from './Settings/ProvidersTab';
import AccountTab from './Settings/AccountTab';
import ReadingAppsTab from './Settings/ReadingAppsTab';
import AboutTab from './Settings/AboutTab';

type SettingsTabKey = 'templates' | 'playback' | 'providers' | 'reading-apps' | 'account' | 'about';

export default function SettingsPage() {
    const dialog = useDialog();
    const { readerApps } = useFeatureFlags();
    const activeServer = serverVault.getActiveServer();
    const activeProfileId = activeServer?.profileId || '';
    const serverId = activeServer?.id;

    const [activeTab, setActiveTab] = useState<SettingsTabKey>('templates');

    const onSaved = () => {
        void dialog.alert({
            title: 'Settings saved',
            message: 'Your preferences have been updated.',
            tone: 'success',
        });
    };

    return (
        <div className="min-h-full pb-20">
            <PageHeader
                title="Settings"
                subtitle="Personalize Vora for this profile. Most changes save automatically."
            />

            <div className="px-8 max-md:px-4">
                <Tabs<SettingsTabKey>
                    tabs={[
                        { key: 'templates', label: 'Templates' },
                        { key: 'playback', label: 'Playback' },
                        { key: 'providers', label: 'Providers' },
                        ...(readerApps ? [{ key: 'reading-apps' as const, label: 'Reading apps' }] : []),
                        { key: 'account', label: 'Account' },
                        { key: 'about', label: 'About' },
                    ]}
                    active={activeTab}
                    onChange={setActiveTab}
                />
            </div>

            <div className="px-8 max-md:px-4 pt-6">
                {activeTab === 'templates' && <TemplatesTab />}
                {activeTab === 'playback' && <PlaybackTab activeProfileId={activeProfileId} serverId={serverId} onSaved={onSaved} />}
                {activeTab === 'providers' && <ProvidersTab activeProfileId={activeProfileId} serverId={serverId} onSaved={onSaved} />}
                {activeTab === 'reading-apps' && <ReadingAppsTab serverId={serverId} serverUrl={activeServer?.url || window.location.origin} profileName={localStorage.getItem(StorageKeys.profileName) || 'You'} />}
                {activeTab === 'account' && <AccountTab serverId={serverId} />}
                {activeTab === 'about' && <AboutTab />}
            </div>
        </div>
    );
}
