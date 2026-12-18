import { StorageKeys } from './storageKeys';
import { profileIdForServer } from '../api/client';

export interface DeviceCapabilities {
    videoCodecs: string[];
    audioCodecs: string[];
    containers: string[];
    maxAudioChannels: number;
    detectedAudioChannels: number;
    pickedAudioChannels: number;
    playsAnyAudioLayout: boolean;
    canSwitchAudioTracks: boolean;
    hlsVideoCodecs: string[];
    // Audio the server copies into HLS only as fragmented MP4 (FLAC). Left out,
    // the server converts it.
    hlsAudioCodecs?: string[];
    // The player reads the Dolby Vision record from a fragmented MP4 init
    // segment, so the server keeps Dolby Vision in an HLS copy.
    hlsDolbyVision?: boolean;
    clientBandwidthKbps: number;
    requestedClientBitrateKbps: number;
    requestedMaxResolution: number;
    requestedMaxWidth: number;
    // The screen, in physical pixels and landscape. A hint, not a limit: the
    // server never transcodes because the screen is smaller than the file, but
    // a transcode it has to make anyway is sized to it.
    displayWidth: number;
    displayHeight: number;
    // The connection to the server as measured by utils/connectionSpeed (0 when
    // not measured). Client Preference and Bitrate keep a stream within it.
    measuredBandwidthKbps: number;
    supportedHdrFormats: string[];
    // The Dolby Vision profiles the decoder plays, apart from what the screen
    // shows. Empty when unknown: the server then takes 5 and 8.
    dolbyVisionProfiles: number[];
    maxVideoBitDepth: number;
    rendersImageSubtitles?: boolean;
}

interface ExtendedWindow extends Window {
    webkitAudioContext?: typeof AudioContext;
}

interface ExtendedNavigator extends Navigator {
    connection?: {
        downlink?: number;
    };
}

interface HdrVideoConfiguration {
    contentType: string;
    width: number;
    height: number;
    bitrate: number;
    framerate: number;
    transferFunction?: string;
    colorGamut?: string;
}

const mseSupports = (mimeType: string): boolean => {
    try {
        return !!(window.MediaSource && MediaSource.isTypeSupported && MediaSource.isTypeSupported(mimeType));
    } catch (error: unknown) {
        console.warn(`MediaSource.isTypeSupported failed for ${mimeType}`, error);
        return false;
    }
};

const displayIsHdr = (): boolean => {
    try {
        return typeof window.matchMedia === 'function' && window.matchMedia('(dynamic-range: high)').matches;
    } catch {
        return false;
    }
};

// HEVC Main10 (10-bit) — the decoder HDR10/HLG playback needs.
const HEVC_MAIN10 = 'video/mp4; codecs="hev1.2.4.L153.B0"';
// Dolby Vision (best-effort, mostly Apple). HDR10+ has no reliable browser
// detection API, so it is intentionally never reported.
const DOLBY_VISION = 'video/mp4; codecs="dvh1.05.06"';

const supportsDolbyVision = (): boolean => mseSupports(DOLBY_VISION);

const DOLBY_VISION_PROFILES: ReadonlyArray<readonly [number, string]> = [
    [5, DOLBY_VISION],
    [7, 'video/mp4; codecs="dvhe.07.06"'],
    [8, 'video/mp4; codecs="dvh1.08.06"'],
];

export const detectDolbyVisionProfiles = (): number[] =>
    DOLBY_VISION_PROFILES.filter(([, mimeType]) => mseSupports(mimeType)).map(([profile]) => profile);

// The server's HLS is MPEG-TS. hls.js plays it whenever Media Source can take
// H.264, and repackages each segment for Media Source, so HEVC copied into a
// segment plays only when Media Source takes HEVC too. Without Media Source the
// browser's own HLS player is used, and it plays HEVC only from fMP4.
const HLS_JS_BASELINE = 'video/mp4; codecs="avc1.42E01E,mp4a.40.2"';
const HEVC_IN_MEDIA_SOURCE = 'video/mp4; codecs="hvc1.1.6.L93.B0"';

export const detectHlsVideoCodecs = (): string[] =>
    mseSupports(HLS_JS_BASELINE) && mseSupports(HEVC_IN_MEDIA_SOURCE) ? ['h264', 'hevc'] : ['h264'];

// FLAC reaches the player as fLaC in fragmented MP4, which hls.js hands to
// Media Source as it is. Without Media Source it is converted.
export const detectHlsAudioCodecs = (): string[] =>
    mseSupports(HLS_JS_BASELINE) && (mseSupports('audio/mp4; codecs="flac"') || mseSupports('audio/mp4; codecs="fLaC"')) ? ['flac'] : [];

// Best-effort synchronous HDR detection: gates on the display actually being
// able to render HDR (dynamic-range: high), then assumes HDR10/HLG. Used by
// the synchronous scan (render-time consumers, which only read codec/channel
// fields) and as the fallback when navigator.mediaCapabilities is unavailable.
const detectHdrFormatsSync = (): string[] => {
    if (!displayIsHdr()) return [];
    const formats = ['HDR10', 'HLG'];
    if (supportsDolbyVision()) formats.push('DolbyVision');
    return formats;
};

// Precise async HDR probe via MediaCapabilities.decodingInfo. Returns [] when
// the display can't render HDR, the decodingInfo-verified set when the API is
// present, or the sync gate estimate when it isn't.
const probeHdrFormats = async (): Promise<string[]> => {
    if (!displayIsHdr()) return [];

    const mediaCapabilities = window.navigator.mediaCapabilities;
    if (!mediaCapabilities || typeof mediaCapabilities.decodingInfo !== 'function') {
        return detectHdrFormatsSync();
    }

    const base: HdrVideoConfiguration = {
        contentType: HEVC_MAIN10,
        colorGamut: 'rec2020',
        width: 3840,
        height: 2160,
        bitrate: 20_000_000,
        framerate: 30,
    };

    const formats: string[] = [];
    for (const [format, transferFunction] of [['HDR10', 'pq'], ['HLG', 'hlg']] as const) {
        try {
            const config = { type: 'media-source', video: { ...base, transferFunction } } as MediaDecodingConfiguration;
            const info = await mediaCapabilities.decodingInfo(config);
            if (info.supported) formats.push(format);
        } catch (error: unknown) {
            console.warn(`MediaCapabilities HDR probe failed for ${format}`, error);
        }
    }
    if (supportsDolbyVision()) formats.push('DolbyVision');

    return formats;
};

// Only the bitrate preference is folded into the raw scan (it's a plain
// request, not a device capability). The Max Resolution / Max Audio
// Channels caps are applied separately via applyUserCaps so the raw
// auto-detected device values stay intact.
export function readRequestedBitrateKbps(ids?: ProfileDeviceIds): number {
    let requestedClientBitrateKbps = 0;
    try {
        const { profileId, deviceId } = ids ?? getCurrentProfileDeviceIds();
        const savedPref = localStorage.getItem(`playback_prefs_${profileId}_${deviceId}`);

        if (savedPref) {
            try {
                const parsed = JSON.parse(savedPref);
                if (parsed.bitrate) requestedClientBitrateKbps = parsed.bitrate * 1000;
            } catch (error: unknown) {
                console.warn("Failed to parse playback prefs JSON, falling back to legacy format.", error);
                requestedClientBitrateKbps = parseInt(savedPref, 10) * 1000 || 0;
            }
        }
    } catch (error: unknown) {
        console.warn("Could not read client playback preferences.", error);
    }
    return requestedClientBitrateKbps;
}

export function readClientBandwidthKbps(): number {
    let clientBandwidthKbps = 100000;
    try {
        const nav = window.navigator as ExtendedNavigator;
        if (nav.connection?.downlink) {
            clientBandwidthKbps = Math.round(nav.connection.downlink * 1000);
        }
    } catch (error: unknown) {
        console.warn("Could not check client bandwidth.", error);
    }
    return clientBandwidthKbps;
}

export const scanDeviceCapabilitiesSync = (ids?: ProfileDeviceIds): DeviceCapabilities => {
    const videoCodecs: string[] = [];
    const audioCodecs: string[] = [];
    const containers: string[] = [];
    const maxAudioChannels = detectAudioOutputChannels();
    const requestedClientBitrateKbps = readRequestedBitrateKbps(ids);
    const clientBandwidthKbps = readClientBandwidthKbps();
    const requestedMaxResolution = 0;
    const requestedMaxWidth = 0;

    const videoTests = {
        'h264': 'video/mp4; codecs="avc1.42E01E"',
        'hevc': 'video/mp4; codecs="hev1.1.6.L93.B0"',
        'vp9': 'video/webm; codecs="vp09.00.10.08"',
        'av1': 'video/mp4; codecs="av01.0.04M.08"'
    };

    const audioTests = {
        'aac': 'audio/mp4; codecs="mp4a.40.2"',
        'ac3': 'audio/mp4; codecs="ac-3"',
        'eac3': 'audio/mp4; codecs="ec-3"',
        'opus': 'audio/webm; codecs="opus"',
        'flac': 'audio/flac',
        'mp3': 'audio/mpeg'
    };

    const containerTests = {
        'mp4': 'video/mp4',
        'webm': 'video/webm',
        'mkv': 'video/x-matroska',
        'hls': 'application/x-mpegURL'
    };

    const checkCodecSupport = (mimeType: string) => {
        const video = document.createElement('video');
        const canPlay = video.canPlayType(mimeType);
        if (canPlay === 'probably' || canPlay === 'maybe') return true;

        if (window.MediaSource && MediaSource.isTypeSupported) {
            try {
                return MediaSource.isTypeSupported(mimeType);
            } catch (error: unknown) {
                console.warn(`MediaSource check failed for ${mimeType}`, error);
                return false;
            }
        }
        return false;
    };

    const checkContainerSupport = (mimeType: string) => {
        const video = document.createElement('video');
        const result = video.canPlayType(mimeType);
        return result === 'probably' || result === 'maybe';
    };

    for (const [codec, mime] of Object.entries(videoTests)) {
        if (checkCodecSupport(mime)) videoCodecs.push(codec);
    }
    for (const [codec, mime] of Object.entries(audioTests)) {
        if (checkCodecSupport(mime)) audioCodecs.push(codec);
    }
    for (const [container, mime] of Object.entries(containerTests)) {
        if (checkContainerSupport(mime)) containers.push(container);
    }

    const video = document.createElement('video');
    if (video.canPlayType('application/vnd.apple.mpegurl')) {
        if (!containers.includes('hls')) containers.push('hls');
    }

    const supportedHdrFormats = detectHdrFormatsSync();
    const dolbyVisionProfiles = detectDolbyVisionProfiles();

    // 10-bit decode capability (independent of whether the display is HDR):
    // HEVC Main10, VP9 Profile 2, or AV1 Main 10-bit.
    const supports10Bit = mseSupports(HEVC_MAIN10)
        || mseSupports('video/webm; codecs="vp09.02.10.10.10.01.09.16.09.00"')
        || mseSupports('video/mp4; codecs="av01.0.08M.10"');
    const maxVideoBitDepth = supports10Bit ? 10 : 8;

    let displayWidth = 0;
    let displayHeight = 0;
    try {
        const pixelRatio = window.devicePixelRatio || 1;
        displayWidth = Math.round(Math.max(screen.width, screen.height) * pixelRatio);
        displayHeight = Math.round(Math.min(screen.width, screen.height) * pixelRatio);
    } catch (error: unknown) {
        console.warn("Could not read the screen size.", error);
    }

    return { videoCodecs, audioCodecs, containers, maxAudioChannels, detectedAudioChannels: maxAudioChannels, pickedAudioChannels: 0, playsAnyAudioLayout: true, canSwitchAudioTracks: false, hlsVideoCodecs: detectHlsVideoCodecs(), hlsAudioCodecs: detectHlsAudioCodecs(), clientBandwidthKbps, requestedClientBitrateKbps, requestedMaxResolution, requestedMaxWidth, displayWidth, displayHeight, measuredBandwidthKbps: 0, supportedHdrFormats, dolbyVisionProfiles, maxVideoBitDepth };
};

export interface PlaybackPrefs {
    maxResolution: number;
    maxAudioChannels: number;
}

export interface ProfileDeviceIds {
    profileId: string;
    deviceId: string;
}

export function getCurrentProfileDeviceIds(serverId?: string): ProfileDeviceIds {
    let profileId = 'unknown';
    try {
        profileId = profileIdForServer(serverId) || 'unknown';
    } catch (error: unknown) {
        console.warn("Could not resolve profile id from token.", error);
    }
    const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';
    return { profileId, deviceId };
}

// Read the saved Max Resolution / Max Audio Channels for a profile+device.
// Missing/absent prefs default to 0 ("Original / device limit").
export function readPlaybackPrefs(profileId: string, deviceId: string): PlaybackPrefs {
    try {
        const saved = localStorage.getItem(`playback_prefs_${profileId}_${deviceId}`);
        if (saved) {
            const parsed = JSON.parse(saved);
            return {
                maxResolution: typeof parsed.maxResolution === 'number' ? parsed.maxResolution : 0,
                maxAudioChannels: typeof parsed.maxAudioChannels === 'number' ? parsed.maxAudioChannels : 0,
            };
        }
    } catch (error: unknown) {
        console.warn("Could not read playback prefs.", error);
    }
    return { maxResolution: 0, maxAudioChannels: 0 };
}

// The detected output and the viewer's pick travel to the server separately,
// because the server's streaming profile decides how far a pick may go.
// maxAudioChannels keeps the older single value (the lower of the two) for a
// server that predates the separate fields.
export function applyUserCaps(device: DeviceCapabilities, prefs: PlaybackPrefs): DeviceCapabilities {
    const effRes = prefs.maxResolution > 0
        ? device.requestedMaxResolution > 0 ? Math.min(prefs.maxResolution, device.requestedMaxResolution) : prefs.maxResolution
        : device.requestedMaxResolution;
    const pickedWidth = Math.round(prefs.maxResolution * 16 / 9);
    const effWidth = prefs.maxResolution > 0 && device.requestedMaxWidth > 0
        ? Math.min(pickedWidth, device.requestedMaxWidth)
        : prefs.maxResolution > 0 ? pickedWidth : device.requestedMaxWidth;
    const picked = Number.isInteger(prefs.maxAudioChannels) && prefs.maxAudioChannels > 0 && prefs.maxAudioChannels <= 8
        ? prefs.maxAudioChannels
        : 0;
    const maxAudioChannels = picked > 0 ? Math.min(picked, device.detectedAudioChannels) : device.detectedAudioChannels;
    return { ...device, requestedMaxResolution: effRes, requestedMaxWidth: effWidth, pickedAudioChannels: picked, maxAudioChannels };
}

// Single entry point for client-side track selection: raw device scan with the
// user's caps applied. Use this anywhere the client pre-picks tracks or shows
// a direct-play/transcode badge.
export function getEffectiveCapabilities(profileId: string, deviceId: string): DeviceCapabilities {
    return applyUserCaps(scanDeviceCapabilitiesSync({ profileId, deviceId }), readPlaybackPrefs(profileId, deviceId));
}

// Full capability scan for the paths that REPORT capabilities to the server
// (stream start, device-capabilities update). Replaces the HDR gate estimate
// with the precise MediaCapabilities.decodingInfo probe and applies the user's
// caps so the server sees the effective values.
export const scanDeviceCapabilities = async (serverId?: string): Promise<DeviceCapabilities> => {
    const ids = getCurrentProfileDeviceIds(serverId);
    const base = scanDeviceCapabilitiesSync(ids);
    const supportedHdrFormats = await probeHdrFormats();
    return applyUserCaps({ ...base, supportedHdrFormats }, readPlaybackPrefs(ids.profileId, ids.deviceId));
};

export function detectAudioOutputChannels(): number {
    try {
        const extWindow = window as ExtendedWindow;
        const AudioCtx = window.AudioContext || extWindow.webkitAudioContext;
        if (!AudioCtx) return 2;
        const ctx = new AudioCtx();
        const channels = ctx.destination.maxChannelCount;
        void ctx.close().catch(() => undefined);
        return Number.isInteger(channels) && channels > 0 ? Math.min(channels, 8) : 2;
    } catch {
        return 2;
    }
}
