const ALLOWED_PROTOCOLS = new Set(['http:', 'https:', 'blob:']);

const DATA_IMAGE = /^data:image\//i;

export function safeMediaUrl(raw: string | null | undefined): string | undefined {
    return parseUrl(raw, url => ALLOWED_PROTOCOLS.has(url.protocol));
}

export function safeImageUrl(raw: string | null | undefined): string | undefined {
    return parseUrl(raw, url => ALLOWED_PROTOCOLS.has(url.protocol) || DATA_IMAGE.test(url.href));
}

function parseUrl(raw: string | null | undefined, isAllowed: (url: URL) => boolean): string | undefined {
    const trimmed = raw?.trim();
    if (!trimmed) return undefined;
    try {
        const url = new URL(trimmed, window.location.origin);
        return isAllowed(url) ? url.href.replace(/</g, '%3C').replace(/>/g, '%3E') : undefined;
    } catch {
        return undefined;
    }
}
