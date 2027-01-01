import { describe, expect, it } from 'vitest';
import { closedMessage, type SavedHours } from './savedHours';

const hours = (...blocks: [number, string, string][]): SavedHours => ({
    timeZone: 'America/Chicago',
    blocks: blocks.map(([dayOfWeek, startTime, endTime]) => ({ dayOfWeek, startTime, endTime })),
});

const fridayAt = (clock: string) => new Date(`2027-01-01T${clock}:00-06:00`);

describe('closedMessage', () => {
    it('is open without any hours and within them', () => {
        expect(closedMessage(hours(), 'Robin', fridayAt('12:00'))).toBeNull();
        expect(closedMessage(hours([5, '08:00', '20:00']), 'Robin', fridayAt('08:00'))).toBeNull();
        expect(closedMessage(hours([5, '08:00', '20:00']), 'Robin', fridayAt('19:59'))).toBeNull();
    });

    it('says when the hours open again', () => {
        expect(closedMessage(hours([5, '08:00', '20:00']), 'Robin', fridayAt('07:30'))).toBe('Robin can use Vora again today at 8:00 AM.');
        expect(closedMessage(hours([5, '08:00', '20:00'], [6, '09:30', '20:00']), 'Robin', fridayAt('20:00'))).toBe('Robin can use Vora again tomorrow at 9:30 AM.');
        expect(closedMessage(hours([1, '12:00', '20:00']), 'Robin', fridayAt('20:00'))).toBe('Robin can use Vora again on Monday at 12:00 PM.');
        expect(closedMessage(hours([5, '08:00', '20:00']), 'Robin', fridayAt('20:00'))).toBe('Robin can use Vora again next Friday at 8:00 AM.');
    });

    it('runs past midnight, also from Saturday into Sunday, and to the end of the day', () => {
        expect(closedMessage(hours([4, '22:00', '02:00']), 'Robin', fridayAt('01:59'))).toBeNull();
        expect(closedMessage(hours([4, '22:00', '02:00']), 'Robin', fridayAt('02:00'))).not.toBeNull();
        expect(closedMessage(hours([6, '22:00', '02:00']), 'Robin', new Date('2027-01-03T01:00:00-06:00'))).toBeNull();
        expect(closedMessage(hours([5, '08:00', '23:59']), 'Robin', new Date('2027-01-01T23:59:30-06:00'))).toBeNull();
    });

    it('goes by the time zone the hours were saved in', () => {
        expect(closedMessage(hours([5, '08:00', '20:00']), 'Robin', new Date('2027-01-02T01:00:00Z'))).toBeNull();
        expect(closedMessage(hours([5, '08:00', '20:00']), 'Robin', new Date('2027-01-02T03:00:00Z'))).not.toBeNull();
    });
});
