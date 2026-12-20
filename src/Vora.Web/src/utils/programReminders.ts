import type { ProgramReminderVM } from '../api/Iptv/programReminderService';
import { channelLine } from './liveTvSearchLabels';
import { parseServerDate, serverTimeMs } from './serverTime';

export const reminderKey = (channelId: string, startTime: string): string => `${channelId.toLowerCase()}|${serverTimeMs(startTime)}`;

export function startsLater(startTime: string, now: Date = new Date()): boolean {
    const start = parseServerDate(startTime);
    return !!start && start.getTime() > now.getTime();
}

export function reminderHeadline(reminder: ProgramReminderVM, now: Date = new Date()): string {
    return startsLater(reminder.startTime, now) ? 'Starting soon' : 'On now';
}

export function reminderDetail(reminder: ProgramReminderVM, now: Date = new Date()): string {
    const start = parseServerDate(reminder.startTime);
    const channel = channelLine(reminder.channel);
    if (!start || start.getTime() <= now.getTime()) return channel;
    const time = start.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
    return `${time} on ${channel}`;
}

export function reminderErrorMessage(status: number | undefined): string {
    if (status === 409) return 'This programme has already started.';
    if (status === 404) return 'This programme is no longer in the guide.';
    return 'The reminder could not be saved. Try again in a moment.';
}
