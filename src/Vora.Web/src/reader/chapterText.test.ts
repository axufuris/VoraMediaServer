import { findQuote, findWords, quoteFrom, quoteOfElement, quoteOfRange, shortened } from './chapterText';

const chapter = (body: string) => new DOMParser().parseFromString(`<html><body>${body}</body></html>`, 'text/html');

describe('findQuote', () => {
    it('finds a quote that runs over several elements', () => {
        const range = findQuote(chapter('<p>Who <em>cares</em> for you?</p>'), { highlight: 'Who cares for' });
        expect(range?.toString()).toBe('Who cares for');
    });

    it('picks the repeat whose surroundings match', () => {
        const page = chapter('<p>one said Alice. two said Alice. three</p>');
        const range = findQuote(page, { before: 'two ', highlight: 'said Alice', after: '. three' });
        expect(range?.startOffset).toBe(20);
    });

    it('pays no attention to spaces and line breaks', () => {
        const page = chapter('<p>Down  the\n      rabbit\u00ADhole\n<b>she</b> went.</p>\n<p>Then\nshe fell.</p>');
        expect(findQuote(page, { highlight: 'the rabbithole she went. Then she' })?.toString()).toBe('the\n      rabbit\u00ADhole\nshe went.\nThen\nshe');
        expect(findQuote(page, { highlight: ' \n ' })).toBeUndefined();
    });

    it('compares the surroundings without their spaces too', () => {
        const page = chapter('<p>one\n said Alice.\n two\n  said Alice. three</p>');
        const range = findQuote(page, { before: 'Alice. two ', highlight: 'said Alice', after: '. three' });
        expect(range?.startOffset).toBe(24);
    });

    it('does not settle for similar words', () => {
        expect(findQuote(chapter('<p>Who cared for you?</p>'), { highlight: 'Who cares for you' })).toBeUndefined();
        expect(findQuote(chapter('<p>text</p>'), undefined)).toBeUndefined();
    });
});

describe('a selected passage', () => {
    const select = (page: Document, from: [Node, number], to: [Node, number]) => {
        const range = page.createRange();
        range.setStart(...from);
        range.setEnd(...to);
        return range;
    };

    it('keeps the words around it and finds itself again', () => {
        const page = chapter('<p>one fish</p><p>two <b>fish</b> red fish</p>');
        const [, second] = page.querySelectorAll('p');
        const quote = quoteOfRange(page, select(page, [second.childNodes[0], 3], [second.childNodes[2], 4]));
        expect(quote).toEqual({ before: 'one fishtwo ', highlight: 'fish red', after: ' fish' });
        expect(findQuote(page, quote)?.startContainer).toBe(second.querySelector('b')?.firstChild);
    });

    it('takes only the elements a selection covers', () => {
        const page = chapter('<p>one</p><p>two</p><p>three</p>');
        expect(quoteOfRange(page, select(page, [page.body, 1], [page.body, 2]))?.highlight).toBe('two');
        expect(quoteOfRange(page, select(page, [page.body, 0], [page.body, 0]))).toBeUndefined();
    });

    it('stops at a whole word within 4,000 characters', () => {
        const page = chapter(`<p>${'whale '.repeat(1000)}</p>`);
        const quote = quoteOfRange(page, select(page, [page.body, 0], [page.body, 1]));
        expect(quote?.highlight).toBe('whale '.repeat(666).trim());
        expect(shortened(` ${'whale '.repeat(1000)}`)).toBe(quote?.highlight);
        expect(shortened('a'.repeat(3999) + '\u{1F40B}'.repeat(9))).toBe('a'.repeat(3999));
        expect(shortened(' rab\u00ADbit ')).toBe('rabbit');
    });
});

describe('quotes', () => {
    it('round-trips a place through its quote', () => {
        const page = chapter('<p>The first line.</p><p>   The second line goes on.</p>');
        const quote = quoteFrom(page, page.querySelectorAll('p')[1].firstChild as Text, 0);
        expect(quote?.highlight).toBe('The second line goes on.');
        expect(findQuote(page, quote)?.startContainer.parentElement).toBe(page.querySelectorAll('p')[1]);
    });

    it('takes a whole spoken sentence without the spaces around it', () => {
        const page = chapter('<p><span id="s1"> Call <i>me</i> Ishmael. </span>Some years ago</p>');
        expect(quoteOfElement(page, page.getElementById('s1')!)?.highlight).toBe('Call me Ishmael.');
    });

    it('finds words in any case and over line breaks, and takes signs as written', () => {
        const found = findWords(chapter('<p>Down the\n rabbit hole. down THE Rabbit (sic)</p>'), 'the rabbit');
        expect(found.map(quote => quote.highlight)).toEqual(['the\n rabbit', 'THE Rabbit']);
        expect(findWords(chapter('<p>a (sic) b</p>'), '(sic)')).toHaveLength(1);
    });
});
