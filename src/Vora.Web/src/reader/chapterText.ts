import type { ReadingQuote } from './readingTypes';

interface Piece {
    node: Text;
    start: number;
}

interface ChapterText {
    text: string;
    pieces: Piece[];
}

const CONTEXT = 32;
const QUOTE = 60;
const LONGEST_PASSAGE = 4000;
const LONGEST_WORD = 100;

function textOf(chapter: Document): ChapterText {
    const pieces: Piece[] = [];
    let text = '';
    if (!chapter.body) return { text, pieces };
    const walker = chapter.createTreeWalker(chapter.body, NodeFilter.SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        pieces.push({ node: node as Text, start: text.length });
        text += node.nodeValue ?? '';
    }
    return { text, pieces };
}

function pointAt(pieces: Piece[], offset: number): { node: Text; offset: number } {
    let low = 0;
    let high = pieces.length - 1;
    while (low < high) {
        const middle = Math.ceil((low + high) / 2);
        if (pieces[middle].start <= offset) low = middle;
        else high = middle - 1;
    }
    return { node: pieces[low].node, offset: Math.min(offset - pieces[low].start, pieces[low].node.length) };
}

function sharedEnd(a: string, b: string): number {
    let count = 0;
    while (count < a.length && count < b.length && a[a.length - 1 - count] === b[b.length - 1 - count]) count++;
    return count;
}

function sharedStart(a: string, b: string): number {
    let count = 0;
    while (count < a.length && count < b.length && a[count] === b[count]) count++;
    return count;
}

const UNSEEN = /[\s\u00AD\u200B-\u200D\u2060\uFEFF]+/g;
const SEEN = /[^\s\u00AD\u200B-\u200D\u2060\uFEFF]+/g;

const lettersOf = (text: string): string => text.replace(UNSEEN, '');

function lettersWithPlaces(text: string): { letters: string; places: Uint32Array } {
    const places = new Uint32Array(text.length);
    let count = 0;
    const letters = text.replace(SEEN, (word, at: number) => {
        for (let next = 0; next < word.length; next++) places[count++] = at + next;
        return word;
    }).replace(UNSEEN, '');
    return { letters, places };
}

export function findQuote(chapter: Document, quote: ReadingQuote | undefined): Range | undefined {
    const wanted = lettersOf(quote?.highlight ?? '');
    if (!wanted) return undefined;
    const before = lettersOf(quote?.before ?? '');
    const after = lettersOf(quote?.after ?? '');
    const { text, pieces } = textOf(chapter);
    const { letters, places } = lettersWithPlaces(text);
    let best = -1;
    let bestScore = -1;
    for (let at = letters.indexOf(wanted); at >= 0; at = letters.indexOf(wanted, at + 1)) {
        const score = sharedEnd(letters.slice(Math.max(0, at - 200), at), before)
            + sharedStart(letters.slice(at + wanted.length, at + wanted.length + 200), after);
        if (score > bestScore) {
            best = at;
            bestScore = score;
        }
    }
    if (best < 0) return undefined;
    const range = chapter.createRange();
    const from = pointAt(pieces, places[best]);
    const to = pointAt(pieces, places[best + wanted.length - 1]);
    range.setStart(from.node, from.offset);
    range.setEnd(to.node, to.offset + 1);
    return range;
}

function quoteBetween(text: string, from: number, to: number): ReadingQuote | undefined {
    if (!text.slice(from, to).trim()) return undefined;
    return { before: text.slice(Math.max(0, from - CONTEXT), from), highlight: text.slice(from, to), after: text.slice(to, to + CONTEXT) };
}

export function quoteFrom(chapter: Document, node: Text, offset: number): ReadingQuote | undefined {
    const { text, pieces } = textOf(chapter);
    const piece = pieces.find(p => p.node === node);
    if (!piece) return undefined;
    let from = piece.start + offset;
    while (from < text.length && !text[from].trim()) from++;
    return quoteBetween(text, from, Math.min(text.length, from + QUOTE));
}

export function quoteOfElement(chapter: Document, element: Element): ReadingQuote | undefined {
    const { text, pieces } = textOf(chapter);
    const inside = pieces.filter(p => element.contains(p.node));
    if (!inside.length) return undefined;
    const last = inside[inside.length - 1];
    let from = inside[0].start;
    let to = last.start + last.node.length;
    while (from < to && !text[from].trim()) from++;
    while (to > from && !text[to - 1].trim()) to--;
    return quoteBetween(text, from, to);
}

function passageEnd(text: string, from: number, to: number): number {
    if (to - from <= LONGEST_PASSAGE) return to;
    const cut = from + LONGEST_PASSAGE;
    const word = text.slice(cut - LONGEST_WORD, cut).search(/\s\S*$/);
    if (word >= 0) return cut - LONGEST_WORD + word;
    return /[\uD800-\uDBFF]/.test(text[cut - 1]) ? cut - 1 : cut;
}

export function shortened(passage: string): string {
    const text = passage.replace(/[\u00AD\u200B\u2060\uFEFF]/g, '').trim();
    return text.slice(0, passageEnd(text, 0, text.length)).trimEnd();
}

export function quoteOfRange(chapter: Document, range: Range): ReadingQuote | undefined {
    const { text, pieces } = textOf(chapter);
    const inside = pieces.filter(p => range.intersectsNode(p.node));
    if (!inside.length) return undefined;
    const first = inside[0];
    const last = inside[inside.length - 1];
    let from = first.start + (first.node === range.startContainer ? range.startOffset : 0);
    let to = last.start + (last.node === range.endContainer ? range.endOffset : last.node.length);
    while (from < to && !text[from].trim()) from++;
    to = passageEnd(text, from, to);
    while (to > from && !text[to - 1].trim()) to--;
    return quoteBetween(text, from, to);
}

export function findWords(chapter: Document, words: string): ReadingQuote[] {
    const { text } = textOf(chapter);
    const pattern = new RegExp(words.split(/\s+/).map(word => word.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('\\s+'), 'gi');
    const found: ReadingQuote[] = [];
    for (let match = pattern.exec(text); match; match = pattern.exec(text)) {
        const quote = quoteBetween(text, match.index, match.index + match[0].length);
        if (quote) found.push(quote);
    }
    return found;
}

const MAX_LOOKS = 4000;

export function firstShownQuote(chapter: Document, width: number, height: number, startsAtRight: boolean): ReadingQuote | undefined {
    if (!chapter.body) return undefined;
    const earlier = (rect: DOMRect): boolean => rect.bottom <= 1 || (startsAtRight ? rect.left >= width - 1 : rect.right <= 1);
    const shown = (rect: DOMRect): boolean => !earlier(rect) && rect.top < height && rect.left < width && rect.right > 0;
    const range = chapter.createRange();
    const rectAt = (node: Text, at: number): DOMRect => {
        range.setStart(node, at);
        range.setEnd(node, at + 1);
        return range.getBoundingClientRect();
    };
    const walker = chapter.createTreeWalker(chapter.body, NodeFilter.SHOW_TEXT);
    for (let found = walker.nextNode(); found; found = walker.nextNode()) {
        const node = found as Text;
        if (!node.data.trim()) continue;
        range.selectNodeContents(node);
        const rects = Array.from(range.getClientRects());
        if (!rects.some(shown)) continue;
        let low = 0;
        let high = node.length;
        while (high - low > 1) {
            const middle = (low + high) >> 1;
            const rect = rectAt(node, middle);
            if ((rect.width > 0 || rect.height > 0) && earlier(rect)) low = middle;
            else high = middle;
        }
        for (let at = low; at < Math.min(node.length, low + MAX_LOOKS); at++) {
            if (!node.data[at].trim()) continue;
            const rect = rectAt(node, at);
            if ((rect.width > 0 || rect.height > 0) && shown(rect)) return quoteFrom(chapter, node, at);
        }
    }
    return undefined;
}
