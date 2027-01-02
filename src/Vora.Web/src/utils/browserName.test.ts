import { describe, expect, it } from 'vitest';
import { browserName } from './browserName';

const CHROME = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36';

describe('browserName', () => {
    it.each([
        [CHROME, 'Windows 10/11', 'Chrome on Windows'],
        [`${CHROME} Edg/140.0.0.0`, 'Windows 10/11', 'Edge on Windows'],
        [`${CHROME} OPR/120.0.0.0`, 'Linux', 'Opera on Linux'],
        ['Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Safari/605.1.15', 'macOS', 'Safari on macOS'],
        ['Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) CriOS/140.0 Mobile/15E148 Safari/604.1', 'iOS', 'Chrome on iOS'],
        ['Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0', 'Linux', 'Firefox on Linux'],
        ['something else', 'Unknown OS', 'Web browser'],
    ])('names the browser and the system of %s', (userAgent, system, expected) => {
        expect(browserName(userAgent, system)).toBe(expected);
    });
});
