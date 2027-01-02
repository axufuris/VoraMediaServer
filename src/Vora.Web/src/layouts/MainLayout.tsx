import { useContext, useEffect, useMemo, useRef, useState, useCallback } from 'react';
import { Navigate, Outlet, useLocation, useNavigate, useParams } from 'react-router-dom';
import { libraryService } from '../api/Media/libraryService';
import { authService } from '../api/Auth/authService';
import { profileIdForServer, userIdForServer } from '../api/client';
import { useSignalREvent, disconnectSignalR } from '../hooks/useSignalREvent';
import GlobalVideoPlayer from '../components/Player/GlobalVideoPlayer';
import DesktopPlaybackHost from '../components/Player/DesktopPlaybackHost';
import MpvMissingBanner from '../components/Desktop/MpvMissingBanner';
import { useDesktopPlayback } from '../desktop/useDesktopPlayback';
import { playsVideoInMpv, releaseBuiltInPlayer } from '../desktop/desktopPlayback';
import { playbackCapabilities } from '../utils/desktopCapabilities';
import { CONNECTION_SPEED_TTL_MS } from '../utils/connectionSpeed';
import { streamingService } from '../api/Streaming/streamingService';
import { deviceService } from '../api/Users/deviceService';
import { usePlayer } from '../contexts/usePlayer';
import { serverVault } from '../utils/serverVault';
import ServerManagerModal from '../components/Layout/ServerManagerModal';
import PhoneNavDrawer from '../components/Layout/PhoneNavDrawer';
import LiveTvPlayer from '../components/Player/LiveTvPlayer';
import AudiobookPlayer from '../components/Player/Audiobook/AudiobookPlayer';
import LiveRadioPlayer from '../components/Player/LiveRadioPlayer';
import NowPlayingFullscreen from '../components/Player/NowPlayingFullscreen';
import AllowedHoursNotice from '../components/Admin/AllowedHoursNotice';
import ProgramReminderNotices from '../components/Iptv/ProgramReminderNotices';
import { useDialog } from '../dialogs';

import { profileDeviceSettingsService } from '../api/Users/profileDeviceSettingsService';
import { usePlaybackPrefsSync } from '../hooks/usePlaybackPrefsSync';
import MainLayoutSidebar from './parts/MainLayoutSidebar';
import OutsideHoursScreen from './parts/OutsideHoursScreen';
import MainLayoutUserMenu from './parts/MainLayoutUserMenu';
import { useSidebarCollapsed } from './parts/useSidebarCollapsed';
import { useSidebarPinned } from './parts/useSidebarPinned';
import { useIsInstalledApp } from '../hooks/useIsInstalledApp';
import { homePathFor, isAtHome } from '../utils/homePath';
import { useAccessHours } from '../hooks/useAccessHours';
import { useFeatureFlags } from '../hooks/useFeatureFlags';
import { useScrollRestoration } from '../hooks/useScrollRestoration';
import type { FeatureFlagsVM } from '../api/System/featureFlagsService';
import { moveShownNavItem } from '../utils/navOrder';
import AddToCollectionProvider from '../components/Collections/AddToCollectionProvider';
import AddToPlaylistProvider from '../components/Collections/AddToPlaylistProvider';
import MediaItemMenuProvider from '../components/Media/ItemMenu/MediaItemMenuProvider';
import { SidebarItemsContext } from './sidebarItems';
import ConnectionBar from '../components/Downloads/ConnectionBar';
import { downloadingCount } from '../components/Downloads/downloadLabels';
import { downloadsPath } from '../components/Downloads/downloadsPath';
import StartDownloadProvider from '../components/Downloads/StartDownloadProvider';
import { useDownloads } from '../components/Downloads/useDownloads';
import { useDownloadsHost } from '../components/Downloads/useDownloadsHost';
import { closeDownloads } from '../offline/downloadManager';
import { chooseOfflineProfile, isDownloadServer, isOffline } from '../offline/offlineMode';
import { readSavedProfile, type SavedProfile } from '../offline/savedProfiles';
import { forgetDownloads, hasDownloadsHere, SIGN_OUT_REMOVES } from '../offline/signOut';
import { ClientTemplateContext } from '../theme/useClientTemplate';

const isNavItemEnabled = (item: NavItem, flags: FeatureFlagsVM): boolean => {
    if (item.type !== 'system') return true;
    switch (item.id) {
        case 'discovery': return flags.discover;
        case 'calendar': return flags.releaseCalendar;
        case 'podcasts': return flags.podcasts;
        case 'radio': return flags.internetRadio;
        case 'livetv': return flags.liveTv;
        default: return true;
    }
};

export interface NavItem {
    id: string;
    serverId?: string;
    serverName?: string;
    title: string;
    path: string;
    type: 'system' | 'library' | 'plugin';
    mediaType?: string;
    isPinned: boolean;
    order: number;
}

export default function MainLayout() {
    const dialog = useDialog();
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const currentUserId = userIdForServer(serverId);
    const activeProfileId = profileIdForServer(serverId) ?? '';
    const hours = useAccessHours(serverId);
    const offline = isOffline();

    useSignalREvent("UserAccessUpdated", useCallback(async (updatedUserId: string) => {
        if (currentUserId && updatedUserId.toLowerCase() === currentUserId.toLowerCase()) {
            await dialog.alert("Your account permissions have been updated by an administrator. Please re-select your profile to apply the changes.");
            localStorage.removeItem('profile_token');
            navigate('/profiles', { state: { manualSwitch: true } });
        }
    }, [currentUserId, navigate, dialog]));

    useSignalREvent("ProfileAccessUpdated", useCallback(async (updatedProfileId: string) => {
        if (activeProfileId && updatedProfileId.toLowerCase() === activeProfileId.toLowerCase()) {
            await dialog.alert("Your profile permissions have been updated by an administrator. Please re-select your profile to apply the changes.");
            localStorage.removeItem('profile_token');
            navigate('/profiles', { state: { manualSwitch: true } });
        }
    }, [activeProfileId, navigate, dialog]));

    const handleSignOut = async () => {
        const removes = await hasDownloadsHere();
        if (await dialog.confirm(`Are you sure you want to sign out? This will disconnect all servers from this client.${removes ? ` ${SIGN_OUT_REMOVES}` : ''}`)) {
            await forgetDownloads();
            serverVault.clearVault();
            authService.logout();
        }
    };

    const handleSwitchProfile = () => {
        if (offline) {
            chooseOfflineProfile(null);
            closeDownloads();
            void navigate('/profiles');
            return;
        }
        localStorage.removeItem('profile_token');
        localStorage.removeItem('auto_login_profile_id');
        // Tear down the shared SignalR connection — otherwise it keeps the
        // outgoing profile's token and fires events for the wrong identity
        // until the next full page reload.
        disconnectSignalR();
        navigate('/profiles', { state: { manualSwitch: true } });
    };

    // The page is only mounted while the profile may use Vora, so it loads afresh once the hours open.
    if (hours === 'asking') return <div data-vora-client="" className="h-screen bg-[var(--vora-bg-canvas)]" />;
    if (hours !== 'open') return <OutsideHoursScreen message={hours.message} serverId={serverId} onSwitchProfile={handleSwitchProfile} onSignOut={offline ? undefined : handleSignOut} />;
    return <OpenLayout onSwitchProfile={handleSwitchProfile} onSignOut={handleSignOut} />;
}

interface OpenLayoutProps {
    onSwitchProfile: () => void;
    onSignOut: () => void;
}

function OpenLayout({ onSwitchProfile: handleSwitchProfile, onSignOut: handleSignOut }: OpenLayoutProps) {
    const navigate = useNavigate();
    const { serverId } = useParams<{ serverId?: string }>();
    const scrollContainerRef = useScrollRestoration();

    const [isProfileMenuOpen, setIsProfileMenuOpen] = useState(false);
    const offline = isOffline();
    const isServerAdmin = !offline && localStorage.getItem('is_server_admin') === 'true';
    const activeProfileId = profileIdForServer(serverId) ?? '';
    const [savedProfile, setSavedProfile] = useState<SavedProfile | null>(null);
    const profileName = (offline ? savedProfile?.name : localStorage.getItem('profile_name')) || 'User';
    const downloads = useDownloads();
    useDownloadsHost(activeProfileId, serverId);

    useEffect(() => {
        if (!offline || !activeProfileId) return;
        readSavedProfile(activeProfileId)
            .then(setSavedProfile)
            .catch(error => console.error('Failed to read the saved profile', error));
    }, [activeProfileId, offline, serverId]);

    const { currentMedia, isMinimized } = usePlayer();
    const desktop = useDesktopPlayback();
    const desktopBridge = desktop.bridge;
    const playbackKey = currentMedia?.sessionId ?? currentMedia?.streamUrl;
    const [playerChoice, setPlayerChoice] = useState({ playbackKey, desktop: playsVideoInMpv(desktop) });
    if (playerChoice.playbackKey !== playbackKey) {
        setPlayerChoice({ playbackKey, desktop: playsVideoInMpv(desktop) });
    }
    const videoInDesktopPlayer = playerChoice.desktop;
    const playerOpen = !!currentMedia;

    useEffect(() => {
        if (!playerOpen) releaseBuiltInPlayer();
    }, [playerOpen]);

    const [navItems, setNavItems] = useState<NavItem[]>([]);
    const [navLoaded, setNavLoaded] = useState(false);
    const navRead = useRef(0);
    const librariesByServer = useRef(new Map<string, NavItem[]>());
    const [isEditingNav, setIsEditingNav] = useState(false);

    const [isServerManagerOpen, setIsServerManagerOpen] = useState(false);
    const [isPhoneNavOpen, setIsPhoneNavOpen] = useState(false);
    const template = useContext(ClientTemplateContext);
    const [isSidebarCollapsed, toggleSidebarCollapsed] = useSidebarCollapsed();
    const navigation = template?.active.style?.navigation;
    const iconsOnly = navigation?.size === 'icons';
    const hidesItself = navigation?.autoHide === true;
    const shrinksItself = navigation?.autoCollapse === true;
    const [isSidebarPinned, toggleSidebarPinned] = useSidebarPinned();
    const installedApp = useIsInstalledApp();
    const { pathname } = useLocation();
    const homePath = offline ? downloadsPath(serverId) : homePathFor(serverId);
    const foldsItself = installedApp && !isSidebarPinned;
    const sidebarCollapsed = foldsItself ? !isAtHome(pathname, homePath) : isSidebarCollapsed;
    const pinSidebar = () => {
        if (!isSidebarPinned && isSidebarCollapsed) toggleSidebarCollapsed();
        toggleSidebarPinned();
    };
    const closePhoneNav = useCallback(() => setIsPhoneNavOpen(false), []);

    const flags = useFeatureFlags();
    const sidebarItems = useMemo(() => ({ items: navItems, loaded: navLoaded || !activeProfileId || offline }), [navItems, navLoaded, activeProfileId, offline]);

    const loadNav = useCallback(async () => {
        const read = ++navRead.current;
        // Defensive dedupe: legacy vault entries may include multiple rows pointing at
        // the same URL (one per login session before the dedupe fix). Without this,
        // every duplicate server contributes its libraries again.
        const seenUrls = new Set<string>();
        const connectedServers = serverVault.getServers().filter(s => {
            if (seenUrls.has(s.url)) return false;
            seenUrls.add(s.url);
            return true;
        });
        if (connectedServers.length === 0) {
            setNavLoaded(true);
            return;
        }

        try {
            const serverPromises = connectedServers.map(async (server) => {
                try {
                    const libs = await libraryService.getLibraries(server.id);
                    const items: NavItem[] = libs
                        .filter(lib => lib.type !== 'Music')
                        .map(lib => ({
                            id: lib.id,
                            serverId: server.id,
                            serverName: server.name,
                            title: lib.name,
                            path: `/server/${server.id}/library/${lib.id}`,
                            type: 'library' as const,
                            mediaType: lib.type,
                            isPinned: true,
                            order: 999
                        }));
                    librariesByServer.current.set(server.id, items);
                    return items;
                } catch (error) {
                    console.error(`Failed to fetch libraries for server: ${server.name}`, error);
                    return librariesByServer.current.get(server.id) ?? [];
                }
            });

            const deviceId = localStorage.getItem('device_id') || 'unknown';
            const prefsKey = `nav_prefs_global_${deviceId}`;

            const fetchPrefs = async (): Promise<string | null> => {
                if (!activeProfileId || deviceId === 'unknown') return null;
                try {
                    return await profileDeviceSettingsService.getNavPrefs(activeProfileId, deviceId, serverId);
                } catch (e) {
                    console.error("Failed to fetch nav prefs from DB", e);
                    return null;
                }
            };

            const [results, fetchedPrefsJson] = await Promise.all([Promise.all(serverPromises), fetchPrefs()]);
            if (read !== navRead.current) return;
            const allLibraries = results.flat();
            let savedPrefsJson = fetchedPrefsJson;

            if (!savedPrefsJson) {
                savedPrefsJson = localStorage.getItem(prefsKey);
            } else {
                localStorage.setItem(prefsKey, savedPrefsJson);
            }

            const savedPrefs: NavItem[] | null = savedPrefsJson ? JSON.parse(savedPrefsJson) : null;

            const baseItems: NavItem[] = [
                { id: 'music', title: 'Music', path: '/music', type: 'system', isPinned: true, order: 0 },
                { id: 'podcasts', title: 'Podcasts', path: '/podcasts', type: 'system', isPinned: true, order: 1 },
                { id: 'livetv', title: 'Live TV', path: '/livetv', type: 'system', isPinned: true, order: 2 },
                { id: 'radio', title: 'Radio', path: '/radio', type: 'system', isPinned: true, order: 3 },
                { id: 'discovery', title: 'Discover', path: '/discovery', type: 'system', isPinned: true, order: 5 },
                { id: 'calendar', title: 'Calendar', path: '/calendar', type: 'system', isPinned: true, order: 6 }
            ];

            const combinedItems = [...baseItems, ...allLibraries];

            if (savedPrefs && Array.isArray(savedPrefs)) {
                const merged = combinedItems.map(item => {
                    const saved = savedPrefs.find(p => p.id === item.id && p.serverId === item.serverId);
                    if (saved) return { ...item, isPinned: saved.isPinned, order: saved.order };
                    return item;
                });

                merged.sort((a, b) => a.order - b.order).forEach((m, i) => m.order = i);
                setNavItems(merged);
            } else {
                combinedItems.forEach((m, i) => m.order = i);
                setNavItems(combinedItems);
            }
        } catch (error) {
            console.error("Critical error loading cross-server navigation", error);
        } finally {
            if (read === navRead.current) setNavLoaded(true);
        }
    }, [activeProfileId, serverId]);

    useEffect(() => {
        if (activeProfileId && !offline) void loadNav();
    }, [activeProfileId, loadNav, offline]);

    useSignalREvent('LibrariesChanged', useCallback(() => {
        if (activeProfileId && !offline) void loadNav();
    }, [activeProfileId, loadNav, offline]));

    usePlaybackPrefsSync(offline ? '' : activeProfileId, serverId);

    const saveNavPrefs = (items: NavItem[]) => {
        const deviceId = localStorage.getItem('device_id') || 'unknown';
        const prefsKey = `nav_prefs_global_${deviceId}`;
        const jsonString = JSON.stringify(items);

        localStorage.setItem(prefsKey, jsonString);
        setNavItems(items);

        if (activeProfileId && deviceId !== 'unknown') {
            profileDeviceSettingsService.saveNavPrefs(activeProfileId, deviceId, jsonString, serverId).catch(console.error);
        }
    };

    const togglePin = (id: string, itemServerId?: string) => {
        const updated = navItems.map(item => (item.id === id && item.serverId === itemServerId) ? { ...item, isPinned: !item.isPinned } : item);
        saveNavPrefs(updated);
    };

    const moveItem = (from: number, to: number) => {
        if (from === to) return;
        saveNavPrefs(moveShownNavItem(navItems, item => isNavItemEnabled(item, flags), from, to));
    };

    useEffect(() => {
        if (offline) return;
        const checkCapabilities = async () => {
            const currentUserId = localStorage.getItem('user_id') || 'anon';
            const cacheKey = `hardware_scanned_${serverId || 'local'}_${currentUserId}`;

            if (sessionStorage.getItem(cacheKey)) return;

            sessionStorage.setItem(cacheKey, 'pending');

            try {
                const capabilities = await playbackCapabilities(serverId);
                await deviceService.updateCapabilities(capabilities, serverId);

                sessionStorage.setItem(cacheKey, 'true');
            } catch (e: unknown) {
                sessionStorage.removeItem(cacheKey);
                console.error("Failed to report hardware capabilities", e);
            }
        };

        checkCapabilities();
    }, [offline, serverId]);

    useEffect(() => {
        if (offline) return;
        const measure = () => { void streamingService.measureConnection(serverId); };
        measure();
        const timer = window.setInterval(measure, CONNECTION_SPEED_TTL_MS);
        return () => window.clearInterval(timer);
    }, [offline, serverId]);

    if (offline && isAtHome(pathname, homePathFor(serverId))) return <Navigate to={homePath} replace />;

    const downloadsEntry = downloads.profileId !== null && isDownloadServer(serverId) && (offline || downloads.isAllowed || downloads.titles.length > 0)
        ? { path: downloadsPath(serverId), count: downloadingCount(downloads) }
        : undefined;
    const gatedNavItems = navItems.filter(i => isNavItemEnabled(i, flags));
    const pinnedItems = gatedNavItems.filter(i => i.isPinned);
    const navWidth = isEditingNav ? '16rem' : hidesItself ? '0px' : sidebarCollapsed || shrinksItself || iconsOnly ? '4.5rem' : '16rem';

    return (
        <div
            data-vora-client=""
            className={`flex h-screen overflow-hidden max-md:h-dvh transition-all duration-300 ${currentMedia && isMinimized ? 'pb-24' : ''}`}
            style={{ color: 'var(--vora-text-primary)' }}
        >
            <AddToPlaylistProvider>
            <AddToCollectionProvider>
            <StartDownloadProvider serverId={serverId}>
            <MediaItemMenuProvider>

            <ServerManagerModal
                isOpen={isServerManagerOpen}
                onClose={() => setIsServerManagerOpen(false)}
                onServerAdded={loadNav}
            />

            <PhoneNavDrawer open={isPhoneNavOpen} onClose={closePhoneNav}>
                <MainLayoutSidebar
                    navItems={gatedNavItems}
                    pinnedItems={pinnedItems}
                    isEditingNav={isEditingNav}
                    onToggleEditNav={setIsEditingNav}
                    onMoveItem={moveItem}
                    onTogglePin={togglePin}
                    collapsed={sidebarCollapsed}
                    iconsOnly={iconsOnly}
                    autoHide={hidesItself}
                    autoCollapse={shrinksItself}
                    onToggleCollapsed={toggleSidebarCollapsed}
                    downloads={downloadsEntry}
                    downloadsOnly={offline}
                    pin={installedApp ? { pinned: isSidebarPinned, onToggle: pinSidebar } : undefined}
                />
            </PhoneNavDrawer>

            <div className="relative flex h-full min-w-0 flex-1 flex-col overflow-x-visible overflow-y-clip">
                <MainLayoutUserMenu
                    profileName={profileName}
                    homePath={homePath}
                    isProfileMenuOpen={isProfileMenuOpen}
                    isServerAdmin={isServerAdmin}
                    offline={offline}
                    downloadCount={downloadsEntry?.count}
                    libraryTypes={sidebarItems.items.flatMap(item => item.mediaType ?? [])}
                    isPhoneNavOpen={isPhoneNavOpen}
                    onOpenPhoneNav={() => setIsPhoneNavOpen(true)}
                    onToggleMenu={() => setIsProfileMenuOpen(!isProfileMenuOpen)}
                    onCloseMenu={() => setIsProfileMenuOpen(false)}
                    onDownloads={() => { setIsProfileMenuOpen(false); navigate(downloadsPath(serverId)); }}
                    onManageServers={() => { setIsProfileMenuOpen(false); setIsServerManagerOpen(true); }}
                    onServerSettings={() => { setIsProfileMenuOpen(false); navigate(serverId ? `/admin/server/${serverId}` : '/admin'); }}
                    onClientSettings={() => { setIsProfileMenuOpen(false); navigate(serverId ? `/server/${serverId}/settings` : '/settings'); }}
                    onAccountSettings={() => { setIsProfileMenuOpen(false); navigate(serverId ? `/server/${serverId}/account` : '/account'); }}
                    onPlayHistory={() => { setIsProfileMenuOpen(false); navigate(serverId ? `/server/${serverId}/history` : '/history'); }}
                    onSwitchProfile={handleSwitchProfile}
                    onSignOut={handleSignOut}
                />

                <MpvMissingBanner />
                <ConnectionBar />

                <main
                    ref={scrollContainerRef}
                    className="vora-under-nav flex-1 overflow-y-auto"
                    data-nav-hides={hidesItself && !isEditingNav ? '' : undefined}
                    style={{ '--vora-nav-width': navWidth } as React.CSSProperties}
                >
                    <SidebarItemsContext.Provider value={sidebarItems}>
                        <Outlet />
                    </SidebarItemsContext.Provider>
                </main>
            </div>

            {currentMedia?.playbackContextType === 'LiveTv'
                ? <LiveTvPlayer />
                : (currentMedia?.playbackContextType === 'LiveRadio' || currentMedia?.playbackContextType === 'Podcast' || currentMedia?.playbackContextType === 'Music')
                    ? <LiveRadioPlayer />
                    : currentMedia?.playbackContextType === 'Audiobook'
                    ? <AudiobookPlayer />
                    : videoInDesktopPlayer && desktopBridge && currentMedia
                        ? <DesktopPlaybackHost bridge={desktopBridge} />
                        : <GlobalVideoPlayer />}

            <NowPlayingFullscreen />
            {flags.liveTv && <ProgramReminderNotices />}
            {isServerAdmin && <AllowedHoursNotice serverId={serverId} />}
            </MediaItemMenuProvider>
            </StartDownloadProvider>
            </AddToCollectionProvider>
            </AddToPlaylistProvider>
        </div>
    );
}