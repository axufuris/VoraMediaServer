import { cleanChapter, parseChapter } from './cleanChapter';

const chapter = (body: string) => new DOMParser().parseFromString(
    `<html xmlns="http://www.w3.org/1999/xhtml"><head><script>x()</script><meta http-equiv="refresh" content="0"/><base href="http://elsewhere/"/></head><body>${body}</body></html>`,
    'application/xhtml+xml',
);

describe('cleanChapter', () => {
    it('removes everything that can run or load a page', () => {
        const cleaned = cleanChapter(chapter('<iframe src="a"/><object data="a"/><embed src="a"/><form action="a"><p>in a form</p></form><svg xmlns="http://www.w3.org/2000/svg"><script>x()</script></svg><p>kept</p>'));
        expect(cleaned.querySelectorAll('script, iframe, object, embed, form, base, meta')).toHaveLength(0);
        expect(cleaned.body.textContent).toContain('kept');
    });

    it('removes handlers and script addresses, however they are written', () => {
        const cleaned = cleanChapter(chapter('<p onclick="x()" ONLOAD="x()">a</p><a href="java&#10;script:x()">b</a><a href=" JavaScript:x()">c</a><a href="chapter2.xhtml#n1">d</a>'));
        expect(Array.from(cleaned.querySelectorAll('p')[0].attributes)).toHaveLength(0);
        expect(Array.from(cleaned.querySelectorAll('a')).map(a => a.getAttribute('href'))).toEqual([null, null, 'chapter2.xhtml#n1']);
    });
});

describe('parseChapter', () => {
    it('still reads a chapter with broken markup', () => {
        expect(parseChapter('<html><body><p>one<br>two &nbsp;</p></body></html>').body.textContent).toContain('two');
        expect(parseChapter('<html xmlns="http://www.w3.org/1999/xhtml"><body><p>fine</p></body></html>').contentType).toBe('application/xhtml+xml');
    });
});
