import { describe, expect, it } from 'vitest';
import type { ProgramReminderVM } from '../api/Iptv/programReminderService';
import { reminderDetail, reminderErrorMessage, reminderHeadline, reminderKey, startsLater } from './programReminders';

const now = new Date(2026, 11, 19, 19, 58, 0);
const start = new Date(2026, 11, 19, 20, 0, 0);
const time = (d: Date) => d.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });

const reminder = (startsAt: Date, overrides: Partial<ProgramReminderVM> = {}): ProgramReminderVM => ({
    id: 'r1',
    channel: { id: 'ch1', playlistId: 'p1', externalChannelId: 'FOX.us', channelNumber: '2.1', name: 'FOX', streamUrl: 'vora-channel:ch1', kind: 'Tv', isHiddenByAdmin: false } as ProgramReminderVM['channel'],
    programId: 'p1',
    title: 'The Simpsons',
    startTime: startsAt.toISOString(),
    endTime: new Date(startsAt.getTime() + 1_800_000).toISOString(),
    ...overrides,
});

describe('programme reminder labels', () => {
    it('says Starting soon with the time and channel before it starts', () => {
        expect(reminderHeadline(reminder(start), now)).toBe('Starting soon');
        expect(reminderDetail(reminder(start), now)).toBe(`${time(start)} on 2.1 FOX`);
    });

    it('says On now with just the channel once it has started', () => {
        const late = new Date(2026, 11, 19, 20, 1, 0);
        expect(reminderHeadline(reminder(start), late)).toBe('On now');
        expect(reminderDetail(reminder(start), late)).toBe('2.1 FOX');
    });

    it('keys a reminder by channel and start whatever the case or time format', () => {
        expect(reminderKey('FOX.us', '2026-12-20T02:00:00Z')).toBe(reminderKey('fox.us', '2026-12-20T02:00:00.000Z'));
        expect(reminderKey('fox.us', '2026-12-20T02:00:00Z')).not.toBe(reminderKey('fox.us', '2026-12-20T02:30:00Z'));
    });

    it('only a programme that starts later takes a reminder', () => {
        expect(startsLater(start.toISOString(), now)).toBe(true);
        expect(startsLater(now.toISOString(), now)).toBe(false);
    });

    it('explains why a reminder was refused', () => {
        expect(reminderErrorMessage(409)).toBe('This programme has already started.');
        expect(reminderErrorMessage(404)).toBe('This programme is no longer in the guide.');
        expect(reminderErrorMessage(500)).toMatch(/could not be saved/);
    });
});
