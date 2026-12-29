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

    it('reads braces, semicolons, commas and spaces inside quoted strings as part of the value', () => {
        const quoted = `
[data-vora-client] .vora-brace::before { content: "}"; color: var(--vora-text-primary); }
[data-vora-client] .vora-open::after { content: '{ a; b }'; }
[data-vora-client] .vora-font { font-family: "Open  Sans,  Bold", serif; content: "/* kept */"; }
[data-vora-client] [title="a, b"] { color: var(--vora-text-muted); }
[data-vora-client] .vora-after { color: var(--vora-accent-500); }
`;
        expect(declarationsOf(quoted, '[data-vora-client] .vora-brace::before')).toEqual(['content: "}"', 'color: var(--vora-text-primary)']);
        expect(declarationsOf(quoted, '[data-vora-client] .vora-open::after')).toEqual(["content: '{ a; b }'"]);
        expect(declarationsOf(quoted, '[data-vora-client] .vora-font')).toEqual(['font-family: "Open  Sans,  Bold", serif', 'content: "/* kept */"']);
        expect(declarationsOf(quoted, '[data-vora-client] [title="a, b"]')).toEqual(['color: var(--vora-text-muted)']);
        expect(declarationsOf(quoted, '[data-vora-client] .vora-after')).toEqual(['color: var(--vora-accent-500)']);
        expect(ruleComesAfter(quoted, '[data-vora-client] .vora-after', '[data-vora-client] .vora-brace::before')).toBe(true);
    });

    it('resolves native nesting against the parent selectors, & or not, and keeps the parent its own declarations', () => {
        const nested = `
[data-vora-client] .vora-card, [data-vora-client] .vora-tile {
    color: var(--vora-text-primary);
    &:hover { color: var(--vora-accent-500); }
    .vora-title { color: var(--vora-text-muted); }
    > .vora-icon { opacity: 1; }
    @media (width < 48rem) {
        color: var(--vora-text-secondary);
        &:focus-visible { background: var(--vora-accent-500); }
    }
    border-color: var(--vora-border-subtle);
}
`;
        expect(declarationsOf(nested, '[data-vora-client] .vora-card')).toEqual(['color: var(--vora-text-primary)', 'border-color: var(--vora-border-subtle)']);
        expect(declarationsOf(nested, '[data-vora-client] .vora-tile:hover')).toEqual(['color: var(--vora-accent-500)']);
        expect(declarationsOf(nested, '[data-vora-client] .vora-card .vora-title')).toEqual(['color: var(--vora-text-muted)']);
        expect(declarationsOf(nested, '[data-vora-client] .vora-card > .vora-icon')).toEqual(['opacity: 1']);
        expect(declarationsOf(nested, '[data-vora-client] .vora-tile', '@media (width < 48rem)')).toEqual(['color: var(--vora-text-secondary)']);
        expect(declarationsOf(nested, '[data-vora-client] .vora-card:focus-visible', '@media (width < 48rem)')).toEqual(['background: var(--vora-accent-500)']);
        expect(() => declarationsOf(nested, '[data-vora-client] .vora-card:focus-visible')).toThrow(/outside every at-rule/);
        expect(ruleComesAfter(nested, '[data-vora-client] .vora-card:hover', '[data-vora-client] .vora-card')).toBe(true);
    });

    it('reads @supports inside @media as both at-rules, in order', () => {
        const supports = `
@media (width < 48rem) {
    @supports (display: grid) {
        [data-vora-client] .vora-grid { display: grid; }
    }
    [data-vora-client] .vora-grid { display: flex; }
}
`;
        expect(declarationsOf(supports, '[data-vora-client] .vora-grid', '@media (width < 48rem) @supports (display: grid)')).toEqual(['display: grid']);
        expect(declarationsOf(supports, '[data-vora-client] .vora-grid', '@media (width < 48rem)')).toEqual(['display: flex']);
        expect(() => declarationsOf(supports, '[data-vora-client] .vora-grid', '@supports (display: grid)')).toThrow(/inside @supports/);
    });

    it('throws a clear error for a stylesheet it cannot read', () => {
        expect(() => declarationsOf('[data-vora-client] .vora-row { color: var(--vora-text-primary);', '[data-vora-client] .vora-row')).toThrow(/never closes \[data-vora-client\] \.vora-row/);
        expect(() => declarationsOf('[data-vora-client] .vora-row { content: "}; }', '[data-vora-client] .vora-row')).toThrow(/never closes the " string/);
        expect(() => declarationsOf('[data-vora-client] .vora-row { color: red; } }', '[data-vora-client] .vora-row')).toThrow(/closes a block it never opened/);
        expect(() => declarationsOf('/* open [data-vora-client] .vora-row { color: red; }', '[data-vora-client] .vora-row')).toThrow(/never closes the comment/);
    });
});
