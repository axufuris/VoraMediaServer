import type { ProfileScheduleVM } from '../api/Users/profileService';

export interface SavedHours {
    timeZone: string;
    blocks: ProfileScheduleVM[];
}

const DAY = 24 * 60;
const WEEK = 7 * DAY;
const LAST_MINUTE = DAY - 1;
const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

const minutesOf = (time: string): number => {
    const [hours, minutes] = time.split(':').map(Number);
    return (hours * 60 + minutes) % DAY;
};

const spanOf = ({ dayOfWeek, startTime, endTime }: ProfileScheduleVM) => {
    const start = minutesOf(startTime);
    const end = minutesOf(endTime);
    const length = (end >= LAST_MINUTE ? DAY : end <= start ? end + DAY : end) - start;
    return { from: dayOfWeek * DAY + start, length };
};

const minuteOfWeek = (timeZone: string, now: Date): number => {
    const parts = new Intl.DateTimeFormat('en-US', { timeZone, weekday: 'long', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).formatToParts(now);
    const part = (type: string) => parts.find(each => each.type === type)?.value ?? '';
    return DAYS.indexOf(part('weekday')) * DAY + Number(part('hour')) * 60 + Number(part('minute'));
};

const clockOf = (minute: number): string => {
    const hour = Math.floor(minute / 60);
    return `${hour % 12 || 12}:${String(minute % 60).padStart(2, '0')} ${hour < 12 ? 'AM' : 'PM'}`;
};

const dayOf = (away: number, day: number): string => {
    if (away === 0) return 'today';
    if (away === 1) return 'tomorrow';
    return `${away === 7 ? 'next' : 'on'} ${DAYS[day]}`;
};

export function closedMessage({ timeZone, blocks }: SavedHours, name: string, now: Date): string | null {
    if (blocks.length === 0) return null;
    const minute = minuteOfWeek(timeZone, now);
    const spans = blocks.map(spanOf);
    if (spans.some(span => (minute - span.from + WEEK) % WEEK < span.length)) return null;

    const wait = Math.min(...spans.map(span => (span.from - minute + WEEK) % WEEK));
    const opens = minute + wait;
    const away = Math.floor(opens / DAY) - Math.floor(minute / DAY);
    return `${name} can use Vora again ${dayOf(away, Math.floor(opens / DAY) % 7)} at ${clockOf(opens % DAY)}.`;
}
