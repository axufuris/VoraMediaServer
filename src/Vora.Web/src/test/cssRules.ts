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
    selectors: string[];
    declarations: string[];
}

const rulesOf = (css: string): CssRule[] => [...squeezeCss(css).matchAll(/([^{}]+)\{([^{}]*)\}/g)]
    .map(([, selectors, body]) => ({
        selectors: selectors.split(/,(?![^(]*\))/).map(found => found.trim()),
        declarations: body.split(';')
            .map(declaration => declaration.trim().replace(/\s*:\s*/, ': ').replace(/,/g, ', '))
            .filter(Boolean),
    }));

const indexesOf = (rules: CssRule[], selector: string): number[] => {
    const wanted = squeezeCss(selector);
    return rules.flatMap((rule, index) => rule.selectors.includes(wanted) ? [index] : []);
};

export const declarationsOf = (css: string, selector: string): string[] => {
    const rules = rulesOf(css);
    return indexesOf(rules, selector).flatMap(index => rules[index].declarations);
};

export const ruleComesAfter = (css: string, later: string, earlier: string): boolean => {
    const rules = rulesOf(css);
    const after = indexesOf(rules, later);
    const before = indexesOf(rules, earlier);
    return after.length > 0 && before.length > 0 && Math.min(...after) > Math.max(...before);
};
