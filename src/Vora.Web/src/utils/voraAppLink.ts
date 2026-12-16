import { normalizeLinkCode } from './linkCode';

export function voraAppLink(serverUrl: string, code: string): string {
    const params = new URLSearchParams({ server: serverUrl.replace(/\/+$/, ''), code: normalizeLinkCode(code) });
    return `vora://link?${params.toString()}`;
}

export function hasVoraPhoneApp(userAgent: string = navigator.userAgent, touchPoints: number = navigator.maxTouchPoints ?? 0): boolean {
    if (/Android|iPhone|iPad|iPod/i.test(userAgent)) return true;
    return /Macintosh/i.test(userAgent) && touchPoints > 1;
}

export function isLinkPath(path: string | null): path is string {
    return !!path && (path === '/link' || path.startsWith('/link?') || path.startsWith('/link/'));
}

export function linkCodeOf(path: string | null): string | null {
    if (!isLinkPath(path)) return null;
    const query = path.indexOf('?');
    const code = query >= 0 ? new URLSearchParams(path.slice(query + 1)).get('code') : null;
    return code ? normalizeLinkCode(code) : null;
}
