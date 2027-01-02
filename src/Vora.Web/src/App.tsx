import { BrowserRouter, Routes, Route, Navigate, useParams, Outlet, useLocation } from 'react-router-dom';
import { useEffect, Suspense, type ReactElement, type ReactNode } from 'react';
import { serverVault } from './utils/serverVault';
import { isOffline, offlineProfileId } from './offline/offlineMode';
import { lazyPage } from './utils/newBuild';
import { peekPostSignIn } from './utils/postSignInRedirect';
import { hasPendingAccountSession } from './utils/signInSession';
import PageErrorBoundary from './components/Common/PageErrorBoundary';
import { StorageKeys, getProfileIdFromToken } from './utils/storageKeys';
import { getOrCreateDeviceId } from './utils/deviceId';
import { defaultApiBaseUrl } from './utils/apiBase';
import MainLayout from './layouts/MainLayout';
import AdminShell from './components/Admin/Shell/AdminShell';
import AdminRedirect from './components/Admin/Shell/AdminRedirect';
import TabbedAdminPage from './components/Admin/Shell/TabbedAdminPage';
import { PlayerProvider } from './contexts/PlayerContext';
import { DialogProvider } from './dialogs';
import { ThemeProvider } from './theme/ThemeProvider';
import { ClientTemplateProvider } from './theme/ClientTemplateProvider';

import SetupPage from './pages/Auth/SetupPage';
import LoginPage from './pages/Auth/LoginPage';
import RegisterPage from './pages/Auth/RegisterPage';
import ForgotPasswordPage from './pages/Auth/ForgotPasswordPage';
import ResetPasswordPage from './pages/Auth/ResetPasswordPage';
import ConfirmEmailPage from './pages/Auth/ConfirmEmailPage';
import ExternalSignInPage from './pages/Auth/ExternalSignInPage';
import ProfileSelectionPage from './pages/Profile/ProfileSelectionPage';

const ClientLibraryPage = lazyPage(() => import('./pages/Client/LibraryPage'));
const BookPage = lazyPage(() => import('./pages/Client/Books/BookPage'));
const BookHistoryPage = lazyPage(() => import('./pages/Client/Books/BookHistoryPage'));
const ReadingStatsPage = lazyPage(() => import('./pages/Client/Books/ReadingStatsPage'));
const ComicSeriesPage = lazyPage(() => import('./pages/Client/Comics/ComicSeriesPage'));
const ComicIssuePage = lazyPage(() => import('./pages/Client/Comics/ComicIssuePage'));
const ReadComicPage = lazyPage(() => import('./pages/Client/Comics/ReadComicPage'));
const EditPanelsPage = lazyPage(() => import('./pages/Client/Comics/EditPanelsPage'));
const ReadBookPage = lazyPage(() => import('./pages/Client/Books/ReadBookPage'));
const LibraryDashboard = lazyPage(() => import('./pages/Client/LibraryDashboard'));
const ManageLibrary = lazyPage(() => import('./pages/Admin/Libraries/ManageLibrary'));
const ClientMediaDetailsPage = lazyPage(() => import('./pages/Client/Media/MediaDetailsPage'));
const SavedTitlePage = lazyPage(() => import('./pages/Client/Media/SavedTitlePage'));
const ClientCollectionDetailsPage = lazyPage(() => import('./pages/Client/Collections/CollectionDetailsPage'));
const TaskDashboard = lazyPage(() => import('./pages/Admin/Tasks/TaskDashboard'));
const VideoPersonPage = lazyPage(() => import('./pages/Client/People/VideoPersonPage'));
const ClientActorDetailsPage = lazyPage(() => import('./pages/Client/Media/ActorDetailsPage'));
const ClientHomePage = lazyPage(() => import('./pages/Client/HomePage'));
const AdminSmartListsPage = lazyPage(() => import('./pages/Admin/SmartLists/SmartListsPage'));
const AdminPluginsPage = lazyPage(() => import('./pages/Admin/PluginsPage'));
const AdminSettingsPage = lazyPage(() => import('./pages/Admin/SettingsPage'));
const CreateLibrary = lazyPage(() => import('./pages/Admin/Libraries/CreateLibrary'));
const AccountSettingsPage = lazyPage(() => import('./pages/Profile/AccountSettingsPage'));
const LinkDevicePage = lazyPage(() => import('./pages/Auth/LinkDevicePage'));
const AdminUserManagementPage = lazyPage(() => import('./pages/Admin/UserManagementPage'));
const AdminClientDefaultsPage = lazyPage(() => import('./pages/Admin/ClientDefaultsPage'));
const AuthorizedDevicesPage = lazyPage(() => import('./pages/Admin/AuthorizedDevicesPage'));
const AdminProfileClientSettingsPage = lazyPage(() => import('./pages/Admin/ProfileClientSettingsPage'));
const AdminDashboardPage = lazyPage(() => import('./pages/Admin/DashboardPage'));
const AdminAppearancePage = lazyPage(() => import('./pages/Admin/AppearancePage'));
const AdminThemeEditorPage = lazyPage(() => import('./pages/Admin/ThemeEditorPage'));
const AdminTemplateSchedulesPage = lazyPage(() => import('./pages/Admin/Templates/SchedulesPage'));
const AdminTemplateEditorPage = lazyPage(() => import('./pages/Admin/Templates/TemplateEditorPage'));
const AdminHistoryPage = lazyPage(() => import('./pages/Admin/HistoryPage'));
const ProfileHistoryPage = lazyPage(() => import('./pages/Client/ProfileHistoryPage'));
const ClientPlaylistsPage = lazyPage(() => import('./pages/Client/Playlists/PlaylistsPage'));
const ClientPlaylistDetailsPage = lazyPage(() => import('./pages/Client/Playlists/PlaylistDetailsPage'));
const SmartPlaylistDetailsPage = lazyPage(() => import('./pages/Client/Playlists/SmartPlaylistDetailsPage'));
const SearchPage = lazyPage(() => import('./pages/Client/SearchPage'));
const AdminDiscoveryPage = lazyPage(() => import('./pages/Admin/Discovery/DiscoveryPage'));
const ClientDiscoveryDetailsPage = lazyPage(() => import('./pages/Client/Discovery/DiscoveryDetailsPage'));
const ClientDiscoveryActorPage = lazyPage(() => import('./pages/Client/Discovery/DiscoveryActorPage'));
const ClientDiscoveryViewAllPage = lazyPage(() => import('./pages/Client/Discovery/DiscoveryViewAllPage'));
const AdminRequestsPage = lazyPage(() => import('./pages/Admin/RequestsPage'));
const AdminRequestServersPage = lazyPage(() => import('./pages/Admin/RequestServersPage'));
const AdminScanningPage = lazyPage(() => import('./pages/Admin/ScanningPage'));
const AdminRequestApprovalPage = lazyPage(() => import('./pages/Admin/RequestApprovalPage'));
const AdminAiStatsPage = lazyPage(() => import('./pages/Admin/AiStatsPage'));
const AdminReadAlongPage = lazyPage(() => import('./pages/Admin/Features/ReadAlongPage'));
const AdminAiSettingsPage = lazyPage(() => import('./pages/Admin/AiSettingsPage'));
const AdminDedupePage = lazyPage(() => import('./pages/Admin/DedupePage'));
const AdminMediaTrashPage = lazyPage(() => import('./pages/Admin/MediaTrashPage'));
const AdminExternalConnectionsPage = lazyPage(() => import('./pages/Admin/ExternalConnectionsPage'));
const OverlayEditor = lazyPage(() => import('./pages/Admin/Overlay/OverlayEditor'));
const AdminIptvPage = lazyPage(() => import('./pages/Admin/Iptv/IptvPage'));
const AdminForYouPage = lazyPage(() => import('./pages/Admin/Features/ForYouPage'));
const AdminReleaseCalendarPage = lazyPage(() => import('./pages/Admin/Features/ReleaseCalendarPage'));
const AdminDvrPage = lazyPage(() => import('./pages/Admin/Features/DvrPage'));
const AdminLiveTvPage = () => <AdminIptvPage kind="Tv" />;
const AdminInternetRadioPage = () => <AdminIptvPage kind="Radio" />;
const AdminPodcastsPage = lazyPage(() => import('./pages/Admin/Podcasts/PodcastsAdminPage'));
const AdminMusicHistoryPage = lazyPage(() => import('./pages/Admin/MusicHistoryPage'));
const AdminLogsPage = lazyPage(() => import('./pages/Admin/LogsPage'));
const AdminBackupsPage = lazyPage(() => import('./pages/Admin/BackupsPage'));
const AdminSetupGuidePage = lazyPage(() => import('./pages/Admin/SetupGuide/SetupGuidePage'));
const ClientSettingsPage = lazyPage(() => import('./pages/Client/SettingsPage'));
const MusicPage = lazyPage(() => import('./pages/Client/Audio/MusicPage'));
const PodcastsPage = lazyPage(() => import('./pages/Client/Audio/PodcastsPage'));
const RadioPage = lazyPage(() => import('./pages/Client/Audio/RadioPage'));
const BookRequestsPage = lazyPage(() => import('./pages/Client/Discovery/BookRequestsPage'));
const ClientDiscoveryPage = lazyPage(() => import('./pages/Client/Discovery/DiscoveryPage'));
const ClientCalendarPage = lazyPage(() => import('./pages/Client/CalendarPage'));
const DownloadsPage = lazyPage(() => import('./pages/Client/DownloadsPage'));
const LiveTvHubPage = lazyPage(() => import('./pages/Client/LiveTv/LiveTvHubPage'));

getOrCreateDeviceId();

if (serverVault.getServers().length === 0 && localStorage.getItem(StorageKeys.profileToken)) {
    try {
        const token = localStorage.getItem(StorageKeys.profileToken);
        const profileId = token ? getProfileIdFromToken(token) : null;
        if (!token || !profileId) throw new Error('Missing profile token for legacy migration');
        const isAdmin = localStorage.getItem(StorageKeys.isServerAdmin) === 'true';

        const apiUrl = defaultApiBaseUrl();
        const baseUrl = apiUrl.endsWith('/api') ? apiUrl.slice(0, -4) : apiUrl;

        serverVault.addOrUpdateServer({
            id: 'legacy_server_migration',
            name: 'Vora Server',
            url: baseUrl,
            token: token,
            profileId: profileId,
            isAdmin: isAdmin
        });
        serverVault.setActiveServerId('legacy_server_migration');
    } catch (e) {
        console.error("Failed to migrate legacy auth data", e);
    }
}

const ServerContextWrapper = () => {
    const { serverId } = useParams<{ serverId: string }>();

    useEffect(() => {
        if (serverId && serverVault.getActiveServerId() !== serverId) {
            serverVault.setActiveServerId(serverId);
        }
    }, [serverId]);

    return <Outlet />;
};

const RequireAuth = ({ children }: { children: ReactElement }) => {
    const location = useLocation();
    const servers = serverVault.getServers();
    const activeServer = serverVault.getActiveServer();

    useEffect(() => {
        if (!activeServer && servers.length > 0) {
            serverVault.setActiveServerId(servers[0].id);
        }
    }, [activeServer, servers]);

    if (servers.length === 0) {
        return <Navigate to="/login" replace />;
    }

    if (isOffline()) {
        return offlineProfileId() ? children : <Navigate to="/profiles" replace />;
    }

    const profileToken = localStorage.getItem(StorageKeys.profileToken);
    if (!profileToken || hasPendingAccountSession()) {
        return <Navigate to="/profiles" replace />;
    }

    const resumeAt = location.pathname === '/' ? peekPostSignIn() : null;
    if (resumeAt) {
        return <Navigate to={resumeAt} replace />;
    }

    return children;
};

/* The admin's pages, once for /admin and once for /admin/server/:serverId. The redirects keep old addresses working. */
const ADMIN_PAGES = (
    <>
        <Route index element={<AdminDashboardPage />} />
        <Route path="history/:tab?" element={<TabbedAdminPage page="history" panels={{ watch: <AdminHistoryPage />, music: <AdminMusicHistoryPage /> }} />} />
        <Route path="requests/:tab?" element={<TabbedAdminPage page="requests" panels={{ queue: <AdminRequestsPage />, approval: <AdminRequestApprovalPage />, servers: <AdminRequestServersPage /> }} />} />
        <Route path="libraries" element={<LibraryDashboard />} />
        <Route path="libraries/new" element={<CreateLibrary />} />
        <Route path="libraries/:id/manage" element={<ManageLibrary />} />
        <Route path="scanning/:tab?" element={<AdminScanningPage />} />
        <Route path="smart-lists" element={<AdminSmartListsPage />} />
        <Route path="overlays" element={<OverlayEditor />} />
        <Route path="dedupe" element={<AdminDedupePage />} />
        <Route path="media-trash" element={<AdminMediaTrashPage />} />
        <Route path="live-tv/:tab?" element={<TabbedAdminPage page="liveTv" panels={{ channels: <AdminLiveTvPage />, dvr: <AdminDvrPage /> }} />} />
        <Route path="internet-radio" element={<AdminInternetRadioPage />} />
        <Route path="podcasts" element={<AdminPodcastsPage />} />
        <Route path="discovery/:tab?" element={<TabbedAdminPage page="discover" panels={{ rows: <AdminDiscoveryPage />, calendar: <AdminReleaseCalendarPage /> }} />} />
        <Route path="for-you" element={<AdminForYouPage />} />
        <Route path="users/:tab?" element={<AdminUserManagementPage />} />
        <Route path="users/:profileId/client-settings" element={<AdminProfileClientSettingsPage />} />
        <Route path="devices" element={<AuthorizedDevicesPage />} />
        <Route path="client-defaults" element={<AdminClientDefaultsPage />} />
        <Route path="client-templates" element={<AdminTemplateSchedulesPage />} />
        <Route path="client-templates/:templateId" element={<AdminTemplateEditorPage />} />
        <Route path="appearance" element={<AdminAppearancePage />} />
        <Route path="appearance/:themeId" element={<AdminThemeEditorPage />} />
        <Route path="settings/:tab?" element={<AdminSettingsPage />} />
        <Route path="read-along" element={<AdminReadAlongPage />} />
        <Route path="ai/:tab?" element={<TabbedAdminPage page="ai" panels={{ settings: <AdminAiSettingsPage />, usage: <AdminAiStatsPage /> }} />} />
        <Route path="plugins" element={<AdminPluginsPage />} />
        <Route path="external-connections/request-servers" element={<AdminRedirect to="/admin/requests/servers" />} />
        <Route path="external-connections/:tab?" element={<AdminExternalConnectionsPage />} />
        <Route path="tasks/:tab?" element={<TabbedAdminPage page="tasks" panels={{ running: <TaskDashboard />, logs: <AdminLogsPage /> }} />} />
        <Route path="backups" element={<AdminBackupsPage />} />
        <Route path="setup" element={<AdminSetupGuidePage />} />
        <Route path="music-history" element={<AdminRedirect to="/admin/history/music" />} />
        <Route path="release-calendar" element={<AdminRedirect to="/admin/discovery/calendar" />} />
        <Route path="dvr-settings" element={<AdminRedirect to="/admin/live-tv/dvr" />} />
        <Route path="sign-in-providers" element={<AdminRedirect to="/admin/users/sign-in" />} />
        <Route path="invitations" element={<AdminRedirect to="/admin/users/sign-up" />} />
        <Route path="library-updates" element={<AdminRedirect to="/admin/external-connections" />} />
        <Route path="ai-settings" element={<AdminRedirect to="/admin/ai" />} />
        <Route path="ai-stats" element={<AdminRedirect to="/admin/ai/usage" />} />
        <Route path="logs" element={<AdminRedirect to="/admin/tasks/logs" />} />
    </>
);

const RouteErrorBoundary = ({ children }: { children: ReactNode }) => {
    const location = useLocation();
    return <PageErrorBoundary resetKey={location.pathname}>{children}</PageErrorBoundary>;
};

const RequireAdmin = ({ children }: { children: ReactElement }) => {
    const isServerAdmin = localStorage.getItem(StorageKeys.isServerAdmin) === 'true';
    if (!isServerAdmin || isOffline()) {
        return <Navigate to="/" replace />;
    }
    return children;
};

export default function App() {
    return (
        <DialogProvider>
            <PlayerProvider>
                <BrowserRouter>
                    <ThemeProvider>
                        <ClientTemplateProvider>
                        <RouteErrorBoundary>
                        <Suspense fallback={<div className="fixed inset-0 flex items-center justify-center" style={{ background: 'var(--vora-bg-canvas)' }}><div className="vora-skeleton h-12 w-48" /></div>}>
                        <Routes>
                    <Route path="/setup" element={<SetupPage />} />
                    <Route path="/login" element={<LoginPage />} />
                    <Route path="/login/external" element={<ExternalSignInPage />} />
                    <Route path="/register" element={<RegisterPage />} />
                    <Route path="/forgot-password" element={<ForgotPasswordPage />} />
                    <Route path="/reset-password" element={<ResetPasswordPage />} />
                    <Route path="/confirm-email" element={<ConfirmEmailPage />} />
                    <Route path="/profiles" element={<ProfileSelectionPage />} />
                    <Route path="/link" element={<LinkDevicePage />} />

                    {/* CLIENT ROUTES */}
                    <Route path="/" element={<RequireAuth><MainLayout /></RequireAuth>}>
                        <Route index element={<ClientHomePage />} />
                        <Route path="account" element={<AccountSettingsPage />} />
                        <Route path="history" element={<ProfileHistoryPage />} />
                        <Route path="search" element={<SearchPage />} />

                        <Route path="library/:id" element={<ClientLibraryPage />} />
                        <Route path="playlists" element={<ClientPlaylistsPage />} />
                        <Route path="playlist/:id" element={<ClientPlaylistDetailsPage />} />
                        <Route path="smart-playlist/:id" element={<SmartPlaylistDetailsPage />} />
                        <Route path="media/:id" element={isOffline() ? <SavedTitlePage /> : <ClientMediaDetailsPage />} />
                        <Route path="book/:id" element={<BookPage />} />
                        <Route path="read/:id" element={<ReadBookPage />} />
                        <Route path="listening-history" element={<BookHistoryPage key="Audiobook" format="Audiobook" />} />
                        <Route path="reading-history" element={<BookHistoryPage key="EBook" format="EBook" />} />
                        <Route path="comic-series/:id" element={<ComicSeriesPage />} />
                        <Route path="comic/:id" element={<ComicIssuePage />} />
                        <Route path="read-comic/:id" element={<ReadComicPage />} />
                        <Route path="edit-panels/:id" element={<RequireAdmin><EditPanelsPage /></RequireAdmin>} />
                        <Route path="comic-history" element={<BookHistoryPage key="Comic" format="Comic" />} />
                        <Route path="reading-stats" element={<ReadingStatsPage />} />
                        <Route path="collection/:id" element={<ClientCollectionDetailsPage />} />
                        <Route path="/actor/:id" element={<ClientActorDetailsPage />} />
                        <Route path="people/:id" element={<VideoPersonPage />} />
                        <Route path="discovery" element={<ClientDiscoveryPage />} />
                        <Route path="discovery/books" element={<BookRequestsPage />} />
                        <Route path="calendar" element={<ClientCalendarPage />} />
                        <Route path="livetv" element={<LiveTvHubPage />} />
                        <Route path="music" element={<MusicPage />} />
                        <Route path="podcasts" element={<PodcastsPage />} />
                        <Route path="radio" element={<RadioPage />} />
                        <Route path="settings" element={<ClientSettingsPage />} />
                        <Route path="downloads" element={<DownloadsPage />} />
                        <Route path="discovery/:providerId/row/:rowId" element={<ClientDiscoveryViewAllPage />} />
                        <Route path="discovery/:providerId/:type/:externalId" element={<ClientDiscoveryDetailsPage />} />
                        <Route path="discovery/:providerId/actor/:externalId" element={<ClientDiscoveryActorPage />} />

                        <Route path="server/:serverId" element={<ServerContextWrapper />}>
                            <Route index element={<ClientHomePage />} />
                            <Route path="account" element={<AccountSettingsPage />} />
                            <Route path="history" element={<ProfileHistoryPage />} />
                            <Route path="search" element={<SearchPage />} />
                            <Route path="library/:id" element={<ClientLibraryPage />} />
                            <Route path="media/:id" element={isOffline() ? <SavedTitlePage /> : <ClientMediaDetailsPage />} />
                            <Route path="book/:id" element={<BookPage />} />
                            <Route path="read/:id" element={<ReadBookPage />} />
                            <Route path="listening-history" element={<BookHistoryPage key="Audiobook" format="Audiobook" />} />
                            <Route path="reading-history" element={<BookHistoryPage key="EBook" format="EBook" />} />
                            <Route path="comic-series/:id" element={<ComicSeriesPage />} />
                            <Route path="comic/:id" element={<ComicIssuePage />} />
                            <Route path="read-comic/:id" element={<ReadComicPage />} />
                            <Route path="edit-panels/:id" element={<RequireAdmin><EditPanelsPage /></RequireAdmin>} />
                            <Route path="comic-history" element={<BookHistoryPage key="Comic" format="Comic" />} />
                            <Route path="reading-stats" element={<ReadingStatsPage />} />
                            <Route path="collection/:id" element={<ClientCollectionDetailsPage />} />
                            <Route path="actor/:id" element={<ClientActorDetailsPage />} />
                            <Route path="people/:id" element={<VideoPersonPage />} />
                            <Route path="playlists" element={<ClientPlaylistsPage />} />
                            <Route path="playlist/:id" element={<ClientPlaylistDetailsPage />} />
                            <Route path="smart-playlist/:id" element={<SmartPlaylistDetailsPage />} />
                            <Route path="discovery" element={<ClientDiscoveryPage />} />
                        <Route path="discovery/books" element={<BookRequestsPage />} />
                            <Route path="calendar" element={<ClientCalendarPage />} />
                            <Route path="livetv" element={<LiveTvHubPage />} />
                            <Route path="music" element={<MusicPage />} />
                            <Route path="podcasts" element={<PodcastsPage />} />
                            <Route path="radio" element={<RadioPage />} />
                            <Route path="settings" element={<ClientSettingsPage />} />
                            <Route path="downloads" element={<DownloadsPage />} />
                            <Route path="discovery/:providerId/row/:rowId" element={<ClientDiscoveryViewAllPage />} />
                            <Route path="discovery/:providerId/:type/:externalId" element={<ClientDiscoveryDetailsPage />} />
                            <Route path="discovery/:providerId/actor/:externalId" element={<ClientDiscoveryActorPage />} />
                        </Route>
                    </Route>

                    {/* ADMIN ROUTES */}
                    <Route path="/admin" element={<RequireAuth><RequireAdmin><AdminShell /></RequireAdmin></RequireAuth>}>
                        {ADMIN_PAGES}
                        <Route path="server/:serverId" element={<ServerContextWrapper />}>
                            {ADMIN_PAGES}
                        </Route>
                    </Route>

                        <Route path="*" element={<Navigate to="/" replace />} />
                        </Routes>
                        </Suspense>
                        </RouteErrorBoundary>
                        </ClientTemplateProvider>
                    </ThemeProvider>
                </BrowserRouter>
            </PlayerProvider>
        </DialogProvider>
    );
}
