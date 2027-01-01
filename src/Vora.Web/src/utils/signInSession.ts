import type { AuthResponse } from '../api/Auth/authService';
import { StorageKeys, SessionKeys } from './storageKeys';
import { peekPostSignIn } from './postSignInRedirect';
import { isLinkPath } from './voraAppLink';

const SIGN_IN_PATHS = ['/login', '/register', '/setup', '/forgot-password', '/reset-password', '/confirm-email', '/profiles', '/link'];

// An account's own sign-in is only for the pages before a profile is chosen. Everywhere else it would show one
// profile what belongs to another, so a page without a profile's sign-in asks without any and is sent to sign in.
export function mayAskAsAccount(): boolean {
    const { pathname } = window.location;
    return SIGN_IN_PATHS.some(path => pathname === path || pathname.startsWith(`${path}/`));
}

export function storeAccountSession(serverUrl: string, serverName: string | undefined, auth: AuthResponse): void {
    sessionStorage.setItem(SessionKeys.pendingServerUrl, serverUrl);
    sessionStorage.setItem('pending_server_name', serverName || 'Vora Server');
    sessionStorage.setItem(SessionKeys.pendingUserToken, auth.accessToken);
    sessionStorage.setItem('pending_user_id', auth.userId);

    localStorage.setItem(StorageKeys.accountToken, auth.accessToken);
    localStorage.setItem(StorageKeys.userId, auth.userId);
}

export function hasPendingAccountSession(): boolean {
    return !!sessionStorage.getItem(SessionKeys.pendingServerUrl) && !!sessionStorage.getItem(SessionKeys.pendingUserToken);
}

export function pathAfterAccountSignIn(): string {
    const remembered = peekPostSignIn();
    return isLinkPath(remembered) && hasPendingAccountSession() ? remembered : '/profiles';
}
