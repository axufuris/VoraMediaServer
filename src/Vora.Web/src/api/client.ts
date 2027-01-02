import axios, { type AxiosAdapter, type AxiosInstance, type InternalAxiosRequestConfig, type AxiosRequestConfig, isAxiosError } from 'axios';
import { serverVault, type VoraServer } from '../utils/serverVault';
import { browserTimeZone } from '../utils/serverSettingOptions';
import { browserName } from '../utils/browserName';
import { StorageKeys, SessionKeys, decodeJwtPayload, getAccountIdFromToken, getProfileIdFromToken, type JwtPayload } from '../utils/storageKeys';
import { defaultApiBaseUrl } from '../utils/apiBase';
import { mayAskAsAccount } from '../utils/signInSession';
import { getDesktopBridge } from '../desktop/desktopPlayback';
import { forgetLeftPlace, writeLeftPlace, type LeftPlace } from '../offline/leftPlaces';
import { downloadsBridge, isDownloadServer, isOffline, offlineProfileId } from '../offline/offlineMode';

// When each request went out: one that hangs fails long after the moment it is about.
const sentAt = new WeakMap<InternalAxiosRequestConfig, number>();

export interface VoraRequestConfig extends AxiosRequestConfig {
    serverId?: string;
}

export function getResponseStatus(err: unknown): number | undefined {
    return isAxiosError(err) ? err.response?.status : undefined;
}

const isRefusedFor = (err: unknown, code: string): boolean =>
    isAxiosError<{ code?: string } | null>(err) && err.response?.status === 403 && err.response.data?.code === code;

export const isOutsideHours = (err: unknown): boolean => isRefusedFor(err, 'outside_allowed_hours');

export const isMissingProfile = (err: unknown): boolean => isRefusedFor(err, 'profile_required');

export const SIGN_IN_LOST = 'vora:sign-in-lost';
export const SERVER_SILENT = 'vora:server-silent';

let unauthorizedRedirectInFlight = false;
function handleUnauthorized(): void {
    if (unauthorizedRedirectInFlight) return;
    unauthorizedRedirectInFlight = true;
    window.dispatchEvent(new Event(SIGN_IN_LOST));
    try {
        localStorage.removeItem(StorageKeys.profileToken);
        localStorage.removeItem(StorageKeys.accountToken);
        localStorage.removeItem(StorageKeys.isServerAdmin);
        localStorage.removeItem(StorageKeys.isProfileAdmin);
        clientCache.clear();
    } catch {
        // ignore storage clear failures (e.g. private mode quota)
    }
    if (typeof window !== 'undefined' && window.location.pathname !== '/login') {
        window.location.assign('/login');
    }
}

const DETECTED_OS: string = (() => {
    const ua = (typeof navigator !== 'undefined' && navigator.userAgent) || '';
    if (/Windows NT 10\.0/.test(ua)) return 'Windows 10/11';
    if (/Windows NT 6\.3/.test(ua)) return 'Windows 8.1';
    if (/Windows NT 6\.2/.test(ua)) return 'Windows 8';
    if (/Windows NT 6\.1/.test(ua)) return 'Windows 7';
    if (/Windows/.test(ua)) return 'Windows';
    if (/Mac OS X|Macintosh/.test(ua)) return 'macOS';
    if (/Android/.test(ua)) return 'Android';
    if (/iPhone|iPad|iPod/.test(ua)) return 'iOS';
    if (/CrOS/.test(ua)) return 'ChromeOS';
    if (/Linux/.test(ua)) return 'Linux';
    return 'Unknown OS';
})();

// The persistent per-browser device id (and its companion X-Vora-* headers) must
// ride along on every request — including the login/setup/register calls made
// through createDirectClient — so the server can stamp DeviceId on the refresh
// token it issues and admins can later revoke a specific device.
interface ClientIdentity {
    client: string;
    device: string;
    deviceType: string;
    os: string;
}

function clientIdentity(): ClientIdentity {
    const desktop = getDesktopBridge();
    if (!desktop) return { client: 'Vora Web', device: browserName(navigator.userAgent, DETECTED_OS), deviceType: 'Browser', os: DETECTED_OS };

    const os = desktop.platform === 'windows' ? 'Windows' : 'Linux';
    const client = desktop.channel === 'qa' ? 'Vora Desktop QA' : 'Vora Desktop';
    return {
        client,
        device: `${client} (${os})`,
        deviceType: 'Desktop',
        os,
    };
}

export const deviceName = (): string => clientIdentity().device;

// The kinds of library this build can open. The server leaves every kind a
// client doesn't name out of its answers.
const SUPPORTED_MEDIA = 'audiobooks,ebooks,comics,reading-calendar,reading-watchlist,reading-discovery,reading-playlists,reading-collections';

// The server shows and saves every schedule in the time zone named here.
function timeZoneHeader(): Record<string, string> {
    const timeZone = browserTimeZone();
    return timeZone ? { 'X-Vora-Time-Zone': timeZone } : {};
}

function deviceHeaders(): Record<string, string> {
    const deviceId = localStorage.getItem(StorageKeys.deviceId);
    if (!deviceId) return timeZoneHeader();
    const identity = clientIdentity();
    return {
        ...timeZoneHeader(),
        'X-Vora-Device-Id': deviceId,
        'X-Vora-Client': identity.client,
        'X-Vora-Device': identity.device,
        'X-Vora-Device-Type': identity.deviceType,
        'X-Vora-OS': identity.os,
        'X-Vora-Capabilities': SUPPORTED_MEDIA,
    };
}

const FALLBACK_BASE_URL: string = defaultApiBaseUrl();

const PENDING_KEY = '__pending__';

interface ClientResolution {
    cacheKey: string;
    baseUrl: string;
    server: VoraServer | undefined;
}

function resolveClient(serverId?: string): ClientResolution {
    const pendingUrl = mayAskAsAccount() ? sessionStorage.getItem(SessionKeys.pendingServerUrl) : null;

    let server: VoraServer | undefined;
    if (serverId) {
        server = serverVault.getServer(serverId);
    } else if (!pendingUrl) {
        server = serverVault.getActiveServer();
    }

    let baseUrl = FALLBACK_BASE_URL;
    if (server) {
        baseUrl = `${server.url}/api`;
    } else if (pendingUrl) {
        baseUrl = `${pendingUrl}/api`;
    }

    let cacheKey: string;
    if (server) {
        cacheKey = `server:${server.id}`;
    } else if (pendingUrl) {
        cacheKey = `${PENDING_KEY}:${pendingUrl}`;
    } else {
        cacheKey = `fallback:${baseUrl}`;
    }

    return { cacheKey, baseUrl, server };
}

function requestToken(server: VoraServer | undefined): string | null {
    const current = server ? serverVault.getServer(server.id) ?? server : undefined;
    const token = current?.token
        || (mayAskAsAccount() && sessionStorage.getItem(SessionKeys.pendingUserToken))
        || localStorage.getItem(StorageKeys.profileToken)
        || (mayAskAsAccount() && localStorage.getItem(StorageKeys.accountToken))
        || null;
    return token === 'undefined' || token === 'null' ? null : token;
}

export function tokenForServer(serverId?: string): string | null {
    return requestToken(resolveClient(serverId).server);
}

export function apiBaseUrlForServer(serverId?: string): string {
    return resolveClient(serverId).baseUrl;
}

export function profileIdForServer(serverId?: string): string | null {
    const offlineProfile = offlineProfileId();
    if (offlineProfile) return offlineProfile;
    const { server } = resolveClient(serverId);
    return getProfileIdFromToken(requestToken(server)) ?? (server?.profileId || null);
}

export function userIdForServer(serverId?: string): string | null {
    const { server } = resolveClient(serverId);
    return getAccountIdFromToken(requestToken(server)) ?? localStorage.getItem(StorageKeys.userId);
}

export function tokenClaimsForServer(serverId?: string): JwtPayload | null {
    const { server } = resolveClient(serverId);
    return decodeJwtPayload(requestToken(server));
}

const clientCache = new Map<string, AxiosInstance>();

const PLACE_PATH = /\/(?:progress|state)$/;

const offlineOnly = (serverId?: string): { adapter?: AxiosAdapter } =>
    isOffline() ? { adapter: async config => (await import('../offline/offlineAnswers')).offlineAdapter(serverId)(config) } : {};

async function keepUnsent(path: string, body: object, sentAt: number, serverId?: string): Promise<void> {
    if (!downloadsBridge() || isOffline() || !PLACE_PATH.test(path)) return;
    try {
        await (await import('../offline/unsentPlaces')).keepUnsentPlace(path, body, sentAt, serverId);
    } catch (error) {
        console.warn('Failed to keep a place for later', error);
    }
}

function writeDownBeforeLeaving(path: string, body: object, serverId?: string): LeftPlace | null {
    if (!downloadsBridge() || !PLACE_PATH.test(path) || !isDownloadServer(serverId)) return null;
    const profileId = profileIdForServer(serverId);
    return profileId ? writeLeftPlace(profileId, path, body) : null;
}

function buildAxiosInstance(baseUrl: string, server: VoraServer | undefined): AxiosInstance {
    const instance = axios.create({
        baseURL: baseUrl,
        headers: {
            'Content-Type': 'application/json',
        },
        ...offlineOnly(server?.id),
    });

    instance.interceptors.request.use((config: InternalAxiosRequestConfig) => {
        sentAt.set(config, Date.now());
        const token = requestToken(server);
        if (config.headers) {
            if (token) {
                config.headers['Authorization'] = `Bearer ${token}`;
            } else {
                delete config.headers['Authorization'];
            }

            for (const [key, value] of Object.entries(deviceHeaders())) {
                config.headers[key] = value;
            }
        }
        return config;
    });

    instance.interceptors.response.use(
        (response) => response,
        (error) => {
            const status = getResponseStatus(error);
            if (status === 401) {
                console.error(`Authentication failed for server: ${server?.name || 'Pending'}`);
                handleUnauthorized();
            }
            if (isAxiosError(error) && error.code === 'ERR_NETWORK' && !isOffline()) window.dispatchEvent(new Event(SERVER_SILENT));
            if (isAxiosError<object, string>(error) && !error.response && error.config?.url && typeof error.config.data === 'string') {
                void keepUnsent(error.config.url, JSON.parse(error.config.data) as object, sentAt.get(error.config) ?? Date.now(), server?.id);
            }
            return Promise.reject(error);
        }
    );

    return instance;
}

export const createServerClient = (serverId?: string): AxiosInstance => {
    const { cacheKey, baseUrl, server } = resolveClient(serverId);
    const cached = clientCache.get(cacheKey);
    if (cached) return cached;
    const instance = buildAxiosInstance(baseUrl, server);
    clientCache.set(cacheKey, instance);
    return instance;
};

export const clearApiClientCache = (): void => {
    clientCache.clear();
};

export const createDirectClient = (baseUrl: string, token?: string): AxiosInstance => {
    const cleanUrl = baseUrl.endsWith('/') ? baseUrl.slice(0, -1) : baseUrl;
    const apiBase = cleanUrl.endsWith('/api') ? cleanUrl : `${cleanUrl}/api`;

    return axios.create({
        baseURL: apiBase,
        ...offlineOnly('direct'),
        headers: {
            'Content-Type': 'application/json',
            ...deviceHeaders(),
            ...(token ? { 'Authorization': `Bearer ${token}` } : {})
        }
    });
};

// A request that has to outlive the page: axios's request is cancelled when the
// page is reloaded or closed, a keepalive fetch is not. Same address, token
// and device headers as the server's client; the answer is not read.
export function sendWhileLeaving(method: 'PUT' | 'POST', url: string, body: object, serverId?: string): void {
    const at = Date.now();
    const left = writeDownBeforeLeaving(url, body, serverId);
    const forget = () => { if (left) forgetLeftPlace(left); };
    if (isOffline()) {
        void import('../offline/offlineAnswers')
            .then(({ answerOffline }) => answerOffline({ method, path: url, body }))
            .then(forget)
            .catch(error => console.warn('Failed to keep a place', error));
        return;
    }
    try {
        const { baseUrl, server } = resolveClient(serverId);
        const token = requestToken(server);
        void fetch(`${baseUrl}${url}`, {
            method,
            keepalive: true,
            headers: {
                'Content-Type': 'application/json',
                ...(token ? { Authorization: `Bearer ${token}` } : {}),
                ...deviceHeaders(),
            },
            body: JSON.stringify(body),
        }).catch(() => keepUnsent(url, body, at, serverId)).then(forget);
    } catch {
        return;
    }
}

export const apiClient = {
    get: <T>(url: string, config?: VoraRequestConfig) => createServerClient(config?.serverId).get<T>(url, config),
    post: <T, D = unknown>(url: string, data?: D, config?: VoraRequestConfig) => createServerClient(config?.serverId).post<T>(url, data, config),
    put: <T, D = unknown>(url: string, data?: D, config?: VoraRequestConfig) => createServerClient(config?.serverId).put<T>(url, data, config),
    delete: <T>(url: string, config?: VoraRequestConfig) => createServerClient(config?.serverId).delete<T>(url, config),
};
