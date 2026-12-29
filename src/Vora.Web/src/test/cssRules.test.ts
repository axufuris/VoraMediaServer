import { describe, expect, it } from 'vitest';
import { declarationsOf, ruleComesAfter } from './cssRules';

const css = `
[data-vora-client] .vora-row { color: var(--vora-text-primary); }
@media (width < 48rem) {
    [data-vora-client] .vora-row { color: var(--vora-text-muted); }
    [data-vora-client] .vora-phone-only { display: block; }
}
@keyframes vora-pulse {
    0%, 100% { opacity: 1; }
}
[data-vora-client] .vora-row:focus-visible,
[data-vora-client] .vora-pill:focus-visible { background: var(--vora-accent-500); }
`;

describe('css rule helpers', () => {
    it('reads a rule outside every at-rule unless told which at-rule to look in', () => {
        expect(declarationsOf(css, '[data-vora-client] .vora-row')).toEqual(['color: var(--vora-text-primary)']);
        expect(declarationsOf(css, '[data-vora-client] .vora-row', '@media (width < 48rem)')).toEqual(['color: var(--vora-text-muted)']);
        expect(declarationsOf(css, '[data-vora-client] .vora-pill:focus-visible')).toEqual(['background: var(--vora-accent-500)']);
    });

    it('throws for a selector the stylesheet lacks, so no check passes on nothing', () => {
        expect(() => declarationsOf(css, '[data-vora-client] .vora-missing')).toThrow(/No rule for/);
        expect(() => declarationsOf(css, '[data-vora-client] .vora-phone-only')).toThrow(/outside every at-rule/);
        expect(() => declarationsOf(css, '[data-vora-client] .vora-row', '@media (width >= 48rem)')).toThrow(/inside @media/);
        expect(() => ruleComesAfter(css, '[data-vora-client] .vora-missing', '[data-vora-client] .vora-row')).toThrow(/No rule for/);
    });

    it('orders rules within the same at-rule only', () => {
        expect(ruleComesAfter(css, '[data-vora-client] .vora-row:focus-visible', '[data-vora-client] .vora-row')).toBe(true);
        expect(ruleComesAfter(css, '[data-vora-client] .vora-row', '[data-vora-client] .vora-row:focus-visible')).toBe(false);
        expect(declarationsOf(css, '0%', '@keyframes vora-pulse')).toEqual(['opacity: 1']);
    });
});
