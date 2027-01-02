import type { OpenTime } from '../api/Downloads/downloadService';
import { serverTimeMs } from '../utils/serverTime';

const DAYS_AHEAD = 7;

const startOfDay = (at: Date): number => new Date(at.getFullYear(), at.getMonth(), at.getDate()).getTime();

function dayOf(at: Date, now: Date): string {
    const away = Math.round((startOfDay(at) - startOfDay(now)) / (24 * 60 * 60_000));
    if (away === 0) return 'today';
    if (away === 1) return 'tomorrow';
    return `on ${at.toLocaleDateString('en-US', away < DAYS_AHEAD ? { weekday: 'long' } : { weekday: 'long', month: 'long', day: 'numeric' })}`;
}

export function closedMessage(times: OpenTime[] | null | undefined, name: string, now = new Date()): string | null {
    if (!times) return null;
    const at = now.getTime();
    if (times.some(({ from, until }) => serverTimeMs(from) <= at && at < serverTimeMs(until))) return null;
    const next = times.find(({ from }) => serverTimeMs(from) > at);
    if (!next) return `Connect to your server to see when ${name} can use Vora again.`;
    const opens = new Date(serverTimeMs(next.from));
    return `${name} can use Vora again ${dayOf(opens, now)} at ${opens.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })}.`;
}
