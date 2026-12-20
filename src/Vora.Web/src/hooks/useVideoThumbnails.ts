import { useCallback, useEffect, useMemo, useRef, useState, type RefObject } from 'react';
import { useSignalREvent } from './useSignalREvent';
import { serverVault } from '../utils/serverVault';
import { StorageKeys } from '../utils/storageKeys';

export interface ThumbnailCue {
    start: number;
    end: number;
    x: number;
    y: number;
    width: number;
    height: number;
    sheet: number | null;
}

export interface WholeSprite {
    image: ArrayBuffer;
    cues: ThumbnailCue[];
    width: number;
    height: number;
}

const NoCues: ThumbnailCue[] = [];

interface ParsedThumbnails {
    cues: ThumbnailCue[];
    width: number;
    height: number;
    sheetUrls: Map<number | null, string>;
}

const sheetOf = (image: string): number | null => {
    const match = /[?&]sheet=(\d+)/.exec(image);
    return match ? parseInt(match[1], 10) : null;
};

const parseCueTime = (raw: string): number => {
    const parts = raw.trim().split(':');
    if (parts.length !== 3) return 0;
    const [h, m, sMs] = parts;
    const [s, ms] = sMs.split('.');
    return parseInt(h, 10) * 3600 + parseInt(m, 10) * 60 + parseInt(s, 10) + (ms ? parseInt(ms, 10) / 1000 : 0);
};

const parseVtt = (vtt: string): { cues: ThumbnailCue[]; width: number; height: number } | null => {
    const lines = vtt.split(/\r?\n/);
    const cues: ThumbnailCue[] = [];
    let width = 0;
    let height = 0;

    for (let i = 0; i < lines.length; i++) {
        const line = lines[i];
        if (!line.includes('-->')) continue;
        const [startRaw, endRaw] = line.split('-->').map(s => s.trim());
        const start = parseCueTime(startRaw);
        const end = parseCueTime(endRaw);

        let payload = '';
        for (let j = i + 1; j < lines.length; j++) {
            if (lines[j].trim() === '') break;
            payload += lines[j].trim();
        }
        if (!payload) continue;

        const hashIdx = payload.indexOf('#xywh=');
        if (hashIdx === -1) continue;
        const [xRaw, yRaw, wRaw, hRaw] = payload.substring(hashIdx + 6).split(',').map(s => parseInt(s, 10));
        if ([xRaw, yRaw, wRaw, hRaw].some(n => Number.isNaN(n))) continue;

        cues.push({ start, end, x: xRaw, y: yRaw, width: wRaw, height: hRaw, sheet: sheetOf(payload.substring(0, hashIdx)) });
        width = wRaw;
        height = hRaw;
    }

    if (cues.length === 0) return null;
    return { cues, width, height };
};

const resolveApiBase = (serverId?: string): { baseUrl: string; token: string | null } => {
    const server = serverId ? serverVault.getServer(serverId) : serverVault.getActiveServer();
    const baseUrl = server ? `${server.url}/api` : (import.meta.env.VITE_API_BASE_URL || 'http://localhost:5000/api');
    const token = server?.token || localStorage.getItem(StorageKeys.profileToken) || localStorage.getItem(StorageKeys.accountToken);
    return { baseUrl, token: token && token !== 'undefined' && token !== 'null' ? token : null };
};

const thumbnailRequest = (mediaItemId: string, partId: string | null | undefined, serverId: string | undefined) => {
    const { baseUrl, token } = resolveApiBase(serverId);
    const headers: Record<string, string> = token ? { Authorization: `Bearer ${token}` } : {};
    const address = (file: string, query: Record<string, string>) => {
        const params = new URLSearchParams(partId ? { partId, ...query } : query).toString();
        return `${baseUrl}/media/${mediaItemId}/${file}${params ? `?${params}` : ''}`;
    };
    return { headers, address };
};

export async function loadWholeSprite(mediaItemId: string, partId: string | null | undefined, serverId: string | undefined): Promise<WholeSprite | null> {
    const { headers, address } = thumbnailRequest(mediaItemId, partId, serverId);
    const vttRes = await fetch(address('thumbnails.vtt', {}), { headers });
    if (!vttRes.ok) return null;
    const parsed = parseVtt(await vttRes.text());
    if (!parsed) return null;
    const spriteRes = await fetch(address('thumbnails.jpg', {}), { headers });
    if (!spriteRes.ok) return null;
    return { image: await spriteRes.arrayBuffer(), cues: parsed.cues, width: parsed.width, height: parsed.height };
}

const replaceBlobs = (blobs: RefObject<string[]>, urls: string[]) => {
    for (const url of blobs.current) URL.revokeObjectURL(url);
    blobs.current = urls;
};

export function useVideoThumbnails(mediaItemId: string | undefined | null, partId?: string | null, serverId?: string) {
    const [data, setData] = useState<ParsedThumbnails | null>(null);
    const currentBlobsRef = useRef<string[]>([]);

    const load = useCallback(async () => {
        if (!mediaItemId) {
            replaceBlobs(currentBlobsRef, []);
            setData(null);
            return;
        }

        try {
            const { headers, address } = thumbnailRequest(mediaItemId, partId, serverId);
            const vttRes = await fetch(address('thumbnails.vtt', { sheets: 'true' }), { headers });
            if (!vttRes.ok) {
                replaceBlobs(currentBlobsRef, []);
                setData(null);
                return;
            }
            const parsed = parseVtt(await vttRes.text());
            if (!parsed) { setData(null); return; }

            const sheets = [...new Set(parsed.cues.map(cue => cue.sheet))];
            const images = await Promise.all(sheets.map(async sheet => {
                const res = await fetch(address('thumbnails.jpg', sheet === null ? {} : { sheet: String(sheet) }), { headers });
                return res.ok ? { sheet, url: URL.createObjectURL(await res.blob()) } : null;
            }));
            const loaded = images.filter((image): image is { sheet: number | null; url: string } => image !== null);
            if (loaded.length !== sheets.length) {
                for (const image of loaded) URL.revokeObjectURL(image.url);
                setData(null);
                return;
            }

            replaceBlobs(currentBlobsRef, loaded.map(image => image.url));
            setData({ cues: parsed.cues, width: parsed.width, height: parsed.height, sheetUrls: new Map(loaded.map(image => [image.sheet, image.url])) });
        } catch {
            setData(null);
        }
    }, [mediaItemId, partId, serverId]);

    const loadRef = useRef(load);
    useEffect(() => {
        loadRef.current = load;
    });

    useEffect(() => {
        void loadRef.current();
    }, [mediaItemId, partId, serverId]);

    useEffect(() => () => replaceBlobs(currentBlobsRef, []), []);

    useSignalREvent<string>('VideoThumbnailsReady', useCallback((updatedId: string) => {
        if (!mediaItemId) return;
        if (updatedId === mediaItemId) void loadRef.current();
    }, [mediaItemId]));

    const findCue = useCallback((timeSec: number): ThumbnailCue | null => {
        if (!data || data.cues.length === 0) return null;
        let lo = 0, hi = data.cues.length - 1;
        while (lo <= hi) {
            const mid = (lo + hi) >> 1;
            const c = data.cues[mid];
            if (timeSec < c.start) hi = mid - 1;
            else if (timeSec >= c.end) lo = mid + 1;
            else return c;
        }
        return data.cues[Math.min(lo, data.cues.length - 1)] ?? null;
    }, [data]);

    const imageFor = useCallback((cue: ThumbnailCue | null): string =>
        (cue && data?.sheetUrls.get(cue.sheet)) ?? '', [data]);

    const wholeSprite = useCallback((): Promise<WholeSprite | null> =>
        mediaItemId ? loadWholeSprite(mediaItemId, partId, serverId).catch(() => null) : Promise.resolve(null), [mediaItemId, partId, serverId]);

    return useMemo(() => ({
        available: !!data,
        cues: data?.cues ?? NoCues,
        width: data?.width ?? 0,
        height: data?.height ?? 0,
        imageFor,
        wholeSprite,
        findCue
    }), [data, findCue, imageFor, wholeSprite]);
}
