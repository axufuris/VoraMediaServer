import { useEffect, useState, useCallback } from 'react';
import { useNavigate, useLocation } from 'react-router-dom';
import { authService } from '../../api/Auth/authService';
import { serverVault } from '../../utils/serverVault';
import { StorageKeys, SessionKeys, decodeJwtPayload, getProfileIdFromToken, isServerAdminToken } from '../../utils/storageKeys';
import { defaultApiBaseUrl } from '../../utils/apiBase';
import { useDialog } from '../../dialogs';

import { type UserProfileVM } from '../../api/Users/profileService';
import { type UserVM, userService } from '../../api/Users/userService';
import { getResponseStatus } from '../../api/client';
import Button from '../../components/Client/Primitives/Button';
import { TextField } from '../../components/Client/Primitives/Field';
const ADD_PROFILE_DESTINATION = '/account?newProfile=1';

export default function ProfileSelectionPage() {
    const dialog = useDialog();
    const navigate = useNavigate();
    const location = useLocation();
    const [user, setUser] = useState<UserVM | null>(null);
    const [loading, setLoading] = useState(true);
    const [failed, setFailed] = useState(false);
    const [attempt, setAttempt] = useState(0);

    const [selectedProfile, setSelectedProfile] = useState<UserProfileVM | null>(null);
    const [pin, setPin] = useState('');
    const [pinError, setPinError] = useState(false);

    const [addingProfile, setAddingProfile] = useState(false);

    const [autoLogin, setAutoLogin] = useState(localStorage.getItem(StorageKeys.autoLoginProfileId) !== null);

    const isManualSwitch = location.state?.manualSwitch === true;

    const authenticateProfile = useCallback(async (profileId: string, enteredPin: string | null, isAutoLoginFlag = false, prefetchedUser: UserVM | null = null, destination = '/'): Promise<boolean> => {
        try {
            const userId = sessionStorage.getItem('pending_user_id') || localStorage.getItem(StorageKeys.userId)!;
            const profileToken = await authService.exchangeProfileToken(userId, profileId, enteredPin);

            let fullUser = prefetchedUser;
            if (!fullUser) fullUser = await userService.getUserAccount(userId);

            const activeProfile = fullUser.profiles.find(p => p.id === profileId);
            const serverAdmin = isServerAdminToken(profileToken);

            localStorage.setItem(StorageKeys.userId, userId);
            localStorage.setItem(StorageKeys.profileToken, profileToken);
            localStorage.setItem(StorageKeys.profileName, activeProfile?.name || 'User');
            localStorage.setItem(StorageKeys.isServerAdmin, serverAdmin ? 'true' : 'false');
            localStorage.setItem(StorageKeys.isProfileAdmin, activeProfile?.isAdmin ? 'true' : 'false');

            const activeServer = serverVault.getActiveServer();
            if (activeServer) {
                serverVault.addOrUpdateServer({
                    ...activeServer,
                    token: profileToken,
                    profileId,
                    isAdmin: serverAdmin
                });
            }

            if (autoLogin && !isAutoLoginFlag) {
                localStorage.setItem(StorageKeys.autoLoginProfileId, profileId);
            } else if (!autoLogin && !isAutoLoginFlag) {
                localStorage.removeItem(StorageKeys.autoLoginProfileId);
            }

            const pendingUrl = sessionStorage.getItem(SessionKeys.pendingServerUrl);
            const pendingServerName = sessionStorage.getItem('pending_server_name') || 'Vora Server'; // <-- Pull the real name

            if (pendingUrl) {
                const decodedToken = decodeJwtPayload(profileToken);
                const tokenProfileId = typeof decodedToken?.sub === 'string' ? decodedToken.sub : null;
                if (!tokenProfileId) throw new Error('Profile token missing sub claim');

                // Reuse the existing vault entry for this URL if one exists. Otherwise we'd
                // accumulate a new server_<timestamp> row on every login, which then renders
                // each library multiple times in the nav.
                const existing = serverVault.getServers().find(s => s.url === pendingUrl);
                const newServerId = existing?.id ?? `server_${Date.now()}`;

                serverVault.addOrUpdateServer({
                    id: newServerId,
                    name: pendingServerName, // <-- USE IT HERE INSTEAD OF THE HARDCODED STRING!
                    url: pendingUrl,
                    token: profileToken,
                    profileId: tokenProfileId,
                    isAdmin: serverAdmin
                });

                serverVault.setActiveServerId(newServerId);

                sessionStorage.removeItem(SessionKeys.pendingServerUrl);
                sessionStorage.removeItem('pending_server_name'); // Cleanup
                sessionStorage.removeItem(SessionKeys.pendingUserToken);
                sessionStorage.removeItem('pending_user_id');
            } else if (serverVault.getServers().length === 0) {
                const newServerId = 'legacy_server';
                const localUrl = defaultApiBaseUrl().replace('/api', '');

                let sName = 'Vora Server';
                try {
                    const status = await authService.probeServer(localUrl);
                    if (status.serverName) sName = status.serverName;
                } catch (err) {
                    console.debug("Could not fetch server name during auto-login bypass", err);
                }

                const legacyProfileId = getProfileIdFromToken(profileToken);
                if (!legacyProfileId) throw new Error('Profile token missing sub claim');
                serverVault.addOrUpdateServer({
                    id: newServerId,
                    name: sName, // <-- USE IT HERE
                    url: localUrl,
                    token: profileToken,
                    profileId: legacyProfileId,
                    isAdmin: serverAdmin
                });
                serverVault.setActiveServerId(newServerId);
            }

            const isFreshSetup = sessionStorage.getItem(SessionKeys.freshServerSetup) === 'true';
            if (isFreshSetup) {
                sessionStorage.removeItem(SessionKeys.freshServerSetup);
                if (serverAdmin) {
                    navigate('/admin/setup');
                    return true;
                }
            }

            navigate(destination);
            return true;
        } catch {
            setPinError(true);
            setPin('');
            return false;
        }
    }, [autoLogin, navigate]);

    useEffect(() => {
        let isMounted = true;

        const fetchData = async () => {
            const userId = sessionStorage.getItem('pending_user_id') || localStorage.getItem(StorageKeys.userId);
            if (!userId) {
                // The sign-in page sends a signed-in account straight back here.
                localStorage.removeItem(StorageKeys.accountToken);
                navigate('/login');
                return;
            }
            try {
                const userData = await userService.getUserAccount(userId);
                if (!isMounted) return;

                const savedAutoProfileId = localStorage.getItem(StorageKeys.autoLoginProfileId);

                if (savedAutoProfileId && !isManualSwitch) {
                    const autoProfile = userData.profiles.find(p => p.id === savedAutoProfileId);
                    if (autoProfile) {
                        if (autoProfile.hasPin) {
                            setUser(userData);
                            setLoading(false);
                            setSelectedProfile(autoProfile);
                            return;
                        } else {
                            if (!await authenticateProfile(autoProfile.id, null, true, userData) && isMounted) setFailed(true);
                            return;
                        }
                    } else {
                        localStorage.removeItem(StorageKeys.autoLoginProfileId);
                    }
                } else if (!isManualSwitch && userData.profiles.length === 1 && !userData.profiles[0].hasPin) {
                    if (!await authenticateProfile(userData.profiles[0].id, null, true, userData) && isMounted) setFailed(true);
                    return;
                }

                setUser(userData);
                setLoading(false);
            } catch (error) {
                // A refused sign-in is already on its way to the sign-in page.
                if (isMounted && getResponseStatus(error) !== 401) setFailed(true);
            }
        };

        void fetchData();

        return () => {
            isMounted = false;
        };
    }, [isManualSwitch, navigate, authenticateProfile, attempt]);

    const tryAgain = () => {
        setFailed(false);
        setPinError(false);
        setLoading(true);
        setAttempt(count => count + 1);
    };

    const handleProfileClick = async (profile: UserProfileVM) => {
        if (profile.hasPin) {
            setSelectedProfile(profile);
            setPin('');
            setPinError(false);
            return;
        }
        if (!await authenticateProfile(profile.id, null)) setFailed(true);
    };

    const handlePinSubmit = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!selectedProfile) return;
        if (addingProfile) {
            await authenticateProfile(selectedProfile.id, pin, true, user, ADD_PROFILE_DESTINATION);
            return;
        }
        await authenticateProfile(selectedProfile.id, pin);
    };

    const handleAddProfile = async () => {
        const main = user?.profiles.find(p => p.isAdmin);
        if (!main) {
            await dialog.alert("Sign in to the account's main profile to add a profile.");
            return;
        }
        setAddingProfile(true);
        if (main.hasPin) {
            setSelectedProfile(main);
            setPin('');
            setPinError(false);
            return;
        }
        await authenticateProfile(main.id, null, true, user, ADD_PROFILE_DESTINATION);
    };

    const closePinPrompt = () => {
        setSelectedProfile(null);
        setAddingProfile(false);
    };

    if (failed) {
        return (
            <div
                data-vora-client=""
                data-vora-surface="login"
                className="min-h-screen flex flex-col items-center justify-center gap-6 p-4 text-center"
            >
                <div role="alert">
                    <h1 className="text-2xl font-bold" style={{ color: 'var(--vora-text-primary)' }}>Profiles couldn't be loaded</h1>
                    <p className="mt-2" style={{ color: 'var(--vora-text-muted)' }}>Vora didn't get an answer from the server. It may be starting up.</p>
                </div>
                <div className="flex flex-wrap justify-center gap-3">
                    <Button variant="primary" onClick={tryAgain}>Try again</Button>
                    <Button variant="secondary" onClick={authService.logout}>Sign in again</Button>
                </div>
            </div>
        );
    }

    if (loading) {
        return (
            <div
                data-vora-client=""
                data-vora-surface="login"
                className="min-h-screen flex items-center justify-center"
            >
                <div className="text-xl" style={{ color: 'var(--vora-text-muted)' }}>Loading profiles…</div>
            </div>
        );
    }

    return (
        <div
            data-vora-client=""
            data-vora-surface="login"
            className="relative min-h-screen flex flex-col items-center justify-center p-4 overflow-hidden"
            style={{ color: 'var(--vora-text-primary)' }}
        >
            <div
                aria-hidden="true"
                className="pointer-events-none absolute inset-0"
                style={{
                    background: 'radial-gradient(ellipse at top, color-mix(in srgb, var(--vora-accent-500) 12%, transparent) 0%, transparent 55%)',
                }}
            />

            <h1
                className="relative text-4xl font-bold mb-12 tracking-wide"
                style={{ color: 'var(--vora-text-primary)' }}
            >
                Who's watching?
            </h1>

            <div className="relative flex flex-wrap justify-center gap-8 max-w-4xl">
                {user?.profiles.map(profile => (
                    <div key={profile.id} onClick={() => handleProfileClick(profile)} className="flex flex-col items-center group cursor-pointer w-32">
                        <div
                            className="w-32 h-32 rounded-xl overflow-hidden transition-all relative"
                            style={{
                                background: 'var(--vora-bg-surface)',
                                border: '3px solid transparent',
                                boxShadow: 'var(--vora-shadow-overlay)',
                            }}
                            onMouseEnter={e => {
                                e.currentTarget.style.borderColor = 'var(--vora-accent-500)';
                                e.currentTarget.style.transform = 'translateY(-3px)';
                            }}
                            onMouseLeave={e => {
                                e.currentTarget.style.borderColor = 'transparent';
                                e.currentTarget.style.transform = 'translateY(0)';
                            }}
                        >
                            {profile.profileImageUrl ? (
                                <img src={profile.profileImageUrl} alt={profile.name} className="w-full h-full object-cover" />
                            ) : (
                                <div
                                    className="w-full h-full flex items-center justify-center text-4xl font-bold"
                                    style={{ color: 'var(--vora-text-muted)', background: 'var(--vora-bg-surface)' }}
                                >
                                    {profile.name.charAt(0).toUpperCase()}
                                </div>
                            )}
                            {profile.hasPin && (
                                <div
                                    className="absolute bottom-2 right-2 p-1.5 rounded-full"
                                    style={{ background: 'color-mix(in srgb, var(--vora-bg-canvas) 75%, transparent)', border: '1px solid var(--vora-border-subtle)' }}
                                >
                                    <svg className="w-4 h-4" fill="currentColor" viewBox="0 0 20 20" style={{ color: 'var(--vora-text-secondary)' }}>
                                        <path fillRule="evenodd" d="M5 9V7a5 5 0 0110 0v2a2 2 0 012 2v5a2 2 0 01-2 2H5a2 2 0 01-2-2v-5a2 2 0 012-2zm8-2v2H7V7a3 3 0 016 0z" clipRule="evenodd" />
                                    </svg>
                                </div>
                            )}
                        </div>
                        <span
                            className="mt-4 font-medium text-lg transition-colors group-hover:text-[var(--vora-text-primary)]"
                            style={{ color: 'var(--vora-text-muted)' }}
                        >
                            {profile.name}
                        </span>
                    </div>
                ))}

                <div onClick={handleAddProfile} className="flex flex-col items-center group cursor-pointer w-32">
                    <div
                        className="w-32 h-32 rounded-xl flex items-center justify-center transition-all"
                        style={{
                            border: '3px dashed var(--vora-border-subtle)',
                            background: 'color-mix(in srgb, var(--vora-bg-surface) 50%, transparent)',
                        }}
                        onMouseEnter={e => { e.currentTarget.style.borderColor = 'var(--vora-accent-500)'; }}
                        onMouseLeave={e => { e.currentTarget.style.borderColor = 'var(--vora-border-subtle)'; }}
                    >
                        <svg className="w-12 h-12" fill="none" stroke="currentColor" viewBox="0 0 24 24" style={{ color: 'var(--vora-text-disabled)' }}>
                            <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M12 4v16m8-8H4" />
                        </svg>
                    </div>
                    <span className="mt-4 font-medium text-lg transition-colors group-hover:text-[var(--vora-text-muted)]" style={{ color: 'var(--vora-text-disabled)' }}>Add Profile</span>
                </div>
            </div>

            {user && user.profiles.length > 1 && (
                <div
                    className="relative mt-16 flex items-center gap-3 px-5 py-3 rounded-full"
                    style={{
                        background: 'color-mix(in srgb, var(--vora-bg-surface) 50%, transparent)',
                        border: '1px solid var(--vora-border-subtle)',
                        color: 'var(--vora-text-muted)',
                    }}
                >
                    <input
                        type="checkbox"
                        id="autoLogin"
                        checked={autoLogin}
                        onChange={(e) => setAutoLogin(e.target.checked)}
                        className="w-4 h-4 rounded cursor-pointer"
                        style={{ accentColor: 'var(--vora-accent-500)' }}
                    />
                    <label htmlFor="autoLogin" className="cursor-pointer select-none font-medium text-sm">
                        Sign in automatically on this device
                    </label>
                </div>
            )}

            {selectedProfile && (
                <div
                    className="vora-scrim fixed inset-0 flex items-center justify-center z-[200] p-4 backdrop-blur-sm"
                >
                    <div
                        role="dialog"
                        aria-modal="true"
                        aria-label="Profile Lock"
                        className="vora-panel shadow-[var(--vora-shadow-overlay)] rounded-[var(--vora-shape-dialog)] p-8 max-w-sm w-full text-center"
                    >
                        <h2 className="text-xl font-bold mb-2" style={{ color: 'var(--vora-text-primary)' }}>Profile Lock</h2>
                        <p className="text-sm mb-6" style={{ color: 'var(--vora-text-muted)' }}>{addingProfile ? `Enter the PIN for ${selectedProfile.name} to add a profile` : `Enter the PIN for ${selectedProfile.name}`}</p>

                        <form onSubmit={handlePinSubmit}>
                            <TextField
                                autoFocus type="password" pattern="[0-9]*" inputMode="numeric" maxLength={4}
                                value={pin} onChange={e => setPin(e.target.value)}
                                className="w-full text-center text-2xl tracking-widest"
                                style={pinError ? { borderColor: 'var(--vora-danger-500)' } : undefined}
                                placeholder="••••"
                            />
                            {pinError && <p className="text-xs mt-2 font-medium" style={{ color: 'var(--vora-danger-text)' }}>Incorrect PIN. Please try again.</p>}
                            <div className="flex gap-3 mt-8">
                                <Button variant="secondary" type="button" onClick={closePinPrompt} className="flex-1">Cancel</Button>
                                <Button variant="primary" type="submit" className="flex-1">Enter</Button>
                            </div>
                        </form>
                    </div>
                </div>
            )}
        </div>
    );
}
