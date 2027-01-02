import { useLocation } from 'react-router-dom';
import HolidayBanner from '../../components/Client/Primitives/HolidayBanner';
import { isAtHome } from '../../utils/homePath';
import HistoryBackButton from '../../components/Layout/HistoryBackButton';
import SearchBar from '../../components/Layout/SearchBar';
import IconButton from '../../components/Client/Primitives/IconButton';
import MenuItem from '../../components/Client/Primitives/MenuItem';
import { renderNavIcon } from './navIcons';

interface MainLayoutUserMenuProps {
    profileName: string;
    homePath: string;
    isProfileMenuOpen: boolean;
    isServerAdmin: boolean;
    offline?: boolean;
    libraryTypes?: string[];
    /** How many downloads are on their way; left out where nothing can be downloaded. */
    downloadCount?: number;
    isPhoneNavOpen: boolean;
    onOpenPhoneNav: () => void;
    onToggleMenu: () => void;
    onCloseMenu: () => void;
    onDownloads: () => void;
    onManageServers: () => void;
    onServerSettings: () => void;
    onClientSettings: () => void;
    onAccountSettings: () => void;
    onPlayHistory: () => void;
    onSwitchProfile: () => void;
    onSignOut: () => void;
}

export default function MainLayoutUserMenu({
    profileName,
    homePath,
    isProfileMenuOpen,
    isServerAdmin,
    offline = false,
    libraryTypes,
    downloadCount,
    isPhoneNavOpen,
    onOpenPhoneNav,
    onToggleMenu,
    onCloseMenu,
    onDownloads,
    onManageServers,
    onServerSettings,
    onClientSettings,
    onAccountSettings,
    onPlayHistory,
    onSwitchProfile,
    onSignOut,
}: MainLayoutUserMenuProps) {
    const { pathname } = useLocation();
    return (
        <header
            className="vora-floating-bar pointer-events-none relative z-[100] flex h-16 w-full shrink-0 items-center justify-between px-8 max-md:gap-2 max-md:px-3"
        >
            <HistoryBackButton homePath={homePath} />

            <IconButton
                type="button"
                onClick={onOpenPhoneNav}
                aria-label="Open navigation"
                aria-expanded={isPhoneNavOpen}
                className="vora-float pointer-events-auto h-10 w-10 shrink-0 md:hidden"
                style={{ color: 'var(--vora-text-secondary)' }}
            >
                <svg className="h-6 w-6" fill="none" stroke="currentColor" strokeWidth={2} viewBox="0 0 24 24" aria-hidden="true">
                    <path strokeLinecap="round" strokeLinejoin="round" d="M4 6h16M4 12h16M4 18h16" />
                </svg>
            </IconButton>

            <div className="mr-8 flex-1 max-md:mr-0 max-md:min-w-0">
                {!offline && <SearchBar libraryTypes={libraryTypes} />}
            </div>

            {isAtHome(pathname, homePath) && <HolidayBanner className="mr-4 max-w-md shadow-[var(--vora-shadow-md)] max-lg:hidden" />}

            <div className="pointer-events-auto relative">
                <IconButton
                    type="button"
                    onClick={onToggleMenu}
                    className="vora-float p-1.5 pr-3"
                >
                    <div
                        className="flex h-8 w-8 items-center justify-center rounded-full text-sm font-semibold uppercase shadow-[inset_0_2px_4px_color-mix(in_srgb,var(--vora-bg-canvas)_35%,transparent)]"
                        style={{ background: 'var(--vora-accent-500)', color: 'var(--vora-accent-contrast)' }}
                    >
                        {profileName.charAt(0)}
                    </div>
                    <svg
                        className={`h-4 w-4 transition-transform ${isProfileMenuOpen ? 'rotate-180' : ''}`}
                        fill="currentColor"
                        viewBox="0 0 20 20"
                        style={{ color: 'var(--vora-text-muted)' }}
                    >
                        <path fillRule="evenodd" d="M5.293 7.293a1 1 0 011.414 0L10 10.586l3.293-3.293a1 1 0 111.414 1.414l-4 4a1 1 0 01-1.414 0l-4-4a1 1 0 010-1.414z" clipRule="evenodd" />
                    </svg>
                </IconButton>

                {isProfileMenuOpen && (
                    <>
                        <div className="fixed inset-0 z-[105]" onClick={onCloseMenu} />
                        <div
                            className="vora-panel shadow-[var(--vora-shadow-overlay)] absolute right-0 z-[110] mt-2 w-56 overflow-hidden rounded-xl py-1"
                        >
                            <div
                                className="px-4 py-3"
                                style={{ borderBottom: '1px solid var(--vora-border-subtle)', background: 'color-mix(in srgb, var(--vora-bg-surface) 50%, transparent)' }}
                            >
                                <p className="m-0 truncate text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>{profileName}</p>
                                <p className="m-0 truncate text-xs" style={{ color: 'var(--vora-text-muted)' }}>Client profile</p>
                            </div>

                            {downloadCount !== undefined && (
                                <MenuItem
                                    type="button"
                                    onClick={onDownloads}
                                    className="gap-2"
                                    style={{ borderBottom: '1px solid var(--vora-border-subtle)' }}
                                >
                                    {renderNavIcon('downloads', 'h-4 w-4 shrink-0')}
                                    Downloads
                                    {downloadCount > 0 && (
                                        <span
                                            aria-label={`${downloadCount} downloading`}
                                            className="ml-auto rounded-full bg-[var(--vora-accent-500)] px-2 py-0.5 text-xs font-semibold tabular-nums text-[var(--vora-accent-contrast)]"
                                        >
                                            {downloadCount}
                                        </span>
                                    )}
                                </MenuItem>
                            )}

                            {!offline && (
                                <>
                                    <MenuItem
                                        type="button"
                                        onClick={onManageServers}
                                        className="gap-2"
                                        style={{ borderBottom: '1px solid var(--vora-border-subtle)' }}
                                    >
                                        <svg className="h-4 w-4" fill="none" stroke="currentColor" strokeWidth={1.75} viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" d="M19 11H5m14 0a2 2 0 012 2v6a2 2 0 01-2 2H5a2 2 0 01-2-2v-6a2 2 0 012-2m14 0V9a2 2 0 00-2-2M5 11V9a2 2 0 012-2m0 0V5a2 2 0 012-2h6a2 2 0 012 2v2M7 7h10" /></svg>
                                        Manage servers
                                    </MenuItem>

                                    {isServerAdmin && (
                                        <MenuItem type="button" onClick={onServerSettings}>
                                            Server settings
                                        </MenuItem>
                                    )}

                                    <MenuItem type="button" onClick={onClientSettings}>
                                        Client settings
                                    </MenuItem>

                                    <MenuItem type="button" onClick={onAccountSettings}>
                                        Account settings
                                    </MenuItem>
                                    <MenuItem
                                        type="button"
                                        onClick={onPlayHistory}
                                        style={{ borderBottom: '1px solid var(--vora-border-subtle)' }}
                                    >
                                        Play history
                                    </MenuItem>
                                </>
                            )}

                            <MenuItem type="button" onClick={onSwitchProfile}>
                                Switch profile
                            </MenuItem>
                            {!offline && <MenuItem tone="danger"
                                type="button"
                                onClick={onSignOut}
                                className="mt-1 font-medium"
                                style={{ borderTop: '1px solid var(--vora-border-subtle)' }}
                            >
                                Sign out of client
                            </MenuItem>}
                        </div>
                    </>
                )}
            </div>
        </header>
    );
}
