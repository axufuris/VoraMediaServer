import { afterEach, describe, expect, it, vi } from 'vitest';
import { startDownload } from './startDownload';

const watchClicks = () => {
    const opened: string[] = [];
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) { opened.push(this.href); });
    return opened;
};

afterEach(() => { vi.restoreAllMocks(); });

describe('startDownload', () => {
    it('opens an address on this server or another one, as it was given', () => {
        const opened = watchClicks();
        startDownload('/api/book-downloads/file/abc.def');
        startDownload('https://vora.example.com/media%20server/api/book-downloads/file/abc.def');
        expect(opened).toEqual([`${window.location.origin}/api/book-downloads/file/abc.def`, 'https://vora.example.com/media%20server/api/book-downloads/file/abc.def']);
    });

    it('refuses an address that would run code', () => {
        const opened = watchClicks();
        expect(() => startDownload('javascript:alert(1)')).toThrow('not a web address');
        expect(opened).toEqual([]);
    });
});
