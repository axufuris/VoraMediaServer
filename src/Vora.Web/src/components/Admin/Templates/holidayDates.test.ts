import { describe, expect, it } from 'vitest';
import { nextHolidayDates } from './holidayDates';

const day = (date: Date | undefined) => date && [date.getFullYear(), date.getMonth() + 1, date.getDate()].join('-');
const range = (id: string, now: Date) => {
    const dates = nextHolidayDates(id, now);
    return [day(dates?.start), day(dates?.end)];
};

describe('nextHolidayDates', () => {
    it('finds the holidays that move', () => {
        expect(range('easter', new Date(2027, 0, 10))).toEqual(['2027-3-25', '2027-3-30']);
        expect(range('easter', new Date(2028, 0, 10))).toEqual(['2028-4-13', '2028-4-18']);
        expect(range('thanksgiving', new Date(2026, 5, 1))).toEqual(['2026-11-23', '2026-11-30']);
        expect(range('thanksgiving', new Date(2029, 5, 1))).toEqual(['2029-11-19', '2029-11-26']);
    });

    it('gives the one going on now, on both sides of New Year', () => {
        expect(range('new-year', new Date(2026, 11, 31, 12))).toEqual(['2026-12-30', '2027-1-3']);
        expect(range('new-year', new Date(2027, 0, 1, 12))).toEqual(['2026-12-30', '2027-1-3']);
        expect(range('christmas', new Date(2026, 11, 27, 23))).toEqual(['2026-12-1', '2026-12-28']);
    });

    it('gives next year once the holiday is over', () => {
        expect(range('christmas', new Date(2026, 11, 28))).toEqual(['2027-12-1', '2027-12-28']);
        expect(range('halloween', new Date(2026, 10, 1))).toEqual(['2027-10-17', '2027-11-1']);
    });

    it('knows nothing about other days', () => {
        expect(nextHolidayDates('arbor-day', new Date())).toBeNull();
    });
});
