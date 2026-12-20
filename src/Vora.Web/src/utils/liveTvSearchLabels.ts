import type { LiveTvSearchResult, ServerOrigin } from '../api/Discovery/searchService';
import type { IptvChannelVM } from '../api/Iptv/iptvAdminService';
import type { ProgramReminderVM } from '../api/Iptv/programReminderService';
import { parseServerDate } from './serverTime';

const sameDay = (a: Date, b: Date): boolean =>
    a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();

const liveTvProgramKey = (serverId: string, channelId: string, programId: string | undefined): string => `${serverId}-${channelId}-${programId ?? 'now'}`;

export const liveTvResultKey = (r: LiveTvSearchResult & ServerOrigin): string => liveTvProgramKey(r.serverId, r.channel.id, r.program?.id);

export function listedReminderIds(serverId: string, reminders: Pick<ProgramReminderVM, 'id' | 'programId' | 'channel'>[]): Record<string, string> {
    return Object.fromEntries(reminders.map(r => [liveTvProgramKey(serverId, r.channel.id, r.programId), r.id]));
}

export function searchReminderId(
    result: LiveTvSearchResult & ServerOrigin,
    changedHere: Record<string, string | null>,
    listed: Record<string, Record<string, string>>,
): string | null {
    const key = liveTvResultKey(result);
    if (key in changedHere) return changedHere[key];
    const fromServer = listed[result.serverId];
    if (fromServer) return fromServer[key] ?? null;
    return result.reminderId ?? null;
}

export function channelLine(channel: Pick<IptvChannelVM, 'name' | 'channelNumber'>): string {
    return channel.channelNumber ? `${channel.channelNumber} ${channel.name}` : channel.name;
}

export function liveTvTitle(result: LiveTvSearchResult): string {
    return result.match === 'Channel' || !result.program ? result.channel.name : result.program.title;
}

export function liveTvWhen(result: LiveTvSearchResult, now: Date = new Date()): string {
    if (result.isLive) return 'Live now';

    const start = parseServerDate(result.program?.startTime);
    if (!start) return 'Later';

    const time = start.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
    if (sameDay(start, now)) return `Today ${time}`;

    const tomorrow = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1);
    if (sameDay(start, tomorrow)) return `Tomorrow ${time}`;

    const day = start.toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' });
    return `${day}, ${time}`;
}

export function liveTvChannelPart(result: LiveTvSearchResult): string | null {
    if (result.match === 'Program') return channelLine(result.channel);
    return result.channel.channelNumber ? `Channel ${result.channel.channelNumber}` : null;
}

export function liveTvSubtitle(result: LiveTvSearchResult, now: Date = new Date()): string {
    const onNow = result.match === 'Channel' ? result.program?.title : null;
    return [liveTvWhen(result, now), onNow, liveTvChannelPart(result)].filter(Boolean).join(' • ');
}
