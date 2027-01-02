const MARKS = /[<＜]+|[>＞]+|[«‹⟨⟪〈《{]|[»›⟩⟫〉》}]|[*_~|\\#•◦▪■□●○◆◇★☆❖❦❧†‡]+/g;
const OPENING = /^[<＜«‹⟨⟪〈《{]/;
const CLOSING = /^[>＞»›⟩⟫〉》}]/;
const NUMBER_BEFORE = /(?:^|[^\p{L}\p{N}'’])\p{N}+%?$/u;
const LETTER_BEFORE = /(?:^|[^\p{L}\p{N}'’])\p{L}$/u;
const WORD_BEFORE = /[\p{L}\p{N}%)]$/u;
const NUMBER_AFTER = /^[$£€]?[-−]?\.?\p{N}/u;
const LETTER_AFTER = /^\p{L}(?![\p{L}\p{N}'’])/u;
const LETTER_OR_NUMBER = /[\p{L}\p{N}]/u;
const NEARBY = 24;

function isSum(mark: string, before: string, after: string, isOnlyOne: boolean): boolean {
    const isSpaced = /\s$/.test(before);
    if (isSpaced !== /^\s/.test(after)) return false;
    const left = before.trimEnd();
    const right = after.trimStart();
    if (mark === '*') return NUMBER_BEFORE.test(left) && NUMBER_AFTER.test(right);
    if ((NUMBER_BEFORE.test(left) || LETTER_BEFORE.test(left)) && (NUMBER_AFTER.test(right) || LETTER_AFTER.test(right))) return true;
    return isSpaced && isOnlyOne && WORD_BEFORE.test(left) && NUMBER_AFTER.test(right);
}

/** A text without the marks a device's voice would say by name. Empty when nothing is left to say. The same rule is in every app, see docs/voices.md. */
export function forDeviceVoice(text: string): string {
    const isOnlyOne = (text.match(/[<>]/g)?.length ?? 0) === 1;
    const spoken = text.replace(MARKS, (mark: string, at: number) => {
        const before = text.slice(Math.max(0, at - NEARBY), at);
        const after = text.slice(at + mark.length, at + mark.length + NEARBY);
        if (/^[<>*]$/.test(mark) && isSum(mark, before, mark === '*' ? after : after.replace(/^=/, ''), isOnlyOne)) return mark;
        if (OPENING.test(mark)) return '“';
        if (CLOSING.test(mark)) return '”';
        const isInside = LETTER_OR_NUMBER.test(before.slice(-1)) && LETTER_OR_NUMBER.test(after.slice(0, 1));
        if (mark === '#' && (LETTER_OR_NUMBER.test(before.slice(-1)) || LETTER_OR_NUMBER.test(after.slice(0, 1)))) return mark;
        return isInside && /^[_|\\]+$/.test(mark) ? ' ' : '';
    }).trim();
    return LETTER_OR_NUMBER.test(spoken) ? spoken : '';
}
