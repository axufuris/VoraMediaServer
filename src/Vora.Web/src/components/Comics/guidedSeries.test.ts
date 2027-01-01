import { beforeEach, expect, it } from 'vitest';
import { GUIDED_KEY, isGuided, rememberGuided } from './guidedSeries';

beforeEach(() => localStorage.clear());

it('remembers Guided View for each series', () => {
    rememberGuided('a', true);
    rememberGuided('b', true);
    rememberGuided('a', false);
    expect(isGuided('a')).toBe(false);
    expect(isGuided('b')).toBe(true);
});

it('starts again from a broken note', () => {
    for (const broken of ['{', 'null', '3']) {
        localStorage.setItem(GUIDED_KEY, broken);
        expect(isGuided('a')).toBe(false);
    }
});
