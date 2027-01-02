import type { ComicPanel } from './guidedView';

export type ComicTextKind = 'Speech' | 'Caption' | 'Sound';

export interface ComicTextRegion extends ComicPanel {
    kind: ComicTextKind;
    text: string;
    panel?: number | null;
}

const CAPITALS = /\p{Lu}/u;
const SMALL = /\p{Ll}/gu;
const SENTENCE_START = /(^|[.!?…]["'”’)>»]*\s+)(["'“‘(¿¡<«]*)(\p{Ll})/gu;
const MOSTLY_CAPITALS = 0.3;

export function languageOf(text: string): string | undefined {
    if (/[\p{Script=Hiragana}\p{Script=Katakana}]/u.test(text)) return 'ja';
    if (/\p{Script=Hangul}/u.test(text)) return 'ko';
    return /\p{Script=Han}/u.test(text) ? 'zh' : undefined;
}

export function spokenText(text: string): string {
    const plain = text.replace(/\s*(?:--+|[—–])\s*/g, ', ').replace(/\.{2,}/g, '…').replace(/[*_~|\\]/g, '').replace(/\s+/g, ' ').trim().replace(/^,\s*|,$/g, '');
    const letters = plain.match(/\p{L}/gu)?.length ?? 0;
    if (letters === 0) return '';
    if (!CAPITALS.test(plain) || (plain.match(SMALL)?.length ?? 0) > letters * MOSTLY_CAPITALS) return plain;
    return plain.toLowerCase()
        .replace(SENTENCE_START, (_, before: string, marks: string, letter: string) => `${before}${marks}${letter.toUpperCase()}`)
        .replace(/\bi\b/g, 'I');
}
