export const DESKTOP_BRIDGE_VERSION = 7;

export type DesktopChannel = 'qa' | 'prod';

export type DesktopPlatform = 'windows' | 'linux';

export interface MpvStatus {
    available: boolean;
    version: string | null;
    reason: string | null;
}

export interface DesktopCapabilities {
    videoCodecs: string[];
    audioCodecs: string[];
    containers: string[];
    maxAudioChannels: number;
    detectedAudioChannels: number;
    displayWidth: number;
    displayHeight: number;
}

export type AudioPassthrough = 'off' | 'core' | 'all';

export type HardwareDecoding = 'auto' | 'off';

export interface DesktopSettings {
    useMpvForVideo: boolean;
    audioPassthrough: AudioPassthrough;
    hdrOutput: boolean;
    hardwareDecoding: HardwareDecoding;
    startFullScreen: boolean;
}

export interface TrackRef {
    position: number;
    codec: string | null;
    language: string | null;
}

export interface OpenRequest {
    url: string;
    startSeconds: number;
    title: string;
    audioTrack: TrackRef | null;
    subtitleTrack: TrackRef | null;
}

export interface SidecarSubtitle {
    title: string;
    vtt: string;
}

export type PlayerCommand =
    | { type: 'play' }
    | { type: 'pause' }
    | { type: 'seek'; seconds: number }
    | { type: 'tracks'; audioTrack?: TrackRef; subtitleTrack?: TrackRef | null }
    | { type: 'sub-add'; subtitle: SidecarSubtitle }
    | { type: 'load-next'; request: OpenRequest };

export interface ScrubCue {
    start: number;
    end: number;
    x: number;
    y: number;
}

export interface ScrubSpriteSpec {
    image: ArrayBuffer;
    cueWidth: number;
    cueHeight: number;
    cues: ScrubCue[];
}

export type MarkerKind = 'Intro' | 'Recap' | 'Preview' | 'Credits' | 'CreditsScene';

export interface TrackOption {
    id: string;
    label: string;
    detail: string | null;
    selected: boolean;
}

export interface PlayerChromeTheme {
    accent: string;
    surface: string;
    text: string;
    textMuted: string;
    accentLit?: string;
    onAccent?: string;
    button?: { fill?: string; text?: string; highlight?: string; highlightText?: string };
    radii?: { button: number; chip: number; row: number; indicator: number; panel: number };
}

export interface DesktopLook {
    colors: {
        canvas: string;
        surface: string;
        raised: string;
        sunken: string;
        borderSubtle: string;
        borderStrong: string;
        borderFocus: string;
        text: string;
        textSecondary: string;
        textMuted: string;
        accent: string;
        accentHover: string;
        accentSoft: string;
        accentContrast: string;
        warningSoft: string;
        warningText: string;
        dangerText: string;
    };
    button: { fill?: string; text?: string; border?: string };
    radii: { button: number; field: number; callout: number; panel: number };
}

export interface PlayerChromeState {
    title: string;
    subtitle: string | null;
    theme: PlayerChromeTheme;
    status: 'loading' | 'playing' | 'error';
    statusText: string | null;
    markers: { kind: MarkerKind; start: number; end: number }[];
    skip: { label: string } | null;
    skipSeconds: { back: number; forward: number };
    upNext: { title: string; subtitle: string | null; countdownSeconds: number | null; dismissible: boolean } | null;
    audio: TrackOption[];
    subtitles: TrackOption[];
    quality: { options: { id: string; label: string; selected: boolean }[]; currentLabel: string };
    info: { label: string; value: string }[];
    canPlayNext: boolean;
    canPlayPrevious: boolean;
}

export type ChromeIntent =
    | { type: 'toggle-pause' }
    | { type: 'seek'; to: number }
    | { type: 'skip-marker' }
    | { type: 'play-next' }
    | { type: 'play-previous' }
    | { type: 'cancel-up-next' }
    | { type: 'dismiss-up-next' }
    | { type: 'select-audio'; id: string }
    | { type: 'select-subtitle'; id: string | null }
    | { type: 'select-quality'; id: string }
    | { type: 'exit' };

export interface PlayerOutputInfo {
    videoCodec: string | null;
    width: number | null;
    height: number | null;
    outputTransfer: string | null;
    hardwareDecoder: string | null;
    audioCodec: string | null;
    audioChannels: number | null;
}

export type PlayerEvent =
    | { type: 'loaded' }
    | { type: 'time'; position: number; duration: number }
    | { type: 'paused'; paused: boolean }
    | { type: 'buffering'; buffering: boolean }
    | { type: 'ended' }
    | { type: 'error'; message: string }
    | { type: 'intent'; intent: ChromeIntent }
    | { type: 'info'; info: PlayerOutputInfo }
    | { type: 'closed' };

export type DownloadState = 'waiting' | 'saving' | 'paused' | 'failed' | 'saved';

export type DownloadHold = 'person' | 'device-space' | 'limit' | 'connection' | 'address';

export interface DownloadFile {
    name: string;
    url: string;
    sizeBytes: number | null;
    contentType: string | null;
}

export interface SavedDownload {
    profileId: string;
    key: string;
    info: string;
    state: DownloadState;
    hold: DownloadHold | null;
    savedBytes: number;
    totalBytes: number;
    addedAt: string;
    files: string[];
}

export interface DownloadSpace {
    freeBytes: number;
    usedBytes: number;
    limitBytes: number | null;
}

export type DownloadChange =
    | { type: 'changed'; download: SavedDownload }
    | { type: 'removed'; profileId: string; key: string };

export type PinAnswer = { kind: 'right' } | { kind: 'wrong'; waitSeconds: number } | { kind: 'wait'; waitSeconds: number } | { kind: 'unknown' };

export interface DesktopDownloads {
    isOffline: boolean;
    list(profileId: string): Promise<SavedDownload[]>;
    profiles(): Promise<string[]>;
    space(profileId: string): Promise<DownloadSpace>;
    setLimit(profileId: string, limitBytes: number | null): Promise<DownloadSpace>;
    save(profileId: string, key: string, info: string, files: DownloadFile[]): Promise<SavedDownload>;
    setInfo(profileId: string, key: string, info: string): Promise<void>;
    pause(profileId: string, key: string): Promise<void>;
    resume(profileId: string, key: string): Promise<void>;
    remove(profileId: string, key: string): Promise<void>;
    removeProfile(profileId: string): Promise<void>;
    removeAll(): Promise<void>;
    readText(profileId: string | null, key: string | null, name: string): Promise<string | null>;
    writeText(profileId: string | null, key: string | null, name: string, text: string): Promise<void>;
    rememberPin(profileId: string, pin: string | null): Promise<void>;
    checkPin(profileId: string, pin: string): Promise<PinAnswer>;
    saveApp(files: string[]): Promise<void>;
    serverAnswers(): Promise<boolean>;
    goOffline(): Promise<boolean>;
    goOnline(): void;
    onChange(handler: (change: DownloadChange) => void): () => void;
}

export interface VoraDesktopBridge {
    bridgeVersion: number;
    shellVersion: string;
    channel: DesktopChannel;
    platform: DesktopPlatform;
    mpv: MpvStatus;
    onMpvChanged(handler: (status: MpvStatus) => void): () => void;
    capabilities(): Promise<DesktopCapabilities>;
    openExternal?(url: string): Promise<boolean>;
    setLook?(look: DesktopLook): void;
    player: {
        open(request: OpenRequest): Promise<void>;
        command(command: PlayerCommand): void;
        setChromeState(state: PlayerChromeState): void;
        setScrubSprite(spec: ScrubSpriteSpec | null): Promise<void>;
        close(): Promise<void>;
        onEvent(handler: (event: PlayerEvent) => void): () => void;
    };
    settings: {
        get(): Promise<DesktopSettings>;
        set(patch: Partial<DesktopSettings>): Promise<DesktopSettings>;
        openAdvancedFolder(): Promise<void>;
    };
    servers: { switchServer(): void };
    downloads?: DesktopDownloads;
}
