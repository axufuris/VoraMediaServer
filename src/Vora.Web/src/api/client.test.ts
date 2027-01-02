import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { apiBaseUrlForServer, createServerClient, clearApiClientCache, getResponseStatus, profileIdForServer, tokenClaimsForServer, tokenForServer, userIdForServer } from './client';
import { serverVault, type VoraServer } from '../utils/serverVault';
import { getAccountIdFromToken, getProfileIdFromToken } from '../utils/storageKeys';

afterEach(() => window.history.pushState({}, '', '/'));

describe('getResponseStatus', () => {
    it('returns the response status for axios errors', () => {
        const axiosError = {
            isAxiosError: true,
            response: { status: 401 },
            name: 'AxiosError',
            message: 'Unauthorized',
            toJSON: () => ({}),
        };
        expect(getResponseStatus(axiosError)).toBe(401);
    });

    it('returns undefined for axios errors without a response', () => {
        const axiosError = {
            isAxiosError: true,
            name: 'AxiosError',
            message: 'Network Error',
            toJSON: () => ({}),
        };
        expect(getResponseStatus(axiosError)).toBeUndefined();
    });

    it('returns undefined for non-axios errors', () => {
        expect(getResponseStatus(new Error('plain'))).toBeUndefined();
        expect(getResponseStatus('string error')).toBeUndefined();
        expect(getResponseStatus(null)).toBeUndefined();
    });
});

describe('createServerClient caching', () => {
    beforeEach(() => {
        clearApiClientCache();
        localStorage.clear();
        sessionStorage.clear();
    });

    afterEach(() => {
        clearApiClientCache();
    });

    it('returns the same instance for repeated calls with the same serverId', () => {
        serverVault.addOrUpdateServer({
            id: 'server-a',
            name: 'A',
            url: 'http://localhost:5000',
            token: 'token-a',
            profileId: 'profile-a',
            isAdmin: false,
        });

        const first = createServerClient('server-a');
        const second = createServerClient('server-a');

        expect(first).toBe(second);
    });

    it('returns different instances for different serverIds', () => {
        serverVault.addOrUpdateServer({
            id: 'server-a',
            name: 'A',
            url: 'http://a',
            token: 'ta',
            profileId: 'pa',
            isAdmin: false,
        });
        serverVault.addOrUpdateServer({
            id: 'server-b',
            name: 'B',
            url: 'http://b',
            token: 'tb',
            profileId: 'pb',
            isAdmin: false,
        });

        const a = createServerClient('server-a');
        const b = createServerClient('server-b');

        expect(a).not.toBe(b);
        expect(a.defaults.baseURL).toBe('http://a/api');
        expect(b.defaults.baseURL).toBe('http://b/api');
    });

    it('clearApiClientCache forces a fresh instance on next call', () => {
        serverVault.addOrUpdateServer({
            id: 'server-a',
            name: 'A',
            url: 'http://localhost:5000',
            token: 'token-a',
            profileId: 'profile-a',
            isAdmin: false,
        });

        const first = createServerClient('server-a');
        clearApiClientCache();
        const afterClear = createServerClient('server-a');

        expect(afterClear).not.toBe(first);
    });
});

describe('createServerClient request interceptor', () => {
    beforeEach(() => {
        clearApiClientCache();
        localStorage.clear();
        sessionStorage.clear();
    });

    it('attaches a Bearer token from the server vault when serverId is provided', async () => {
        serverVault.addOrUpdateServer({
            id: 'server-c',
            name: 'C',
            url: 'http://c',
            token: 'vault-token',
            profileId: 'pc',
            isAdmin: false,
        });
        localStorage.setItem('device_id', 'dev-1');

        const instance = createServerClient('server-c');

        const config = { headers: {} as Record<string, string>, url: '/x', method: 'get' };
        // axios v1 stores interceptors on `.handlers`; invoke the registered fulfilled handler.
        // @ts-expect-error - private structure used for whitebox test
        const requestHandlers = instance.interceptors.request.handlers as { fulfilled: (c: typeof config) => typeof config }[];
        const fulfilled = requestHandlers[0].fulfilled;

        const result = fulfilled(config);

        expect(result.headers['Authorization']).toBe('Bearer vault-token');
        expect(result.headers['X-Vora-Device-Id']).toBe('dev-1');
        expect(result.headers['X-Vora-Client']).toBe('Vora Web');
    });

    it('names its time zone, also before it has a device id', () => {
        const instance = createServerClient();
        const config = { headers: {} as Record<string, string>, url: '/x', method: 'get' };
        // @ts-expect-error - private structure used for whitebox test
        const requestHandlers = instance.interceptors.request.handlers as { fulfilled: (c: typeof config) => typeof config }[];

        const result = requestHandlers[0].fulfilled(config);

        expect(result.headers['X-Vora-Time-Zone']).toBe(Intl.DateTimeFormat().resolvedOptions().timeZone);
        expect(result.headers['X-Vora-Device-Id']).toBeUndefined();
    });

    it('falls back to localStorage profile token when no server vault entry', async () => {
        localStorage.setItem('profile_token', 'fallback-token');
        localStorage.setItem('device_id', 'dev-1');

        const instance = createServerClient();

        const config = { headers: {} as Record<string, string>, url: '/x', method: 'get' };
        // @ts-expect-error - private structure used for whitebox test
        const requestHandlers = instance.interceptors.request.handlers as { fulfilled: (c: typeof config) => typeof config }[];
        const result = requestHandlers[0].fulfilled(config);

        expect(result.headers['Authorization']).toBe('Bearer fallback-token');
    });

    it('strips Authorization when token literal is the string "undefined"', async () => {
        // serverVault entry with no real token but device id present
        localStorage.setItem('profile_token', 'undefined');
        localStorage.setItem('device_id', 'dev-1');

        const instance = createServerClient();
        const config = { headers: { Authorization: 'Bearer leftover' } as Record<string, string>, url: '/x', method: 'get' };
        // @ts-expect-error - private structure used for whitebox test
        const requestHandlers = instance.interceptors.request.handlers as { fulfilled: (c: typeof config) => typeof config }[];
        const result = requestHandlers[0].fulfilled(config);

        expect(result.headers['Authorization']).toBeUndefined();
    });
});

describe('createServerClient response interceptor 401 handling', () => {
    beforeEach(() => {
        clearApiClientCache();
        localStorage.clear();
        sessionStorage.clear();
        // JSDOM defaults pathname to '/' which is not '/login', so the redirect block
        // would call window.location.assign. We stub it via vi.stubGlobal to avoid the
        // non-configurable property restriction on window.location.
        vi.stubGlobal('location', { ...window.location, pathname: '/dashboard', assign: vi.fn() });
    });

    afterEach(() => {
        vi.unstubAllGlobals();
    });

    it('clears auth-related localStorage and redirects to /login on 401', async () => {
        localStorage.setItem('profile_token', 'will-be-cleared');
        localStorage.setItem('account_token', 'will-be-cleared');
        localStorage.setItem('is_server_admin', 'true');
        localStorage.setItem('is_profile_admin', 'true');

        const instance = createServerClient();
        // @ts-expect-error - private structure used for whitebox test
        const responseHandlers = instance.interceptors.response.handlers as { rejected: (err: unknown) => unknown }[];
        const rejected = responseHandlers[0].rejected;

        const fakeAxiosError = {
            isAxiosError: true,
            response: { status: 401 },
            name: 'AxiosError',
            message: 'Unauthorized',
            toJSON: () => ({}),
        };

        await expect(rejected(fakeAxiosError)).rejects.toBe(fakeAxiosError);

        expect(localStorage.getItem('profile_token')).toBeNull();
        expect(localStorage.getItem('account_token')).toBeNull();
        expect(localStorage.getItem('is_server_admin')).toBeNull();
        expect(localStorage.getItem('is_profile_admin')).toBeNull();
    });

    it('does not clear storage on non-401 errors', async () => {
        localStorage.setItem('profile_token', 'keep-me');

        const instance = createServerClient();
        // @ts-expect-error - private structure used for whitebox test
        const responseHandlers = instance.interceptors.response.handlers as { rejected: (err: unknown) => unknown }[];
        const rejected = responseHandlers[0].rejected;

        const fakeAxiosError = {
            isAxiosError: true,
            response: { status: 500 },
            name: 'AxiosError',
            message: 'Server Error',
            toJSON: () => ({}),
        };

        await expect(rejected(fakeAxiosError)).rejects.toBe(fakeAxiosError);

        expect(localStorage.getItem('profile_token')).toBe('keep-me');
    });
});

describe('profileIdForServer', () => {
    const tokenFor = (profileId: string) => `header.${btoa(JSON.stringify({ sub: profileId }))}.signature`;

    const vaultServer = (id: string, token: string, profileId: string): VoraServer =>
        ({ id, name: id, url: `http://${id}`, token, profileId, isAdmin: false });

    const sentToken = (serverId?: string): string | undefined => {
        const config = { headers: {} as Record<string, string>, url: '/x', method: 'get' };
        // @ts-expect-error - private structure used for whitebox test
        const requestHandlers = createServerClient(serverId).interceptors.request.handlers as { fulfilled: (c: typeof config) => typeof config }[];
        const authorization = requestHandlers[0].fulfilled(config).headers['Authorization'];
        return authorization?.replace('Bearer ', '');
    };

    beforeEach(() => {
        clearApiClientCache();
        localStorage.clear();
        sessionStorage.clear();
        localStorage.setItem('profile_token', tokenFor('primary-profile'));
    });

    afterEach(() => {
        clearApiClientCache();
    });

    it('names the profile in the vault token of the server the request goes to, not the primary one', () => {
        serverVault.addOrUpdateServer(vaultServer('home', tokenFor('primary-profile'), 'primary-profile'));
        serverVault.addOrUpdateServer(vaultServer('second', tokenFor('second-profile'), 'second-profile'));
        serverVault.setActiveServerId('home');

        expect(profileIdForServer('second')).toBe('second-profile');
        expect(getProfileIdFromToken(sentToken('second'))).toBe('second-profile');
        expect(profileIdForServer('home')).toBe('primary-profile');
    });

    it('names the active vault server profile when no server is given', () => {
        serverVault.addOrUpdateServer(vaultServer('home', tokenFor('primary-profile'), 'primary-profile'));
        serverVault.addOrUpdateServer(vaultServer('second', tokenFor('second-profile'), 'second-profile'));
        serverVault.setActiveServerId('second');

        expect(profileIdForServer()).toBe('second-profile');
        expect(getProfileIdFromToken(sentToken())).toBe('second-profile');
    });

    it('names the primary profile when there is no vault at all, as today', () => {
        expect(profileIdForServer()).toBe('primary-profile');
        expect(profileIdForServer('unknown-server')).toBe('primary-profile');
        expect(getProfileIdFromToken(sentToken('unknown-server'))).toBe('primary-profile');
    });

    it('names the pending token profile while signing in to a new server', () => {
        window.history.pushState({}, '', '/profiles');
        serverVault.addOrUpdateServer(vaultServer('home', tokenFor('primary-profile'), 'primary-profile'));
        serverVault.setActiveServerId('home');
        sessionStorage.setItem('pending_server_url', 'http://new');
        sessionStorage.setItem('pending_user_token', tokenFor('pending-profile'));

        expect(profileIdForServer()).toBe('pending-profile');
        expect(getProfileIdFromToken(sentToken())).toBe('pending-profile');
    });

    it('prefers the pending token to the stored profile token when no vault server matches', () => {
        window.history.pushState({}, '', '/profiles');
        sessionStorage.setItem('pending_user_token', tokenFor('pending-profile'));

        expect(profileIdForServer()).toBe('pending-profile');
        expect(getProfileIdFromToken(sentToken())).toBe('pending-profile');
    });

    it('falls back to the vault profileId when the token carries no profile', () => {
        serverVault.addOrUpdateServer(vaultServer('second', 'opaque-token', 'second-profile'));

        expect(profileIdForServer('second')).toBe('second-profile');
        expect(sentToken('second')).toBe('opaque-token');
    });

    it('is null when no token names a profile and the vault has none', () => {
        localStorage.removeItem('profile_token');

        expect(profileIdForServer()).toBeNull();
    });

    it('keeps naming the profile the request carries after the vault token changes', () => {
        serverVault.addOrUpdateServer(vaultServer('home', tokenFor('old-profile'), 'old-profile'));
        serverVault.setActiveServerId('home');
        expect(getProfileIdFromToken(sentToken())).toBe('old-profile');

        serverVault.addOrUpdateServer(vaultServer('home', tokenFor('new-profile'), 'new-profile'));

        expect(profileIdForServer()).toBe('new-profile');
        expect(getProfileIdFromToken(sentToken())).toBe('new-profile');
    });
});

describe('userIdForServer and tokenClaimsForServer', () => {
    const tokenFor = (claims: Record<string, string>) => `header.${btoa(JSON.stringify(claims))}.signature`;
    const primaryToken = tokenFor({ sub: 'primary-profile', accountId: 'primary-account', canRecordLiveTv: 'False' });
    const secondToken = tokenFor({ sub: 'second-profile', accountId: 'second-account', canRecordLiveTv: 'True' });

    const vaultServer = (id: string, token: string, profileId: string): VoraServer =>
        ({ id, name: id, url: `http://${id}`, token, profileId, isAdmin: false });

    const sentToken = (serverId?: string): string | undefined => {
        const config = { headers: {} as Record<string, string>, url: '/x', method: 'get' };
        // @ts-expect-error - private structure used for whitebox test
        const requestHandlers = createServerClient(serverId).interceptors.request.handlers as { fulfilled: (c: typeof config) => typeof config }[];
        return requestHandlers[0].fulfilled(config).headers['Authorization']?.replace('Bearer ', '');
    };

    beforeEach(() => {
        clearApiClientCache();
        localStorage.clear();
        sessionStorage.clear();
        localStorage.setItem('profile_token', primaryToken);
        localStorage.setItem('user_id', 'primary-account');
        serverVault.addOrUpdateServer(vaultServer('home', primaryToken, 'primary-profile'));
        serverVault.addOrUpdateServer(vaultServer('second', secondToken, 'second-profile'));
        serverVault.setActiveServerId('home');
    });

    afterEach(() => {
        clearApiClientCache();
    });

    it('names the account in the token sent to a second server, not the stored primary user id', () => {
        expect(userIdForServer('second')).toBe('second-account');
        expect(getAccountIdFromToken(sentToken('second'))).toBe('second-account');
    });

    it('names the primary account on the primary server, as before', () => {
        expect(userIdForServer()).toBe('primary-account');
        expect(userIdForServer('home')).toBe('primary-account');
    });

    it('names the active server account when no server is given', () => {
        serverVault.setActiveServerId('second');

        expect(userIdForServer()).toBe('second-account');
        expect(getAccountIdFromToken(sentToken())).toBe('second-account');
    });

    it('takes the account from an account token, which names it in accountId and sub alike', () => {
        window.history.pushState({}, '', '/profiles');
        localStorage.removeItem('profile_token');
        localStorage.removeItem('user_id');
        serverVault.clearVault();
        localStorage.setItem('account_token', tokenFor({ sub: 'account-only', accountId: 'account-only', type: 'account_level' }));

        expect(userIdForServer()).toBe('account-only');
    });

    it('falls back to the stored user id when the token names no account', () => {
        serverVault.addOrUpdateServer(vaultServer('second', 'opaque-token', 'second-profile'));

        expect(userIdForServer('second')).toBe('primary-account');
    });

    it("reads the permission claims from that server's token", () => {
        expect(tokenClaimsForServer('second')?.canRecordLiveTv).toBe('True');
        expect(tokenClaimsForServer()?.canRecordLiveTv).toBe('False');
    });

    it('has no claims when no token is stored', () => {
        localStorage.removeItem('profile_token');
        serverVault.clearVault();

        expect(tokenClaimsForServer()).toBeNull();
    });
});

describe("an account's own sign-in", () => {
    const openPage = (path: string) => window.history.pushState({}, '', path);

    beforeEach(() => {
        localStorage.clear();
        sessionStorage.clear();
    });

    const saveServer = (token: string) => {
        serverVault.addOrUpdateServer({ id: 'home', name: 'Home', url: 'https://home.example.com', token, profileId: 'p', isAdmin: false });
        serverVault.setActiveServerId('home');
    };

    it.each(['/', '/library/1', '/server/home', '/admin/users', '/account', '/profiles-of-others'])('is never sent from %s', page => {
        localStorage.setItem('account_token', 'account');
        sessionStorage.setItem('pending_user_token', 'account');
        openPage(page);

        expect(tokenForServer()).toBeNull();
        expect(tokenForServer('removed-server')).toBeNull();
    });

    it.each(['/profiles', '/link', '/login/external'])('is sent from %s', page => {
        localStorage.setItem('account_token', 'account');
        openPage(page);

        expect(tokenForServer()).toBe('account');
    });

    it('is not sent by what a page still asks for after its profile was signed out', () => {
        localStorage.setItem('profile_token', 'profile');
        localStorage.setItem('account_token', 'account');
        sessionStorage.setItem('pending_user_token', 'account');
        openPage('/');
        const client = createServerClient();
        const sent = () => {
            const config = { headers: {} as Record<string, string>, url: '/home/rows', method: 'get' };
            // @ts-expect-error - private structure used for whitebox test
            const handlers = client.interceptors.request.handlers as { fulfilled: (c: typeof config) => typeof config }[];
            return handlers[0].fulfilled(config).headers['Authorization'];
        };
        expect(sent()).toBe('Bearer profile');

        localStorage.removeItem('profile_token');

        expect(sent()).toBeUndefined();
    });

    it('keeps the chosen profile for what a page still asks for while the profiles open', () => {
        saveServer('profile');
        localStorage.setItem('profile_token', 'profile');
        localStorage.setItem('account_token', 'account');
        openPage('/profiles');

        expect(tokenForServer()).toBe('profile');
        expect(tokenForServer('home')).toBe('profile');
    });

    it('does not take the place of the chosen profile when another sign-in is waiting in the tab', () => {
        saveServer('profile');
        sessionStorage.setItem('pending_server_url', 'https://other.example.com');
        sessionStorage.setItem('pending_user_token', 'account');

        openPage('/library/1');
        expect(tokenForServer()).toBe('profile');
        expect(apiBaseUrlForServer()).toBe('https://home.example.com/api');

        openPage('/profiles');
        expect(tokenForServer()).toBe('account');
        expect(apiBaseUrlForServer()).toBe('https://other.example.com/api');
    });
});
