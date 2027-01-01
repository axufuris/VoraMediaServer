import { browserTimeZone } from './serverSettingOptions';

const MID_WINTER = Date.UTC(2027, 0, 15, 12);
const MID_SUMMER = Date.UTC(2027, 6, 15, 12);

const clockAt = (timeZone: string, at: number) =>
    new Intl.DateTimeFormat('en-US', { timeZone, dateStyle: 'short', timeStyle: 'short' }).format(at);

// Two names for one clock (Asia/Calcutta and Asia/Kolkata) count as the same.
export function sameClock(a: string, b: string): boolean {
    if (a === b) return true;
    try {
        return [MID_WINTER, MID_SUMMER].every(at => clockAt(a, at) === clockAt(b, at));
    } catch {
        return false;
    }
}

export function isOwnTimeZone(timeZone: string | null | undefined): boolean {
    const own = browserTimeZone();
    return !timeZone || !own || sameClock(timeZone, own);
}

export const timeZoneLabel = (timeZone: string) => timeZone.replace(/_/g, ' ');
