import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useLocation } from 'react-router-dom';
import type { ThemeManifest } from './types';
import { applyTheme } from './applyTheme';
import { completeCustomTheme, DEFAULT_ADMIN_THEME, findBuiltInAdminTheme } from './builtInAdminThemes';
import { readSavedAdminTheme, saveAdminTheme } from './savedTemplate';
import { apiBaseUrlForServer } from '../api/client';
import { themeService } from '../api/System/themeService';
import { useSignalREvent } from '../hooks/useSignalREvent';
import { StorageKeys } from '../utils/storageKeys';
import { ThemeContext, type ThemeContextValue } from './useTheme';

const STORAGE_KEY = 'vora_admin_theme_id';
const URL_PARAM = 'theme';
const ADMIN_PATH_PREFIX_RE = /^(\/server\/[^/]+)?\/admin(\/|$)/;

/** A theme picked in the address, to preview or recover, wins over the server's. */
const readUrlOverrideThemeId = (): string | null => new URLSearchParams(window.location.search).get(URL_PARAM);

function rememberId(id: string): void {
    try {
        localStorage.setItem(STORAGE_KEY, id);
    } catch {
        // full or turned off: the first paint uses the default theme
    }
}

function resolveInitialManifest(serverId: string | undefined): ThemeManifest {
    const id = readUrlOverrideThemeId() ?? localStorage.getItem(STORAGE_KEY) ?? DEFAULT_ADMIN_THEME.id;
    const saved = findBuiltInAdminTheme(id) ? null : readSavedAdminTheme(apiBaseUrlForServer(serverId), id);
    return saved
        ? completeCustomTheme(saved.manifest, themeService.assetsBaseUrl(id, serverId))
        : findBuiltInAdminTheme(id) ?? DEFAULT_ADMIN_THEME;
}

function extractServerIdFromPath(pathname: string): string | undefined {
    const match = pathname.match(/^\/server\/([^/]+)/);
    return match ? match[1] : undefined;
}

/** Mounted with the admin, so it listens on the connection of whoever is signed in by then. */
function FollowServerTheme({ follow }: { follow: () => void }) {
    useEffect(() => { void Promise.resolve().then(follow); }, [follow]);

    // Another admin picked a theme, or the one in use was edited.
    useSignalREvent<string>('AdminThemeChanged', follow);
    return null;
}

interface ThemeProviderProps {
    children: ReactNode;
}

export function ThemeProvider({ children }: ThemeProviderProps) {
    const location = useLocation();
    const serverId = extractServerIdFromPath(location.pathname);
    const ownsSurface = ADMIN_PATH_PREFIX_RE.test(location.pathname);

    const [active, setActiveManifest] = useState<ThemeManifest>(() => resolveInitialManifest(serverId));
    // The newest request wins, so a slow answer never puts an older theme back.
    const latest = useRef(0);

    useEffect(() => {
        if (ownsSurface) applyTheme(active);
    }, [active, ownsSurface]);

    const resolveManifest = useCallback(async (id: string, revision?: string | null): Promise<ThemeManifest | null> => {
        const builtIn = findBuiltInAdminTheme(id);
        if (builtIn) return builtIn;
        try {
            const serverKey = apiBaseUrlForServer(serverId);
            const saved = readSavedAdminTheme(serverKey, id);
            const isCurrent = saved !== null && saved.revision === revision;
            const manifest = isCurrent ? saved.manifest : await themeService.getManifest(id, serverId);
            if (revision && !isCurrent) saveAdminTheme(serverKey, { id, revision, manifest });
            return completeCustomTheme(manifest, themeService.assetsBaseUrl(id, serverId));
        } catch (err) {
            console.warn(`Failed to load the admin theme "${id}"`, err);
            return null;
        }
    }, [serverId]);

    const followServer = useCallback(async () => {
        const request = ++latest.current;
        const override = readUrlOverrideThemeId();
        if (!override && !localStorage.getItem(StorageKeys.profileToken) && !localStorage.getItem(StorageKeys.accountToken)) return;
        try {
            const { themeId, revision } = await (override ? Promise.resolve({ themeId: override, revision: undefined }) : themeService.getActive(serverId));
            const manifest = await resolveManifest(themeId, revision);
            if (!manifest || request !== latest.current) return;
            setActiveManifest(manifest);
            if (!override) rememberId(themeId);
        } catch {
            // signed out or offline: keep the one on screen
        }
    }, [serverId, resolveManifest]);

    const setActive = useCallback(async (id: string, revision?: string | null): Promise<boolean> => {
        const manifest = await resolveManifest(id, revision);
        if (!manifest) return false;

        const request = ++latest.current;
        setActiveManifest(manifest);
        try {
            await themeService.setActiveId(id, serverId);
            rememberId(id);
            return true;
        } catch (err) {
            console.error('Failed to save the admin theme', err);
            if (request === latest.current) setActiveManifest(active);
            return false;
        }
    }, [active, resolveManifest, serverId]);

    const value: ThemeContextValue = useMemo(() => ({ active, setActive }), [active, setActive]);

    return (
        <ThemeContext.Provider value={value}>
            {children}
            {ownsSurface && <FollowServerTheme follow={followServer} />}
        </ThemeContext.Provider>
    );
}
