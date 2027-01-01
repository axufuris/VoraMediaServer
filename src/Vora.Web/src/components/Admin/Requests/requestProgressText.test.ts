import { describe, expect, it } from 'vitest';
import type { RequestProgressVM } from '../../../api/Discovery/requestAdminService';
import { progressText } from './requestProgressText';

describe('request progress', () => {
    it.each<[RequestProgressVM, string]>([
        [{ stage: 'Searching' }, 'Looking for a copy'],
        [{ stage: 'Downloading', percent: 41.6 }, 'Downloading 42%'],
        [{ stage: 'Downloading', percent: null, have: 3, wanted: 12 }, 'Downloading, 3 of 12 there'],
        [{ stage: 'Available', have: 1, wanted: 1 }, 'Downloaded, waiting for Vora to scan it'],
    ])('says it in words', (progress, text) => {
        expect(progressText(progress)).toBe(text);
    });
});
