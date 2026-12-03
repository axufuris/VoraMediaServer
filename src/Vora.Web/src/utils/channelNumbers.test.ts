import { describe, expect, it } from 'vitest';
import { compareChannelNumbers } from './channelNumbers';

describe('compareChannelNumbers', () => {
    it('orders antenna subchannels part by part, like the server', () => {
        const numbers = ['10', '2.10', '2.2', '4.1', '2.1', '2'];
        expect([...numbers].sort(compareChannelNumbers)).toEqual(['2', '2.1', '2.2', '2.10', '4.1', '10']);
    });

    it('puts numbered channels before unnumbered ones and leaves two unnumbered ones equal', () => {
        expect(compareChannelNumbers('105', null)).toBeLessThan(0);
        expect(compareChannelNumbers(undefined, '7')).toBeGreaterThan(0);
        expect(compareChannelNumbers(null, undefined)).toBe(0);
        expect(compareChannelNumbers('abc', 'x')).toBe(0);
    });
});
