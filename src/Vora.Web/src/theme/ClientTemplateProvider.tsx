import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useLocation } from 'react-router-dom';
import type { ThemeManifest } from './types';
import { applyTheme } from './applyTheme';
import { BUILT_IN_CLIENT_TEMPLATES, completeCustomTemplate, DEFAULT_CLIENT_TEMPLATE, findBuiltInTemplate } from './builtInClientTemplates';
import { readSavedTemplate, saveTemplate } from './savedTemplate';
import { clientTemplateService, type ActiveTemplateVM } from '../api/System/clientTemplateService';
import { apiBaseUrlForServer } from '../api/client';
import { getDesktopBridge } from '../desktop/desktopPlayback';
import { readDesktopLook } from '../desktop/readLook';
import { useSignalREvent } from '../hooks/useSignalREvent';
import { getProfileIdFromToken, StorageKeys } from '../utils/storageKeys';
import { ClientTemplateContext, type ClientTemplateContextValue } from './useClientTemplate';

const STORAGE_KEY = 'vora_client_template_id';
const URL_PARAM = 'template';
const ADMIN_PATH_PREFIX_RE = /^(\/server\/[^/]+)?\/admin(\/|$)/;

function readUrlOverrideTemplateId(): string | null {
    if (typeof window === 'undefined') return null;
    try {
        const url = new URL(window.location.href);
        const fromUrl = url.searchParams.get(URL_PARAM);
        if (fromUrl) return fromUrl;
    } catch {
        return null;
    }
    return null;
}

function resolveInitialTemplateId(): string {
    if (typeof window === 'undefined') return DEFAULT_CLIENT_TEMPLATE.id;
    const fromUrl = readUrlOverrideTemplateId();
    if (fromUrl) return fromUrl;
    const stored = localStorage.getItem(STORAGE_KEY);
    if (stored) return stored;
    return DEFAULT_CLIENT_TEMPLATE.id;
}

const serverKeyOf = (serverId: string | undefined) => apiBaseUrlForServer(serverId);

function resolveInitialManifest(id: string, serverId: string | undefined): ThemeManifest {
    const saved = findBuiltInTemplate(id) ? null : readSavedTemplate(serverKeyOf(serverId), id);
    return saved
        ? completeCustomTemplate(saved.manifest, clientTemplateService.assetsBaseUrl(id, serverId))
        : findBuiltInTemplate(id) ?? DEFAULT_CLIENT_TEMPLATE;
}

function extractServerIdFromPath(pathname: string): string | undefined {
    const match = pathname.match(/^\/server\/([^/]+)/);
    return match ? match[1] : undefined;
}

function isAdminSurface(pathname: string): boolean {
    return ADMIN_PATH_PREFIX_RE.test(pathname);
}

interface ClientTemplateProviderProps {
    children: ReactNode;
}

export function ClientTemplateProvider({ children }: ClientTemplateProviderProps) {
    const location = useLocation();
    const serverId = extractServerIdFromPath(location.pathname);
    const onAdminSurface = isAdminSurface(location.pathname);
    // Signing in or picking a profile changes page without reloading, so each profile gets its own template.
    const profileId = getProfileIdFromToken(localStorage.getItem(StorageKeys.profileToken));

    const [activeId, setActiveId] = useState<string>(resolveInitialTemplateId);
    const [activeManifest, setActiveManifest] = useState<ThemeManifest>(() => resolveInitialManifest(resolveInitialTemplateId(), serverId));
    const [activeInfo, setActiveInfo] = useState<ActiveTemplateVM | null>(null);
    const [isLoading, setIsLoading] = useState<boolean>(true);
    const [isSwitching, setIsSwitching] = useState<boolean>(false);

    const pluginManifestCache = useRef<Map<string, ThemeManifest>>(new Map());

    useEffect(() => {
        if (onAdminSurface) return;
        applyTheme(activeManifest);
        if (!isLoading) getDesktopBridge()?.setLook?.(readDesktopLook(document.body));
    }, [activeManifest, onAdminSurface, isLoading]);

    const resolveManifest = useCallback(async (id: string, revision?: string | null): Promise<ThemeManifest | null> => {
        const builtIn = findBuiltInTemplate(id);
        if (builtIn) return builtIn;
        const cacheKey = `${serverId ?? ''}|${id}|${revision ?? ''}`;
        const cached = revision ? pluginManifestCache.current.get(cacheKey) : undefined;
        if (cached) return cached;
        try {
            const serverKey = serverKeyOf(serverId);
            const saved = readSavedTemplate(serverKey, id);
            const isCurrent = saved !== null && saved.revision === revision;
            const manifest = isCurrent ? saved.manifest : await clientTemplateService.getManifest(id, serverId);
            if (revision && !isCurrent) saveTemplate(serverKey, { id, revision, manifest });
            const completed = completeCustomTemplate(manifest, clientTemplateService.assetsBaseUrl(id, serverId));
            if (revision) pluginManifestCache.current.set(cacheKey, completed);
            return completed;
        } catch (err) {
            console.warn(`Failed to fetch plugin template manifest "${id}"`, err);
            return null;
        }
    }, [serverId]);

    const reconcileWithBackend = useCallback(async () => {
        if (!localStorage.getItem(StorageKeys.profileToken) && !localStorage.getItem(StorageKeys.accountToken)) {
            return;
        }
        try {
            const result = await clientTemplateService.getActive(serverId);
            const manifest = await resolveManifest(result.templateId, result.revision);
            if (manifest) {
                setActiveId(result.templateId);
                setActiveManifest(manifest);
                setActiveInfo(result);
                try { localStorage.setItem(STORAGE_KEY, result.templateId); } catch { /* ignore */ }
            }
        } catch {
            // unauthenticated or offline — keep local choice
        }
    }, [serverId, resolveManifest]);

    useEffect(() => {
        const urlOverride = readUrlOverrideTemplateId();
        if (urlOverride) {
            resolveManifest(urlOverride).then(manifest => {
                if (manifest) {
                    setActiveId(urlOverride);
                    setActiveManifest(manifest);
                }
            }).finally(() => setIsLoading(false));
            return;
        }

        let cancelled = false;
        reconcileWithBackend().finally(() => {
            if (!cancelled) setIsLoading(false);
        });
        return () => { cancelled = true; };
    }, [reconcileWithBackend, resolveManifest, profileId]);

    useSignalREvent<void>('ClientTemplateConfigurationChanged', useCallback(() => {
        if (readUrlOverrideTemplateId()) return;
        reconcileWithBackend();
    }, [reconcileWithBackend]));

    useEffect(() => {
        if (typeof document === 'undefined') return;
        const onFocus = () => {
            if (readUrlOverrideTemplateId()) return;
            reconcileWithBackend();
        };
        window.addEventListener('focus', onFocus);
        return () => window.removeEventListener('focus', onFocus);
    }, [reconcileWithBackend]);

    const setActive = useCallback(async (id: string): Promise<boolean> => {
        setIsSwitching(true);
        try {
            const manifest = await resolveManifest(id);
            if (!manifest) {
                console.warn(`ClientTemplateProvider.setActive: template "${id}" not found`);
                return false;
            }

            const previousId = activeId;
            const previousManifest = activeManifest;
            const previousInfo = activeInfo;
            setActiveId(id);
            setActiveManifest(manifest);
            try { localStorage.setItem(STORAGE_KEY, id); } catch { /* ignore */ }

            try {
                const result = await clientTemplateService.setActive(id, serverId);
                setActiveInfo(prev => prev ? { ...prev, templateId: result.templateId, source: result.source } : { templateId: result.templateId, source: result.source });
                return true;
            } catch (err) {
                console.error('Failed to persist client template to backend', err);
                setActiveId(previousId);
                setActiveManifest(previousManifest);
                setActiveInfo(previousInfo);
                try { localStorage.setItem(STORAGE_KEY, previousId); } catch { /* ignore */ }
                return false;
            }
        } finally {
            setIsSwitching(false);
        }
    }, [activeId, activeManifest, activeInfo, resolveManifest, serverId]);

    const clearActive = useCallback(async (): Promise<boolean> => {
        setIsSwitching(true);
        try {
            await clientTemplateService.clearActive(serverId);
            await reconcileWithBackend();
            return true;
        } catch (err) {
            console.error('Failed to clear client template', err);
            return false;
        } finally {
            setIsSwitching(false);
        }
    }, [reconcileWithBackend, serverId]);

    const refresh = useCallback(async () => {
        await reconcileWithBackend();
    }, [reconcileWithBackend]);

    const value: ClientTemplateContextValue = useMemo(() => ({
        builtInTemplates: BUILT_IN_CLIENT_TEMPLATES,
        active: activeManifest,
        activeInfo,
        activeSchedule: activeInfo?.schedule ?? null,
        isLoading,
        isSwitching,
        setActive,
        clearActive,
        refresh,
    }), [activeManifest, activeInfo, isLoading, isSwitching, setActive, clearActive, refresh]);

    return <ClientTemplateContext.Provider value={value}>{children}</ClientTemplateContext.Provider>;
}
