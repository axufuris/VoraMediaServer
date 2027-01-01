import type { ApiKey, OutgoingWebhookDelivery, OutgoingWebhookEvent } from '../../../api/Integrations/integrationsService';
import type { UserVM } from '../../../api/Users/userService';
import { formatDate, parseServerDate } from '../../../utils/serverTime';
import { serverVault } from '../../../utils/serverVault';
import { formatAgo } from '../ExternalConnections/libraryUpdates';

export const NETWORK_PLACEHOLDER = '192.168.1.0/24';

export function parseNetworks(text: string): string[] {
    const seen = new Set<string>();
    for (const part of text.split(/[\s,;]+/)) {
        const value = part.trim();
        if (value) seen.add(value);
    }
    return [...seen];
}

export function serverAddress(serverId?: string): string {
    const base = (serverId ? serverVault.getServer(serverId)?.url : undefined) || window.location.origin;
    return base.replace(/\/+$/, '').replace(/\/api$/i, '');
}

export function apiBaseUrl(serverId?: string): string {
    return `${serverAddress(serverId)}/api/v1`;
}

export function urlHost(url: string): string {
    try {
        return new URL(url).host || url;
    } catch {
        return url;
    }
}

export function isWebAddress(url: string): boolean {
    try {
        const parsed = new URL(url.trim());
        return (parsed.protocol === 'http:' || parsed.protocol === 'https:') && parsed.host.length > 0;
    } catch {
        return false;
    }
}

export function lastUsedText(key: Pick<ApiKey, 'lastUsedAt' | 'lastUsedFrom'>, now: number): string {
    if (!key.lastUsedAt) return 'Never used';
    const ago = formatAgo(key.lastUsedAt, now);
    return key.lastUsedFrom ? `${ago} from ${key.lastUsedFrom}` : ago;
}

export function expiryText(key: Pick<ApiKey, 'expiresAt' | 'isExpired'>): string {
    if (!key.expiresAt) return 'Never expires';
    const date = formatDate(key.expiresAt);
    return key.isExpired ? `Expired ${date}` : `Expires ${date}`;
}

const pad = (value: number) => String(value).padStart(2, '0');

export function toDateInput(iso: string | null): string {
    const date = parseServerDate(iso);
    if (!date) return '';
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

export function fromDateInput(value: string): string | null {
    const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value.trim());
    if (!match) return null;
    const date = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]), 23, 59, 59);
    return isNaN(date.getTime()) ? null : date.toISOString();
}

export function todayInput(now: number): string {
    return toDateInput(new Date(now).toISOString());
}

export interface EventGroup {
    group: string;
    events: OutgoingWebhookEvent[];
}

export function groupEvents(events: OutgoingWebhookEvent[]): EventGroup[] {
    const groups: EventGroup[] = [];
    for (const event of events) {
        const existing = groups.find(candidate => candidate.group === event.group);
        if (existing) existing.events.push(event);
        else groups.push({ group: event.group, events: [event] });
    }
    return groups;
}

export function deliveryOutcome(delivery: Pick<OutgoingWebhookDelivery, 'ok' | 'statusCode' | 'durationMs' | 'attempts'>): string {
    const status = delivery.statusCode === null ? 'No answer' : `HTTP ${delivery.statusCode}`;
    const tries = delivery.attempts > 1 ? `, ${delivery.attempts} attempts` : '';
    return `${status} in ${delivery.durationMs} ms${tries}`;
}

export function lastSentText(delivery: OutgoingWebhookDelivery | null, now: number): string {
    if (!delivery) return 'Nothing sent yet';
    return `Last: ${formatAgo(delivery.at, now)}, ${delivery.ok ? 'ok' : 'failed'}`;
}

export interface ProfileChoice {
    id: string;
    label: string;
}

export interface AccountChoices {
    accountId: string;
    accountName: string;
    profiles: ProfileChoice[];
}

export function accountName(user: Pick<UserVM, 'displayName' | 'email'>): string {
    return user.displayName?.trim() || user.email;
}

export function profileChoices(users: UserVM[]): AccountChoices[] {
    return users
        .filter(user => user.profiles.length > 0)
        .map(user => ({
            accountId: user.id,
            accountName: accountName(user),
            profiles: [...user.profiles]
                .sort((a, b) => Number(b.isAdmin) - Number(a.isAdmin))
                .map(profile => ({ id: profile.id, label: `${profile.name} (${accountName(user)})` }))
        }));
}

export function isAdminAccountProfile(users: UserVM[], profileId: string): boolean {
    if (!profileId) return false;
    return users.some(user => user.isAdmin && user.profiles.some(profile => profile.id === profileId));
}

export const REQUESTS_WRITE_SCOPE = 'requests:write';

export function isLimitedProfile(users: UserVM[], profileId: string): boolean {
    if (!profileId) return false;
    for (const user of users) {
        const profile = user.profiles.find(candidate => candidate.id === profileId);
        if (!profile) continue;
        return !user.hasAllLibraryAccess
            || !profile.hasAllLibraryAccess
            || profile.blockUnratedContent
            || profile.allowedMovieRatings.length > 0
            || profile.allowedTvRatings.length > 0
            || profile.allowedMusicRatings.length > 0
            || (profile.allowedBookRatings?.length ?? 0) > 0
            || (profile.allowedComicRatings?.length ?? 0) > 0;
    }
    return false;
}

export function hasAccessHours(users: UserVM[], profileId: string): boolean {
    if (!profileId) return false;
    return users.some(user => user.profiles.some(profile => profile.id === profileId && profile.accessSchedules.length > 0));
}

export function saveFile(blob: Blob, fileName: string) {
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
}
