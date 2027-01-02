import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { AxiosError, type AxiosResponse } from 'axios';
import SetupGuidePage from './SetupGuidePage';
import type { SetupGuideVM } from '../../../api/System/setupGuideService';
import type { ServerSettings, PluginSettingField } from '../../../api/System/systemSettingsAdminService';
import { DEFAULT_FEATURE_FLAGS, type FeatureFlagsVM } from '../../../api/System/featureFlagsService';
import type { PluginVM } from '../../../api/System/pluginAdminService';
import type { DiscoveryRowConfig } from '../../../api/Discovery/discoveryService';
import { aiFields, OPENAI_DEFAULTS } from '../../../components/Admin/Ai/aiTestFields';
import type { EmailSettings } from '../../../api/System/emailAdminService';
import type { RemoteAccessStatus, UpdateRemoteAccessRequest } from '../../../api/System/remoteAccessService';
import type { AdminTemplateVM } from '../../../api/System/clientTemplateService';
import type { RequestApprovalSettings } from '../../../api/Discovery/requestApprovalService';
import type { BackupSettingsVM } from '../../../api/System/backupsService';

const mocks = vi.hoisted(() => ({
    getGuide: vi.fn(),
    saveGuide: vi.fn(),
    getServerSettings: vi.fn(),
    updateServerSettings: vi.fn(),
    getPluginSettings: vi.fn(),
    updatePluginSettings: vi.fn(),
    testPluginConnection: vi.fn(),
    getFeatureFlags: vi.fn(),
    updateFeatureFlags: vi.fn(),
    getPlugins: vi.fn(),
    getAdminConfigs: vi.fn(),
    updateAdminConfigs: vi.fn(),
    updateRegistrationMode: vi.fn(),
    getEmailSettings: vi.fn(),
    updateEmailSettings: vi.fn(),
    sendTestEmail: vi.fn(),
    getRemoteStatus: vi.fn(),
    updateRemote: vi.fn(),
    getBackupSettings: vi.fn(),
    updateBackupSettings: vi.fn(),
    getAiStatus: vi.fn(),
    listAiModels: vi.fn(),
    getRequestServers: vi.fn(),
    getApproval: vi.fn(),
    saveApproval: vi.fn(),
    getAccessTemplates: vi.fn(),
    getClientTemplates: vi.fn(),
    getDefaultTemplate: vi.fn(),
    setDefaultTemplate: vi.fn(),
    getPlaylists: vi.fn(),
    getCatalog: vi.fn(),
    getReadAlong: vi.fn(),
    saveReadAlong: vi.fn(),
    confirm: vi.fn(),
}));

vi.mock('../../../api/System/setupGuideService', () => ({ setupGuideService: { get: mocks.getGuide, save: mocks.saveGuide } }));
vi.mock('../../../api/System/systemSettingsAdminService', () => ({
    systemSettingsAdminService: {
        getServerSettings: mocks.getServerSettings,
        updateServerSettings: mocks.updateServerSettings,
        getHardware: () => Promise.resolve({ devices: [{ id: '/dev/dri/renderD128', name: 'Intel GPU', vendor: 'Intel' }], detected: 'QuickSync', detectedDevice: '/dev/dri/renderD128', types: ['Auto', 'Nvidia', 'QuickSync', 'Vaapi', 'Rockchip', 'Off'] }),
        getPluginSettings: mocks.getPluginSettings,
        updatePluginSettings: mocks.updatePluginSettings,
        testPluginConnection: mocks.testPluginConnection,
        updateRegistrationMode: mocks.updateRegistrationMode,
    },
}));
vi.mock('../../../api/System/aiSettingsService', () => ({ aiSettingsService: { getStatus: mocks.getAiStatus, listModels: mocks.listAiModels } }));
vi.mock('../../../api/System/emailAdminService', () => ({ emailAdminService: { getSettings: mocks.getEmailSettings, updateSettings: mocks.updateEmailSettings, sendTest: mocks.sendTestEmail } }));
vi.mock('../../../api/System/remoteAccessService', () => ({ remoteAccessService: { getRemoteAccessStatus: mocks.getRemoteStatus, updateRemoteAccess: mocks.updateRemote } }));
vi.mock('../../../api/Auth/signInProvidersAdminService', () => ({ signInProvidersAdminService: { list: () => Promise.resolve([]) } }));
vi.mock('../../../api/System/backupsService', () => ({ backupsService: { getSettings: mocks.getBackupSettings, updateSettings: mocks.updateBackupSettings } }));
vi.mock('../../../api/System/featureFlagsService', async importOriginal => ({
    ...(await importOriginal<typeof import('../../../api/System/featureFlagsService')>()),
    featureFlagsService: { getFeatureFlags: mocks.getFeatureFlags, updateFeatureFlags: mocks.updateFeatureFlags },
}));
vi.mock('../../../api/System/pluginAdminService', () => ({ pluginAdminService: { getPlugins: mocks.getPlugins } }));
vi.mock('../../../api/Discovery/discoveryService', () => ({ discoveryService: { getAdminConfigs: mocks.getAdminConfigs, updateAdminConfigs: mocks.updateAdminConfigs } }));
vi.mock('../../../api/Discovery/requestAdminService', () => ({ requestAdminService: { getServers: mocks.getRequestServers, getProviderOptions: () => Promise.resolve([]), saveServer: () => Promise.resolve() } }));
vi.mock('../../../api/Discovery/requestApprovalService', () => ({ requestApprovalService: { getSettings: mocks.getApproval, saveSettings: mocks.saveApproval } }));
vi.mock('../../../api/Users/accessTemplateService', () => ({ accessTemplateService: { list: mocks.getAccessTemplates } }));
vi.mock('../../../api/System/clientTemplateService', () => ({ clientTemplateService: { getAdminTemplates: mocks.getClientTemplates, getDefault: mocks.getDefaultTemplate, setDefault: mocks.setDefaultTemplate } }));
vi.mock('../../../api/Iptv/iptvAdminService', () => ({ iptvAdminService: { getPlaylists: mocks.getPlaylists } }));
vi.mock('../../../api/Iptv/iptvEpgAdminService', () => ({ iptvEpgAdminService: { getSources: () => Promise.resolve([]) } }));
vi.mock('../../../api/Books/readAlongService', () => ({ readAlongService: { getOverview: mocks.getReadAlong, saveSettings: mocks.saveReadAlong } }));
vi.mock('../../../api/Podcasts/podcastService', () => ({ podcastService: { getCatalog: mocks.getCatalog } }));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: () => Promise.resolve(), prompt: () => Promise.resolve(null) }) }));

const guide = (overrides: Partial<SetupGuideVM> = {}): SetupGuideVM => ({
    status: 'InProgress', step: 'welcome', moviesAndShows: true, music: true, liveTv: false, internetRadio: false, podcasts: false, homeVideos: false, ebooks: false, audiobooks: false, comics: false, ...overrides,
});

const settings = { serverName: 'Vora QA', metadataLanguage: 'eng', scheduleTimeZone: '', streamingProfile: 1, useHardwareAcceleration: true, useHardwareEncoding: true, hardwareAccelerationType: 'Auto', hardwareTranscodingDevice: 'Auto', runDetections: 0, detectionScheduleTime: '03:00', analyzeUseHardwareDecode: true, videoThumbnailGeneration: 0, videoThumbnailScheduleTime: '04:00', videoThumbnailUseHardwareDecode: true, enableAiMusicPlaylists: false, registrationMode: 2, preExtractSubtitlesOnScan: true, enableNightlyScan: false, nightlyScanTime: '02:00', internetUploadSpeedMbps: 0, maxRemoteStreamBitrateMbps: 0 } as ServerSettings;

const email: EmailSettings = { emailEnabled: false, smtpHost: null, smtpPort: 587, smtpUseStartTls: true, smtpUseImplicitSsl: false, smtpUsername: null, smtpPasswordIsSet: false, smtpFromAddress: null, smtpFromDisplayName: null, emailPublicBaseUrl: null };

const remote: RemoteAccessStatus = { isEnabled: false, upnpSupported: false, localIp: '192.168.1.20', localPort: 8080, publicIp: '203.0.113.5', publicPort: 32080, manuallySpecifyPort: false, externalUrl: null, reachable: false, accessUrl: '', errorMessage: '' };

const backups: BackupSettingsVM = { autoBackupEnabled: false, cadence: 'Daily', hour: 3, minute: 0, dayOfWeek: 'Sunday', dayOfMonth: 1, maxToKeep: 10, effectiveDirectory: '/app/data/backups', availableSections: [] };

const approval = { mode: 'Manual', rules: {}, defaultMode: 'Manual', recommendedMode: 'Conditional', recommended: {}, recommendedReasons: {}, seriesTypes: [], genres: [], statuses: [] } as unknown as RequestApprovalSettings;

const template = (id: string, name: string, sharing = { everyone: false, accountIds: [], profileIds: [] }): AdminTemplateVM => ({
    template: { id, name, version: '1', isBuiltIn: id.startsWith('vora-') }, canEdit: false, sharing, warnings: [], manifest: null,
});

const plugin = (id: string, requiresConfiguration = true): PluginVM => ({
    id, name: id, version: '1', description: '', isSystemPlugin: true, type: 'Metadata', hasSettings: true, isAiPlugin: false, isEnabled: true, requiresConfiguration, supportsConnectionTest: true,
});

const field = (key: string, label: string, value = ''): PluginSettingField => ({ key, label, type: key === 'api_key' ? 'password' : 'text', description: `How to get the ${label}.`, value, placeholder: '', required: key === 'api_key', options: [] });

const renderGuide = (path = '/admin/setup') => render(
    <MemoryRouter initialEntries={[path]}>
        <Routes>
            <Route path="/admin/setup" element={<SetupGuidePage />} />
            <Route path="/admin" element={<div>Dashboard page</div>} />
            <Route path="/admin/libraries/new" element={<div>Add library page</div>} />
        </Routes>
    </MemoryRouter>,
);

describe('SetupGuidePage', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(m => m.mockReset());
        sessionStorage.clear();
        mocks.saveGuide.mockImplementation((g: SetupGuideVM) => Promise.resolve(g));
        mocks.getServerSettings.mockResolvedValue({ ...settings });
        mocks.updateServerSettings.mockResolvedValue(undefined);
        mocks.getFeatureFlags.mockResolvedValue({ ...DEFAULT_FEATURE_FLAGS });
        mocks.updateFeatureFlags.mockResolvedValue(undefined);
        mocks.getPlugins.mockResolvedValue([plugin('tmdb_metadata'), plugin('tvdb_metadata'), plugin('omdb_imdb')]);
        mocks.getAdminConfigs.mockResolvedValue([]);
        mocks.updatePluginSettings.mockResolvedValue(undefined);
        mocks.testPluginConnection.mockResolvedValue({ success: true, message: 'TMDB accepted the API key.' });
        mocks.getPluginSettings.mockImplementation((id: string) => Promise.resolve(
            id === 'tvdb_metadata' ? [field('api_key', 'TVDB API Key'), field('subscriber_pin', 'TVDB Subscriber PIN')] : [field('api_key', `${id} key`)]
        ));
        mocks.updateRegistrationMode.mockResolvedValue(undefined);
        mocks.getEmailSettings.mockResolvedValue({ ...email });
        mocks.updateEmailSettings.mockResolvedValue(undefined);
        mocks.getRemoteStatus.mockResolvedValue({ ...remote });
        mocks.updateRemote.mockImplementation((request: UpdateRemoteAccessRequest) => Promise.resolve({ ...remote, ...request, reachable: true }));
        mocks.getBackupSettings.mockResolvedValue({ ...backups });
        mocks.getReadAlong.mockResolvedValue({ isOn: false, canListen: true, model: 'base' });
        mocks.saveReadAlong.mockImplementation((isOn: boolean, model: string) => Promise.resolve({ isOn, model, canListen: true }));
        mocks.updateBackupSettings.mockImplementation((saved: BackupSettingsVM) => Promise.resolve(saved));
        mocks.getAiStatus.mockResolvedValue({ configured: false, embeddings: false, isOpenAi: true, host: 'api.openai.com' });
        mocks.getRequestServers.mockResolvedValue([]);
        mocks.getApproval.mockResolvedValue(approval);
        mocks.saveApproval.mockImplementation((mode: string) => Promise.resolve({ ...approval, mode }));
        mocks.getAccessTemplates.mockResolvedValue([]);
        mocks.getClientTemplates.mockResolvedValue([template('vora-cinema', 'Vora Cinema'), template('vora-aurora', 'Vora Aurora'), template('mine', 'Only mine')]);
        mocks.getDefaultTemplate.mockResolvedValue('vora-cinema');
        mocks.setDefaultTemplate.mockResolvedValue(undefined);
        mocks.getPlaylists.mockResolvedValue([]);
        mocks.getCatalog.mockResolvedValue([]);
        mocks.listAiModels.mockResolvedValue({ chatModels: [], embeddingModels: [], error: null });
    });

    const renderAiStep = (saved: Record<string, string> = {}) => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'ai' }));
        mocks.getPlugins.mockResolvedValue([plugin('openai_recommendations', false)]);
        mocks.getPluginSettings.mockResolvedValue(aiFields(saved));
        renderGuide();
    };

    const openAiStep = async () => {
        renderAiStep();
        await screen.findByLabelText('Server address');
    };

    it('starts a new guide, shows what the server has now, and saves each step', async () => {
        mocks.getGuide.mockResolvedValue(guide({ status: 'NotStarted', step: null }));
        renderGuide();

        await waitFor(() => expect(mocks.saveGuide).toHaveBeenCalledWith(expect.objectContaining({ status: 'InProgress', step: 'welcome' }), undefined));
        fireEvent.click(await screen.findByRole('button', { name: 'Start →' }));

        const name = await screen.findByLabelText('Server name');
        expect(name).toHaveValue('Vora QA');
        fireEvent.change(name, { target: { value: 'Living Room' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updateServerSettings).toHaveBeenCalledWith(expect.objectContaining({ serverName: 'Living Room', useHardwareAcceleration: true }), undefined));
        expect(mocks.saveGuide).toHaveBeenLastCalledWith(expect.objectContaining({ step: 'playback', status: 'InProgress' }), undefined);
        expect(await screen.findByRole('heading', { name: 'Playback' })).toBeInTheDocument();
    });

    it('reads the times again after another server time zone is saved, so the old ones are not sent back as set', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'server' }));
        renderGuide();

        fireEvent.change(await screen.findByLabelText('Server time zone'), { target: { value: 'Asia/Tokyo' } });
        mocks.getServerSettings.mockResolvedValue({ ...settings, scheduleTimeZone: 'Asia/Tokyo', nightlyScanTime: '11:00' });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));
        await screen.findByRole('heading', { name: 'Playback' });
        fireEvent.click(screen.getAllByRole('switch')[0]);
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updateServerSettings).toHaveBeenLastCalledWith(expect.objectContaining({ nightlyScanTime: '11:00' }), undefined));
    });

    it('opens where the admin left off', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'ratings' }));
        renderGuide();

        expect(await screen.findByRole('heading', { name: 'Ratings' })).toBeInTheDocument();
        expect(screen.getByText(/Vora stops for the day when they run out/)).toBeInTheDocument();
        expect(screen.getByText(/one lookup fills both Rotten Tomatoes scores/)).toBeInTheDocument();
    });

    it('tells the admin the Requests step can be skipped and where the servers are later, without leaving the guide', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'requests' }));
        renderGuide();

        expect(await screen.findByRole('heading', { name: 'Requests' })).toBeInTheDocument();
        expect(screen.getByText(/you can connect them later under Requests → Request Servers\./)).toBeInTheDocument();
        expect(screen.queryByText(/System Settings → Request Servers/)).not.toBeInTheDocument();
        expect(await screen.findByLabelText('Address', { selector: '#setup-radarr-host' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Skip this step' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Save and continue →' })).toBeInTheDocument();
        expect(localStorage.getItem('admin_settings_tab_global')).toBeNull();
    });

    it('builds the remaining sections from what the admin will put on the server', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'content' }));
        renderGuide();

        fireEvent.click(await screen.findByRole('button', { name: /^Live TV/ }));
        fireEvent.click(screen.getByRole('button', { name: /^Music/, pressed: true }));

        const rail = screen.getByRole('complementary', { name: 'Setup steps' });
        expect(rail).toHaveTextContent('Live TV');
        expect(rail).not.toHaveTextContent('Music info');

        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));
        await waitFor(() => expect(mocks.updateFeatureFlags).toHaveBeenCalledWith(expect.objectContaining<Partial<FeatureFlagsVM>>({ liveTvEnabled: true }), undefined));
        expect(mocks.saveGuide).toHaveBeenLastCalledWith(expect.objectContaining({ liveTv: true, music: false, step: 'scanning' }), undefined);
    });

    it('saves a key that was typed but not saved when the admin moves on', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'metadata' }));
        renderGuide();

        fireEvent.change(await screen.findByLabelText('tmdb_metadata key'), { target: { value: 'abc123' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updatePluginSettings).toHaveBeenCalledWith('tmdb_metadata', { api_key: 'abc123', is_enabled: 'true' }, undefined));
        expect(await screen.findByRole('heading', { name: 'Artwork' })).toBeInTheDocument();
    });

    it('leaves Discover out when only books have rows', async () => {
        mocks.getAdminConfigs.mockResolvedValue([{ id: '1', rowId: 'new', providerId: 'openlibrary_discovery', name: 'New books', orderIndex: 0, isEnabled: true, section: 'EBook' }]);
        mocks.getGuide.mockResolvedValue(guide({ step: 'discover' }));
        renderGuide();

        await screen.findAllByRole('button', { name: /continue/i });
        expect(screen.queryByRole('heading', { name: 'Discover' })).not.toBeInTheDocument();
    });

    it('adds Discover once a plugin offers rows', async () => {
        const rows: DiscoveryRowConfig[] = [{ id: '1', rowId: 'movie_popular', providerId: 'tmdb_discovery', name: 'Popular Movies', providerName: 'TMDB', orderIndex: 0, isEnabled: false }];
        mocks.getAdminConfigs.mockResolvedValue(rows);
        mocks.getGuide.mockResolvedValue(guide({ step: 'discover' }));
        renderGuide();

        expect(await screen.findByRole('heading', { name: 'Discover' })).toBeInTheDocument();
        fireEvent.click(screen.getByRole('switch', { name: 'Show Popular Movies' }));
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updateAdminConfigs).toHaveBeenCalledWith([expect.objectContaining({ rowId: 'movie_popular', isEnabled: true })], undefined));
    });

    it('asks before skipping, then never opens by itself again', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'server' }));
        mocks.confirm.mockResolvedValue(true);
        renderGuide();

        fireEvent.click(await screen.findByRole('button', { name: 'Skip setup' }));

        expect(await screen.findByText('Dashboard page')).toBeInTheDocument();
        expect(mocks.saveGuide).toHaveBeenLastCalledWith(expect.objectContaining({ status: 'Skipped' }), undefined);
    });

    it('stays put when the admin backs out of skipping', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'server' }));
        mocks.confirm.mockResolvedValue(false);
        renderGuide();

        fireEvent.click(await screen.findByRole('button', { name: 'Skip setup' }));

        await waitFor(() => expect(mocks.confirm).toHaveBeenCalled());
        expect(screen.getByRole('heading', { name: 'Your server' })).toBeInTheDocument();
        expect(mocks.saveGuide).not.toHaveBeenCalledWith(expect.objectContaining({ status: 'Skipped' }), undefined);
    });

    it('finishes by marking the guide complete and opening Add library', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'done' }));
        renderGuide();

        expect(await screen.findByRole('heading', { name: 'The groundwork is set' })).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Add your first library →' }));

        expect(await screen.findByText('Add library page')).toBeInTheDocument();
        expect(mocks.saveGuide).toHaveBeenLastCalledWith(expect.objectContaining({ status: 'Completed', step: 'done' }), undefined);
    });

    it('offers the ListenBrainz token for song and album popularity and saves it on the way on, leaving Last.fm alone', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'lastfm' }));
        mocks.getPlugins.mockResolvedValue([plugin('listenbrainz_listening', false), plugin('musicbrainz_metadata', false), plugin('lastfm_listening')]);
        mocks.getPluginSettings.mockImplementation((id: string) => Promise.resolve(
            id === 'listenbrainz_listening' ? [field('read_token', 'ListenBrainz user token (optional)')] : [field('api_key', `${id} key`), field('api_secret', `${id} secret`)]
        ));
        renderGuide();

        expect(await screen.findByRole('heading', { name: 'Music info' })).toBeInTheDocument();
        expect(screen.getByText(/A ListenBrainz token adds the artist's top songs and albums/)).toBeInTheDocument();
        fireEvent.change(await screen.findByLabelText('ListenBrainz user token (optional)'), { target: { value: 'lb-token' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updatePluginSettings).toHaveBeenCalledWith('listenbrainz_listening', { read_token: 'lb-token', is_enabled: 'true' }, undefined));
        expect(mocks.updatePluginSettings).not.toHaveBeenCalledWith('lastfm_listening', expect.anything(), undefined);
        expect(await screen.findByRole('heading', { name: 'Lyrics' })).toBeInTheDocument();
    });

    it('shows lyrics as off when no lyrics source is on, and points at New Profile Defaults', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'done' }));
        mocks.getPlugins.mockResolvedValue([plugin('listenbrainz_listening', false), { ...plugin('lrclib_lyrics', false), isEnabled: false }]);
        renderGuide();

        expect(await screen.findByRole('heading', { name: 'The groundwork is set' })).toBeInTheDocument();
        expect(screen.getByText('Lyrics', { selector: 'li > b' }).closest('li')).toHaveTextContent('Off');
        expect(screen.getByText('Music info', { selector: 'li > b' }).closest('li')).toHaveTextContent('Set up');
        expect(screen.getByRole('link', { name: 'New Profile Defaults' })).toHaveAttribute('href', '/admin/client-defaults');
    });

    it('saves the address of a reverse proxy as the remote access URL', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'remote' }));
        renderGuide();

        fireEvent.click(await screen.findByRole('radio', { name: /Reverse proxy or tunnel/ }));
        fireEvent.change(screen.getByLabelText('Public address'), { target: { value: 'vora.example.com/' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updateRemote).toHaveBeenCalledWith(expect.objectContaining({ isEnabled: true, externalUrl: 'https://vora.example.com' }), undefined));
        expect(await screen.findByRole('heading', { name: 'Sign-ups' })).toBeInTheDocument();
    });

    it("stays on remote access when the address can't be used", async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'remote' }));
        renderGuide();

        fireEvent.click(await screen.findByRole('radio', { name: /Reverse proxy or tunnel/ }));
        fireEvent.change(screen.getByLabelText('Public address'), { target: { value: 'not a url' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        expect(await screen.findByRole('alert')).toHaveTextContent('Enter the full web address');
        expect(mocks.updateRemote).not.toHaveBeenCalled();
        expect(screen.getByRole('heading', { name: 'Remote access' })).toBeInTheDocument();
    });

    it("explains a Tailscale address the server can't test from inside its container", async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'remote' }));
        mocks.updateRemote.mockImplementation((request: UpdateRemoteAccessRequest) => Promise.resolve({
            ...remote, ...request, reachable: false,
            reachabilityProblem: 'mediaserver.tail5af919.ts.net resolves to 100.101.102.103 inside the server.',
        }));
        renderGuide();

        fireEvent.click(await screen.findByRole('radio', { name: /Reverse proxy or tunnel/ }));
        fireEvent.change(screen.getByLabelText('Public address'), { target: { value: 'mediaserver.tail5af919.ts.net' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and check' }));

        const note = await screen.findByRole('status');
        expect(note).toHaveTextContent("Saved. Vora can't open https://mediaserver.tail5af919.ts.net from inside its own Docker container");
        expect(note).toHaveTextContent('Tailscale Funnel');
        expect(note).toHaveTextContent('What the server saw: mediaserver.tail5af919.ts.net resolves to 100.101.102.103 inside the server.');
    });

    it("shows the server's reason when the address can't be saved", async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'remote' }));
        mocks.updateRemote.mockRejectedValue(new AxiosError('Request failed', '500', undefined, undefined, { status: 500, data: { title: 'Server error', detail: 'The database is not available.' } } as AxiosResponse));
        renderGuide();

        fireEvent.click(await screen.findByRole('radio', { name: /Reverse proxy or tunnel/ }));
        fireEvent.change(screen.getByLabelText('Public address'), { target: { value: 'vora.example.com' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and check' }));

        expect(await screen.findByRole('alert')).toHaveTextContent("Couldn't save the address: The database is not available.");
    });

    it('adds the email step for invitations and saves the sign-up mode', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'signup' }));
        renderGuide();

        await screen.findByRole('heading', { name: 'Sign-ups' });
        const rail = screen.getByRole('complementary', { name: 'Setup steps' });
        expect(rail).not.toHaveTextContent('Email');

        fireEvent.click(screen.getByRole('radio', { name: /Email invitation/ }));
        expect(rail).toHaveTextContent('Email');
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updateRegistrationMode).toHaveBeenCalledWith(3, undefined));
        expect(await screen.findByRole('heading', { name: 'Sign-in' })).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));
        expect(await screen.findByRole('heading', { name: 'Email' })).toBeInTheDocument();
    });

    it('offers the email step with the other sign-up modes too', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'signup' }));
        renderGuide();

        fireEvent.click(await screen.findByRole('switch', { name: 'Set up email too' }));

        expect(screen.getByRole('complementary', { name: 'Setup steps' })).toHaveTextContent('Email');
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));
        expect(await screen.findByRole('heading', { name: 'Sign-in' })).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));
        expect(await screen.findByRole('heading', { name: 'Email' })).toBeInTheDocument();
        expect(mocks.updateRegistrationMode).not.toHaveBeenCalled();
    });

    it("fills in the provider's server, and leaves the address for links to Remote access", async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'email' }));
        mocks.getServerSettings.mockResolvedValue({ ...settings, registrationMode: 3 });
        mocks.getRemoteStatus.mockResolvedValue({ ...remote, isEnabled: true, externalUrl: 'https://vora.example.com' });
        renderGuide();

        expect(await screen.findByLabelText('Another address for links in emails (optional)')).toHaveValue('');
        expect(screen.getByText(/open https:\/\/vora\.example\.com, from Remote Access/)).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Gmail' }));
        fireEvent.click(screen.getByRole('button', { name: 'Fill in server settings' }));
        expect(screen.getByLabelText('SMTP server')).toHaveValue('smtp.gmail.com');
        fireEvent.change(screen.getByLabelText('Username'), { target: { value: 'vora@example.com' } });
        fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'example-password' } });
        fireEvent.change(screen.getByLabelText('From address'), { target: { value: 'vora@example.com' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updateEmailSettings).toHaveBeenCalledWith(expect.objectContaining({
            emailEnabled: true,
            smtpHost: 'smtp.gmail.com',
            smtpPort: 587,
            smtpUseStartTls: true,
            smtpUseImplicitSsl: false,
            smtpUsername: 'vora@example.com',
            newSmtpPassword: 'example-password',
            smtpFromAddress: 'vora@example.com',
            emailPublicBaseUrl: null,
        }), undefined));
    });

    it('needs an SMTP server before moving on with email turned on', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'email' }));
        mocks.getServerSettings.mockResolvedValue({ ...settings, registrationMode: 3 });
        renderGuide();

        fireEvent.change(await screen.findByLabelText('From address'), { target: { value: 'me@example.com' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        expect(await screen.findByRole('alert')).toHaveTextContent("Enter your email provider's SMTP server");
        expect(mocks.updateEmailSettings).not.toHaveBeenCalled();
    });

    it('turns on scheduled backups', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'backups' }));
        renderGuide();

        fireEvent.click(await screen.findByRole('switch', { name: 'Back up automatically' }));
        fireEvent.change(screen.getByLabelText('At'), { target: { value: '02:30' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updateBackupSettings).toHaveBeenCalledWith(expect.objectContaining({ autoBackupEnabled: true, cadence: 'Daily', hour: 2, minute: 30 }), undefined));
        expect(await screen.findByRole('heading', { name: 'The groundwork is set' })).toBeInTheDocument();
    });

    it('sets up OpenAI from the AI step with only a key, on the models it defaults to', async () => {
        await openAiStep();
        mocks.testPluginConnection.mockResolvedValue({ success: true, message: 'OpenAI accepted the API key.' });

        expect(screen.getByText('Not set up')).toBeInTheDocument();
        fireEvent.change(screen.getByLabelText('API key'), { target: { value: 'sk-test' } });
        mocks.getAiStatus.mockResolvedValue({ configured: true, embeddings: true, isOpenAi: true, host: 'api.openai.com' });
        fireEvent.click(screen.getByRole('button', { name: 'Save & test' }));

        await waitFor(() => expect(mocks.updatePluginSettings).toHaveBeenCalledWith('openai_recommendations', { ...OPENAI_DEFAULTS, api_key: 'sk-test', is_enabled: 'true' }, undefined));
        expect(await screen.findByText('OpenAI accepted the API key.')).toBeInTheDocument();
        expect(screen.getByText('Connected')).toBeInTheDocument();
        expect(mocks.testPluginConnection).toHaveBeenCalledWith('openai_recommendations', expect.objectContaining({ api_key: 'sk-test', base_url: 'https://api.openai.com/v1' }), undefined);
    });

    it('sets up a model the admin runs themselves, with no key', async () => {
        await openAiStep();
        mocks.testPluginConnection.mockResolvedValue({ success: true, message: 'Connected. No embedding model is chosen, so recommendations and AI playlists stay off.' });

        fireEvent.click(screen.getByRole('button', { name: 'Ollama' }));
        fireEvent.change(screen.getByRole('textbox', { name: 'Recommendations' }), { target: { value: 'llama3.1' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save & test' }));

        await waitFor(() => expect(mocks.updatePluginSettings).toHaveBeenCalledWith('openai_recommendations', {
            ...OPENAI_DEFAULTS,
            base_url: 'http://host.docker.internal:11434/v1',
            chat_model: 'llama3.1',
            collections_model: '',
            music_playlists_model: '',
            embedding_model: '',
            is_enabled: 'true',
        }, undefined));
        expect(await screen.findByText(/No embedding model is chosen/)).toBeInTheDocument();
    });

    it('shows a server that already has AI set up where it is pointed, and lets it be changed', async () => {
        mocks.getAiStatus.mockResolvedValue({ configured: true, embeddings: true, isOpenAi: false, host: 'host.docker.internal:11434' });
        renderAiStep({ base_url: 'http://host.docker.internal:11434/v1', chat_model: 'llama3.1' });

        expect(await screen.findByText('AI is set up and using the server at host.docker.internal:11434.')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Change' }));

        expect(await screen.findByLabelText('Server address')).toHaveValue('http://host.docker.internal:11434/v1');
    });

    it('moves past the AI step without saving when nothing was filled in', async () => {
        await openAiStep();

        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        expect(await screen.findByRole('heading', { name: 'Backups' })).toBeInTheDocument();
        expect(mocks.updatePluginSettings).not.toHaveBeenCalled();
    });

    it('stays on an AI step that was started and not finished, and says what is missing', async () => {
        await openAiStep();

        fireEvent.click(screen.getByRole('button', { name: 'LM Studio' }));
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        expect(await screen.findByRole('alert')).toHaveTextContent('Choose a model for recommendations first. Load the models the server has, or type its name. To leave AI for later, use "Skip this step".');
        expect(screen.getByRole('heading', { name: 'AI features' })).toBeInTheDocument();
        expect(mocks.updatePluginSettings).not.toHaveBeenCalled();
    });

    it('asks for the key when OpenAI was touched without one', async () => {
        await openAiStep();

        fireEvent.change(screen.getByLabelText('Monthly token limit'), { target: { value: '500000' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        expect(await screen.findByRole('alert')).toHaveTextContent('Paste the API key first.');
        expect(mocks.updatePluginSettings).not.toHaveBeenCalled();
    });

    it('leaves a half-filled AI step behind when it is skipped', async () => {
        await openAiStep();

        fireEvent.click(screen.getByRole('button', { name: 'LM Studio' }));
        fireEvent.click(screen.getByRole('button', { name: 'Skip this step' }));

        expect(await screen.findByRole('heading', { name: 'Backups' })).toBeInTheDocument();
        expect(mocks.updatePluginSettings).not.toHaveBeenCalled();
    });

    it('saves a filled-in AI step on the way to the next one', async () => {
        await openAiStep();

        fireEvent.change(screen.getByLabelText('API key'), { target: { value: 'sk-test' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updatePluginSettings).toHaveBeenCalledWith('openai_recommendations', expect.objectContaining({ api_key: 'sk-test', is_enabled: 'true' }), undefined));
        expect(await screen.findByRole('heading', { name: 'Backups' })).toBeInTheDocument();
    });

    it('reads whether AI is set up from the server on the last step, not from a key', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'done' }));
        mocks.getAiStatus.mockResolvedValue({ configured: true, embeddings: false, isOpenAi: false, host: 'host.docker.internal:11434' });
        renderGuide();

        await screen.findByRole('heading', { name: 'The groundwork is set' });

        await waitFor(() => expect(mocks.getAiStatus).toHaveBeenCalledWith(undefined));
        expect(mocks.getPluginSettings).not.toHaveBeenCalledWith('openai_recommendations', undefined);
    });

    const doneRow = (title: string) => screen.getByText(title, { selector: 'li > b' }).closest('li');
    const railStep = (name: RegExp) => screen.getByRole('button', { name });

    it('says what is really set up on the last step', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'done', liveTv: true, podcasts: true }));
        mocks.getFeatureFlags.mockResolvedValue({ ...DEFAULT_FEATURE_FLAGS, liveTvEnabled: true, podcasts: true });
        mocks.getPlugins.mockResolvedValue([plugin('mdblist_collection_sync', false)]);
        mocks.getCatalog.mockResolvedValue([{ showId: 'p1' }]);
        mocks.getRequestServers.mockResolvedValue([{ id: 'r1', isEnabled: true }]);
        renderGuide();

        await screen.findByRole('heading', { name: 'The groundwork is set' });
        await waitFor(() => expect(doneRow('Podcasts')).toHaveTextContent('Set up'));
        expect(doneRow('Requests')).toHaveTextContent('Set up');
        expect(doneRow('Live TV')).toHaveTextContent('No channels yet');
        expect(doneRow('Ratings')).toHaveTextContent('Set up');
        expect(doneRow('Metadata')).toHaveTextContent('Skipped');
        expect(doneRow('New files')).toHaveTextContent('No nightly scan');
        expect(doneRow('Sign-in')).toHaveTextContent('Passwords only');
        expect(screen.getByRole('link', { name: 'account settings' })).toHaveAttribute('href', '/account');
        expect(screen.getByRole('link', { name: 'Restore it' })).toHaveAttribute('href', '/admin/backups');
    });

    it('ticks only the steps that are set up', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'metadata' }));
        renderGuide();

        await screen.findByRole('heading', { name: 'Metadata' });
        expect(railStep(/^Your server/)).toHaveAccessibleName('Your server (set up)');
        expect(railStep(/^Sign-ups/)).toHaveAccessibleName('Sign-ups (set up)');
        expect(railStep(/^Remote access/)).toHaveAccessibleName('Remote access (not set up)');

        fireEvent.click(screen.getByRole('button', { name: 'Skip this step' }));
        await screen.findByRole('heading', { name: 'Artwork' });
        expect(railStep(/^Metadata/)).toHaveAccessibleName('Metadata (not set up)');
    });

    it('does not call remote access set up while nobody can reach the server from outside', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'done' }));
        mocks.getRemoteStatus.mockResolvedValue({ ...remote, isEnabled: true });
        renderGuide();

        await screen.findByRole('heading', { name: 'The groundwork is set' });
        expect(doneRow('Remote access')).toHaveTextContent('Home only');
    });

    it('turns on the nightly scan', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'scanning' }));
        renderGuide();

        fireEvent.click(await screen.findByRole('switch', { name: 'Scan every library once a night' }));
        fireEvent.change(screen.getByLabelText('Every night at'), { target: { value: '04:15' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updateServerSettings).toHaveBeenCalledWith(expect.objectContaining({ enableNightlyScan: true, nightlyScanTime: '04:15' }), undefined));
    });

    it('sets the look every app starts with, from templates everyone can use', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'look' }));
        renderGuide();

        expect(await screen.findByRole('radio', { name: /Vora Cinema/ })).toBeChecked();
        expect(screen.queryByRole('radio', { name: /Only mine/ })).not.toBeInTheDocument();
        fireEvent.click(screen.getByRole('radio', { name: /Vora Aurora/ }));
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.setDefaultTemplate).toHaveBeenCalledWith('vora-aurora', undefined));
        expect(await screen.findByRole('heading', { name: 'Remote access' })).toBeInTheDocument();
    });

    it('asks for the internet speed only when the server is used away from home', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'remote' }));
        renderGuide();

        await screen.findByRole('radio', { name: /Only at home/ });
        expect(screen.queryByLabelText('Upload speed (Mbps)')).not.toBeInTheDocument();
        fireEvent.click(screen.getByRole('radio', { name: /Open a port on my router/ }));
        fireEvent.change(screen.getByLabelText('Upload speed (Mbps)'), { target: { value: '40' } });
        fireEvent.change(screen.getByLabelText('Most each stream may use'), { target: { value: '8' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.updateServerSettings).toHaveBeenCalledWith(expect.objectContaining({ internetUploadSpeedMbps: 40, maxRemoteStreamBitrateMbps: 8 }), undefined));
    });

    it('says what new accounts can use', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'signup' }));
        renderGuide();
        expect(await screen.findByText(/^New accounts get every library, Discover/)).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Open access templates' })).toHaveAttribute('href', '/admin/users/templates');
    });

    it('saves how requests are approved', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'requests' }));
        renderGuide();

        fireEvent.click(await screen.findByRole('radio', { name: /^Conditional/ }));
        fireEvent.click(screen.getByRole('button', { name: 'Save and continue →' }));

        await waitFor(() => expect(mocks.saveApproval).toHaveBeenCalledWith('Conditional', {}, undefined));
    });

    it('offers the Fanart.tv key on a music-only server', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'lastfm', moviesAndShows: false }));
        renderGuide();

        expect(await screen.findByLabelText('fanart_artwork key')).toBeInTheDocument();
    });

    it('remembers this session so the pop-up does not follow the admin out of the guide', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'server' }));
        renderGuide();

        await screen.findByRole('heading', { name: 'Your server' });
        expect(sessionStorage.getItem('setup_guide_prompted_local')).toBe('true');
    });

    it('picks books and comics and saves the answer without turning anything on', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'content' }));
        renderGuide();
        fireEvent.click(await screen.findByRole('button', { name: /^E-books/ }));
        fireEvent.click(screen.getByRole('button', { name: /^Audiobooks/ }));
        fireEvent.click(screen.getByRole('button', { name: /Save and continue/ }));
        await waitFor(() => expect(mocks.saveGuide).toHaveBeenCalledWith(expect.objectContaining({ ebooks: true, audiobooks: true, comics: false }), undefined));
        expect(mocks.updateFeatureFlags).not.toHaveBeenCalled();
        expect(mocks.saveReadAlong).not.toHaveBeenCalled();
    });

    it('saves the Audible store only when it was changed', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'books', audiobooks: true }));
        mocks.getPlugins.mockResolvedValue([plugin('openlibrary_books', false), plugin('audnexus_books', false)]);
        mocks.getPluginSettings.mockResolvedValue([field('region', 'Audible region')]);
        renderGuide();
        const store = await screen.findByLabelText('Audible store');
        await waitFor(() => expect(store).toBeEnabled());
        expect(store).toHaveValue('us');
        fireEvent.change(store, { target: { value: 'de' } });
        fireEvent.click(screen.getByRole('button', { name: /Save and continue/ }));
        await waitFor(() => expect(mocks.updatePluginSettings).toHaveBeenCalledWith('audnexus_books', { region: 'de' }, undefined));
    });

    it('leaves read-along off unless the admin turns it on', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'readalong', ebooks: true, audiobooks: true }));
        renderGuide();
        const toggle = await screen.findByRole('switch', { name: 'Make read-along for books in both formats' });
        expect(toggle).not.toBeChecked();
        fireEvent.click(screen.getByRole('button', { name: /Save and continue/ }));
        await screen.findByRole('heading', { name: 'Reading apps' });
        expect(mocks.saveReadAlong).not.toHaveBeenCalled();

        fireEvent.click(screen.getByRole('button', { name: '← Back' }));
        fireEvent.click(await screen.findByRole('switch', { name: 'Make read-along for books in both formats' }));
        fireEvent.click(screen.getByRole('button', { name: /Save and continue/ }));
        await waitFor(() => expect(mocks.saveReadAlong).toHaveBeenCalledWith(true, 'base', undefined));
    });

    it('turns reading apps on and says who can download e-books', async () => {
        mocks.getGuide.mockResolvedValue(guide({ step: 'readerapps', ebooks: true }));
        renderGuide();
        const toggle = await screen.findByRole('switch', { name: 'Allow reading apps' });
        expect(toggle).not.toBeChecked();
        expect(screen.queryByText('Allow book downloads')).not.toBeInTheDocument();
        fireEvent.click(toggle);
        expect(screen.getByText('Allow book downloads')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: /Save and continue/ }));
        await waitFor(() => expect(mocks.updateFeatureFlags).toHaveBeenCalledWith(expect.objectContaining({ readerApps: true }), undefined));
    });
});
