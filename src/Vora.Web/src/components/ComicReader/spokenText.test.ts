import { expect, it } from 'vitest';
import { languageOf, spokenText } from './spokenText';

it.each([
    ['WHO GOES THERE?! I SAW HIM -- OR DID I?', 'Who goes there?! I saw him, or did I?'],
    ['“STAY BACK.” “NO!”', '“Stay back.” “No!”'],
    ['Already written normally, NASA said.', 'Already written normally, NASA said.'],
    ['WELL...', 'Well…'],
    ['<STAY BACK!> <I WILL.>', '<Stay back!> <I will.>'],
    ['*** !!', ''],
    ['こんにちは', 'こんにちは'],
])('reads %s as %s', (written, spoken) => expect(spokenText(written)).toBe(spoken));

it('tells Japanese, Korean and Chinese apart', () => {
    expect(['港へ行く', '안녕', '你好', 'Hello'].map(languageOf)).toEqual(['ja', 'ko', 'zh', undefined]);
});
