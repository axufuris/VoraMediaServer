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

const declarationsIn = (body: string): string[] => body.split(';')
    .map(declaration => declaration.trim().replace(/\s*:\s*/, ': ').replace(/,/g, ', '))
    .filter(Boolean);

const rulesOf = (css: string): CssRule[] => {
    const text = squeezeCss(css);
    const rules: CssRule[] = [];
    const atRules: string[] = [];
    let start = 0;
    for (let index = 0; index < text.length; index++) {
        const char = text[index];
        if (char === ';') {
            start = index + 1;
        } else if (char === '}') {
            atRules.pop();
            start = index + 1;
        } else if (char === '{') {
            const prelude = text.slice(start, index).trim();
            const close = text.indexOf('}', index);
            const nested = text.indexOf('{', index + 1);
            if (close === -1) throw new Error(`The stylesheet never closes ${prelude}`);
            if (nested !== -1 && nested < close) {
                atRules.push(prelude);
                start = index + 1;
            } else {
                rules.push({
                    atRules: atRules.join(' '),
                    selectors: prelude.split(/,(?![^(]*\))/).map(found => found.trim()),
                    declarations: declarationsIn(text.slice(index + 1, close)),
                });
                index = close;
                start = close + 1;
            }
        }
    }
    return rules;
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
