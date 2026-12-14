import type { MarkerSource } from '../../../api/Media/libraryService';

export type { MarkerSource };

export interface MarkerSourceOption {
    value: MarkerSource;
    label: string;
    help: string;
}

export const MARKER_SOURCES: readonly MarkerSourceOption[] = [
    {
        value: 'Off',
        label: 'Off',
        help: 'No markers are looked for, online or on this server. Markers already saved stay until you delete them from Marker coverage.',
    },
    {
        value: 'ServerDetection',
        label: 'Detect on this server',
        help: 'Intros and credits come from chapters, audio fingerprints and silence and black frames, using this server’s CPU or GPU. Nothing is sent anywhere.',
    },
    {
        value: 'OnlinePreferred',
        label: 'Online first, then this server',
        help: 'Markers from marker providers such as TheIntroDB come first. This server only looks for an intro or credits no provider had.',
    },
    {
        value: 'OnlineOnly',
        label: 'Online providers only',
        help: 'Only markers from marker providers are used, and this server never decodes a file to find them.',
    },
];

export const looksOnline = (source: MarkerSource): boolean => source === 'OnlinePreferred' || source === 'OnlineOnly';
