import { describe, expect, it } from 'vitest';
import { isLocked } from './downloadAccess';

const DAY = 86_400_000;
const access = { checkedAt: 1000 * DAY, validForSeconds: 30 * 86_400, allowed: true, blocked: false };

describe('whether downloads can be used', () => {
    it('opens them until the days run out', () => {
        expect(isLocked(access, true, 1029 * DAY)).toBe(false);
        expect(isLocked(access, true, 1031 * DAY)).toBe(true);
        expect(isLocked({ ...access, validForSeconds: null }, true, 5000 * DAY)).toBe(false);
    });

    it('locks them when the clock was turned back, and when the device is blocked', () => {
        expect(isLocked(access, true, 999 * DAY)).toBe(true);
        expect(isLocked({ ...access, blocked: true }, false, 1001 * DAY)).toBe(true);
    });

    it('locks what was never checked only without the server', () => {
        expect(isLocked(null, true)).toBe(true);
        expect(isLocked(null, false)).toBe(false);
    });
});
