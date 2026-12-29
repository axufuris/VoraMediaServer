import { readFileSync } from 'node:fs';

export const readTokensCss = (): string => readFileSync('src/styles/tokens.css', 'utf8');

export const squeezeCss = (text: string): string => text
    .replace(/\/\*[\s\S]*?\*\//g, '')
    .replace(/\s+/g, ' ')
    .replace(/\(\s+/g, '(')
    .replace(/\s+\)/g, ')')
    .replace(/\s*([,>{};])\s*/g, '$1')
    .trim();

interface CssRule {
    atRules: string;
    selectors: string[];
    declarations: string[];
}

const isQuote = (char: string): boolean => char === '"' || char === "'";

const stringEnd = (text: string, open: number): number => {
    const quote = text[open];
    for (let index = open + 1; index < text.length; index++) {
        if (text[index] === '\\') index++;
        else if (text[index] === quote) return index;
    }
    throw new Error(`The stylesheet never closes the ${quote} string at ${text.slice(open, open + 40)}`);
};

const mapOutsideStrings = (text: string, change: (part: string) => string): string => {
    let result = '';
    let part = '';
    for (let index = 0; index < text.length; index++) {
        const char = text[index];
        if (char === '\\') {
            part += text.slice(index, index + 2);
            index++;
        } else if (isQuote(char)) {
            const end = stringEnd(text, index);
            result += change(part) + text.slice(index, end + 1);
            part = '';
            index = end;
        } else {
            part += char;
        }
    }
    return result + change(part);
};

const withoutComments = (css: string): string => {
    let result = '';
    for (let index = 0; index < css.length; index++) {
        const char = css[index];
        if (char === '\\') {
            result += css.slice(index, index + 2);
            index++;
        } else if (isQuote(char)) {
            const end = stringEnd(css, index);
            result += css.slice(index, end + 1);
            index = end;
        } else if (char === '/' && css[index + 1] === '*') {
            const end = css.indexOf('*/', index + 2);
            if (end === -1) throw new Error(`The stylesheet never closes the comment at ${css.slice(index, index + 40)}`);
            index = end + 1;
        } else {
            result += char;
        }
    }
    return result;
};

const splitTopLevel = (text: string, separator: string): string[] => {
    const parts: string[] = [];
    let depth = 0;
    let start = 0;
    for (let index = 0; index < text.length; index++) {
        const char = text[index];
        if (char === '\\') index++;
        else if (isQuote(char)) index = stringEnd(text, index);
        else if (char === '(' || char === '[') depth++;
        else if (char === ')' || char === ']') depth--;
        else if (char === separator && depth === 0) {
            parts.push(text.slice(start, index));
            start = index + 1;
        }
    }
    parts.push(text.slice(start));
    return parts.map(part => part.trim()).filter(Boolean);
};

const declarationOf = (text: string): string => mapOutsideStrings(text, part => part
    .replace(/\s+/g, ' ')
    .replace(/\(\s+/g, '(')
    .replace(/\s+\)/g, ')')
    .replace(/\s*,\s*/g, ', ')
    .replace(/\s*>\s*/g, '>'))
    .trim()
    .replace(/\s*:\s*/, ': ');

const nestedSelectors = (selectors: string[], parents: string[] | null): string[] => parents === null
    ? selectors
    : parents.flatMap(parent => selectors.map(selector => squeezeCss(selector.includes('&')
        ? mapOutsideStrings(selector, part => part.split('&').join(parent))
        : `${parent} ${selector}`)));

const rulesOf = (css: string): CssRule[] => {
    const text = withoutComments(css);
    const rules: CssRule[] = [];
    const holders = new Set<CssRule>();
    let index = 0;

    const addDeclaration = (owner: CssRule | null, raw: string) => {
        const declaration = raw.trim();
        if (owner && declaration) owner.declarations.push(declarationOf(declaration));
    };

    const readBlock = (atRules: string[], parents: string[] | null, owner: CssRule | null, opener: string | null): void => {
        let start = index;
        let depth = 0;
        for (; index < text.length; index++) {
            const char = text[index];
            if (char === '\\') index++;
            else if (isQuote(char)) index = stringEnd(text, index);
            else if (char === '(' || char === '[') depth++;
            else if (char === ')' || char === ']') depth--;
            else if (depth > 0) continue;
            else if (char === ';') {
                addDeclaration(owner, text.slice(start, index));
                start = index + 1;
            } else if (char === '}') {
                if (opener === null) throw new Error(`The stylesheet closes a block it never opened, after ${text.slice(Math.max(0, index - 40), index).trim()}`);
                addDeclaration(owner, text.slice(start, index));
                index++;
                return;
            } else if (char === '{') {
                const prelude = squeezeCss(text.slice(start, index));
                if (!prelude) throw new Error(`The stylesheet opens a block with no selector, after ${text.slice(Math.max(0, index - 40), index).trim()}`);
                index++;
                readChild(prelude, atRules, parents);
                start = index;
                index--;
            }
        }
        if (opener !== null) throw new Error(`The stylesheet never closes ${opener}`);
    };

    const readChild = (prelude: string, atRules: string[], parents: string[] | null) => {
        if (prelude.startsWith('@')) {
            const inner = [...atRules, prelude];
            const holder: CssRule = parents === null
                ? { atRules: atRules.join(' '), selectors: [prelude], declarations: [] }
                : { atRules: inner.join(' '), selectors: parents, declarations: [] };
            rules.push(holder);
            holders.add(holder);
            readBlock(inner, parents, holder, prelude);
            return;
        }
        const selectors = nestedSelectors(splitTopLevel(prelude, ','), parents);
        const rule: CssRule = { atRules: atRules.join(' '), selectors, declarations: [] };
        rules.push(rule);
        readBlock(atRules, selectors, rule, prelude);
    };

    readBlock([], null, null, null);
    return rules.filter(rule => !holders.has(rule) || rule.declarations.length > 0);
};

const indexesOf = (rules: CssRule[], selector: string, atRule: string): number[] => {
    const wanted = squeezeCss(selector);
    const within = squeezeCss(atRule);
    const found = rules.flatMap((rule, index) => rule.atRules === within && rule.selectors.includes(wanted) ? [index] : []);
    if (found.length === 0) throw new Error(`No rule for ${wanted}${within ? ` inside ${within}` : ' outside every at-rule'} in the stylesheet`);
    return found;
};

export const declarationsOf = (css: string, selector: string, atRule = ''): string[] => {
    const rules = rulesOf(css);
    return indexesOf(rules, selector, atRule).flatMap(index => rules[index].declarations);
};

export const ruleComesAfter = (css: string, later: string, earlier: string, atRule = ''): boolean => {
    const rules = rulesOf(css);
    return Math.min(...indexesOf(rules, later, atRule)) > Math.max(...indexesOf(rules, earlier, atRule));
};
