import { describe, it, expect } from 'vitest';
import { classifyDynamicRange, effectiveDynamicRange, isHdr } from './dynamicRange';

describe('classifyDynamicRange', () => {
    it.each([
        ['DoVi', 'dv', 'DV'],
        ['DoVi/HDR10', 'dv', 'DV'],
        ['DoVi/HLG', 'dv', 'DV'],
        ['DolbyVision', 'dv', 'DV'],
        ['Dolby Vision', 'dv', 'DV'],
        ['HDR10+', 'hdr10plus', 'HDR10+'],
        ['HDR10PLUS', 'hdr10plus', 'HDR10+'],
        ['HDR10', 'hdr10', 'HDR10'],
        ['HDR', 'hdr10', 'HDR10'],
        ['PQ', 'hdr10', 'HDR10'],
        ['HLG', 'hlg', 'HLG'],
        ['SDR', 'sdr', 'SDR'],
        ['none', 'sdr', 'SDR'],
        ['', 'sdr', 'SDR'],
    ])('classifies %s as %s', (input, kind, short) => {
        const info = classifyDynamicRange(input);
        expect(info.kind).toBe(kind);
        expect(info.short).toBe(short);
    });

    it('treats null and undefined as SDR', () => {
        expect(classifyDynamicRange(null).kind).toBe('sdr');
        expect(classifyDynamicRange(undefined).kind).toBe('sdr');
    });

    it('prefers Dolby Vision over a compatible base label', () => {
        expect(classifyDynamicRange('DoVi/HDR10').kind).toBe('dv');
    });

    it('does not read SDR as HDR', () => {
        expect(isHdr('SDR')).toBe(false);
        expect(isHdr('HDR10')).toBe(true);
        expect(isHdr(null)).toBe(false);
    });
});

describe('effectiveDynamicRange', () => {
    it('uses the output range when transcoding', () => {
        expect(effectiveDynamicRange('DoVi', 'SDR', true)).toBe('SDR');
    });

    it('uses the source range on a direct play', () => {
        expect(effectiveDynamicRange('DoVi', 'SDR', false)).toBe('DoVi');
    });

    it('falls back to the source when there is no output range', () => {
        expect(effectiveDynamicRange('HDR10', undefined, true)).toBe('HDR10');
    });
});
