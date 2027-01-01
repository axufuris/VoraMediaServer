import { describe, expect, it } from 'vitest';
import { sameClock } from './scheduleTimeZones';

describe('sameClock', () => {
    it('takes two names for one zone as the same', () => {
        expect(sameClock('Asia/Calcutta', 'Asia/Kolkata')).toBe(true);
        expect(sameClock('UTC', 'Etc/UTC')).toBe(true);
    });

    it('tells zones apart that only agree for half of the year', () => {
        expect(sameClock('America/Phoenix', 'America/Denver')).toBe(false);
        expect(sameClock('America/Chicago', 'America/New_York')).toBe(false);
    });

    it('takes a name the browser does not know as another zone', () => {
        expect(sameClock('Nowhere/Here', 'UTC')).toBe(false);
    });
});
