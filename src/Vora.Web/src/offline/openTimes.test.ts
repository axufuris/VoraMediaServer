import { describe, expect, it } from 'vitest';
import { closedMessage } from './openTimes';

const time = (day: number, hour: number) => new Date(2027, 0, day, hour).toISOString();
const times = [{ from: time(1, 8), until: time(1, 20) }, { from: time(2, 9), until: time(2, 20) }, { from: time(5, 12), until: time(5, 13) }, { from: time(20, 12), until: time(20, 13) }];
const at = (day: number, hour: number) => closedMessage(times, 'Robin', new Date(2027, 0, day, hour));

describe('closedMessage', () => {
    it('is open without hours and within them', () => {
        expect(closedMessage(null, 'Robin')).toBeNull();
        expect(closedMessage(undefined, 'Robin')).toBeNull();
        expect(at(1, 8)).toBeNull();
        expect(at(1, 19)).toBeNull();
    });

    it('says when it opens again', () => {
        expect(at(1, 7)).toMatch(/^Robin can use Vora again today at 8:00.AM\.$/);
        expect(at(1, 20)).toMatch(/^Robin can use Vora again tomorrow at 9:00.AM\.$/);
        expect(at(3, 1)).toMatch(/^Robin can use Vora again on Tuesday at 12:00.PM\.$/);
        expect(at(6, 1)).toMatch(/^Robin can use Vora again on Wednesday, January 20 at 12:00.PM\.$/);
    });

    it('stays closed once the list has run out', () => {
        expect(at(21, 12)).toBe('Connect to your server to see when Robin can use Vora again.');
        expect(closedMessage([], 'Robin')).not.toBeNull();
    });
});
