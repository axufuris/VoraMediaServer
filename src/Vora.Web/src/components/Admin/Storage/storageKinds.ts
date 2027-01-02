import type { AppStorageKind } from '../../../api/System/maintenanceService';
import type { SystemStats } from '../../../api/Streaming/streamingAdminService';
import { formatBytes } from '../../../utils/formatBytes';

export const STORAGE_KIND_TEXT: Record<AppStorageKind, { label: string; detail: string }> = {
    Artwork: { label: 'Posters & artwork', detail: 'Posters, backdrops, logos and episode stills Vora downloaded or you uploaded, with collection, playlist and music art. Needed by every page; a metadata refresh fetches downloaded art again, uploads can’t be.' },
    PosterOverlays: { label: 'Poster overlays', detail: 'Posters with quality badges drawn on. Safe to lose: drawn again when overlays refresh.' },
    ResizedArtworkCache: { label: 'Resized artwork cache', detail: 'Smaller copies of artwork so pages load fast. Keeps itself under 512 MB and is made again as needed.' },
    OriginalArtworkCache: { label: 'Original artwork', detail: 'Full-size posters kept so overlays can be redrawn. Downloaded again when missing.' },
    ProfilePictures: { label: 'Profile pictures', detail: 'Pictures uploaded for profiles. Can’t be made again.' },
    ScrubThumbnails: { label: 'Scrub-bar thumbnails', detail: 'Preview images shown while seeking. Made again by the thumbnail task.' },
    DownloadedSubtitles: { label: 'Downloaded subtitles', detail: 'Subtitles fetched from a subtitle provider. Getting them again uses the provider’s daily quota.' },
    SubtitleCache: { label: 'Subtitle cache', detail: 'Subtitles taken out of video files for streaming. Made again when needed.' },
    ConvertedBooks: { label: 'Converted e-books', detail: 'Kindle books (MOBI, AZW3) turned into EPUB for the reader. Made again when needed.' },
    ComicPages: { label: 'Comic pages', detail: 'Comic pages resized for the screen they are read on. Keeps itself under 4 GB and is made again as needed.' },
    ReadAlong: { label: 'Read-along timings and comic text', detail: 'When each sentence of a book is spoken in its audiobook, and the words read from comic pages. Making them again means going through the audiobooks and comics again. Files saved beside your books aren’t counted here.' },
    OfflineCopies: { label: 'Smaller copies for saving offline', detail: 'Films and episodes made smaller for a phone or tablet. Each is removed once it has been collected, or after 7 days. The limit is under Playback.' },
    SpeechModels: { label: 'Speech models', detail: 'What the server listens to audiobooks with, and reads comics and speaks with. Remove them under Read-Along.' },
    ActiveTranscodes: { label: 'Active transcodes', detail: 'Video of the streams being converted right now. Cleared when they stop.' },
    LiveTvBuffer: { label: 'Live TV buffer', detail: 'The pause-and-rewind buffer of live channels being watched. Cleared when viewers leave.' },
    MusicAudioCache: { label: 'Music audio cache', detail: 'Songs converted for players that can’t play the original. Keeps itself under 1 GB.' },
    DvrRecordings: { label: 'DVR recordings', detail: 'Recorded TV. Can’t be made again.' },
    Backups: { label: 'Backups', detail: 'Backup files of Vora’s settings and data. Old ones go as the backup schedule says.' },
    Logs: { label: 'Logs', detail: 'The server’s log files. Removed after 14 days unless set otherwise.' },
    Plugins: { label: 'Plugins', detail: 'Installed plugin files.' },
    GuideCache: { label: 'Guide (EPG) cache', detail: 'TV guide data from your guide sources. Downloaded again on the next refresh.' },
    AudioFingerprints: { label: 'Audio fingerprints', detail: 'Working files for finding intros by their sound. Temporary.' },
    EncryptionKeys: { label: 'Encryption keys', detail: 'Keys that protect saved passwords such as the email and IPTV logins. Never delete these.' },
    Other: { label: 'Other files', detail: 'Anything else in the data folder that none of the rows above covers.' },
};

export const SEGMENT_COLOURS = [
    'var(--vora-accent-500)',
    'var(--vora-info-500)',
    'var(--vora-success-500)',
    'var(--vora-warning-500)',
    'var(--vora-accent-active)',
    'color-mix(in srgb, var(--vora-info-500) 45%, var(--vora-bg-surface))',
    'color-mix(in srgb, var(--vora-success-500) 45%, var(--vora-bg-surface))',
    'color-mix(in srgb, var(--vora-accent-500) 40%, var(--vora-bg-surface))',
];

export const REST_COLOUR = 'var(--vora-border-strong)';

export function segmentColour(index: number): string {
    return SEGMENT_COLOURS[index] ?? REST_COLOUR;
}

export function shareText(bytes: number, total: number): string {
    if (total <= 0 || bytes <= 0) return '0%';
    const pct = (bytes / total) * 100;
    if (pct < 0.1) return '<0.1%';
    return `${pct < 10 ? pct.toFixed(1) : Math.round(pct)}%`;
}

export function measuredAgo(iso: string, now: number): string {
    const mins = Math.floor((now - new Date(iso).getTime()) / 60000);
    if (mins < 1) return 'Measured just now';
    if (mins < 60) return `Measured ${mins} ${mins === 1 ? 'minute' : 'minutes'} ago`;
    const hours = Math.floor(mins / 60);
    return `Measured ${hours} ${hours === 1 ? 'hour' : 'hours'} ago`;
}

export function fileCount(n: number): string {
    return `${n.toLocaleString()} ${n === 1 ? 'file' : 'files'}`;
}

export type HealthTone = 'ok' | 'warn' | 'error' | 'info' | 'neutral';

export function dataDriveHealth(stats: SystemStats | null): { tone: HealthTone; badge: string } {
    if (!stats || stats.diskTotalBytes <= 0) return { tone: 'neutral', badge: stats ? 'Unknown' : 'Loading' };
    const freePct = (stats.diskFreeBytes / stats.diskTotalBytes) * 100;
    if (freePct < 5) return { tone: 'error', badge: 'Critical' };
    if (freePct < 15) return { tone: 'warn', badge: 'Low' };
    return { tone: 'ok', badge: 'Healthy' };
}

export function storageSummary(stats: SystemStats | null): string {
    if (!stats) return '—';
    const parts = [stats.appStorageBytes == null ? 'Measuring…' : `${formatBytes(stats.appStorageBytes)} app`];
    if (stats.databaseBytes != null) parts.push(`${formatBytes(stats.databaseBytes)} database`);
    if (stats.diskTotalBytes > 0) parts.push(`${formatBytes(stats.diskFreeBytes)} free`);
    return parts.join(' · ');
}
