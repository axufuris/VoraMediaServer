import { describe, it, expect } from 'vitest';
import { hasVoraPhoneApp, isLinkPath, linkCodeOf, voraAppLink } from './voraAppLink';

describe('voraAppLink', () => {
    it('hands the app the server and the code', () => {
        expect(voraAppLink('https://watch.example.org/', 'bcdf-ghjk')).toBe('vora://link?server=https%3A%2F%2Fwatch.example.org&code=BCDFGHJK');
    });

    it('offers the app on phones and tablets only', () => {
        expect(hasVoraPhoneApp('Mozilla/5.0 (Linux; Android 15; Pixel 9)', 5)).toBe(true);
        expect(hasVoraPhoneApp('Mozilla/5.0 (iPhone; CPU iPhone OS 26_0 like Mac OS X)', 5)).toBe(true);
        expect(hasVoraPhoneApp('Mozilla/5.0 (Macintosh; Intel Mac OS X 15_0)', 5)).toBe(true);
        expect(hasVoraPhoneApp('Mozilla/5.0 (Macintosh; Intel Mac OS X 15_0)', 0)).toBe(false);
        expect(hasVoraPhoneApp('Mozilla/5.0 (Windows NT 10.0; Win64; x64)', 0)).toBe(false);
    });

    it('knows a remembered TV sign-in and reads its code', () => {
        expect(isLinkPath('/link?code=BCDFGHJK')).toBe(true);
        expect(isLinkPath('/link')).toBe(true);
        expect(isLinkPath('/linked-sign-ins')).toBe(false);
        expect(isLinkPath(null)).toBe(false);
        expect(linkCodeOf('/link?code=bcdf-ghjk')).toBe('BCDFGHJK');
        expect(linkCodeOf('/link')).toBeNull();
        expect(linkCodeOf('/movies?code=BCDFGHJK')).toBeNull();
    });
});
