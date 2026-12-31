import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { BUILT_IN_CLIENT_TEMPLATES } from './builtInClientTemplates';
import { BUILT_IN_ADMIN_THEMES } from './builtInAdminThemes';

describe('the server\'s copies of the built-in templates', () => {
    it.each(BUILT_IN_CLIENT_TEMPLATES)('$id has the same values', ({ id, tokens, backgrounds, style }) => {
        const copy = JSON.parse(readFileSync(resolve(process.cwd(), '..', 'Vora.Application', 'Templates', 'BuiltIn', id, 'manifest.json'), 'utf-8'));
        const pictures = Object.entries(backgrounds ?? {}).filter(([, slot]) => slot);

        expect(copy.tokens).toEqual(tokens);
        expect(copy.style).toEqual(style);
        // The server's picture is a drawing of the web's, which only a browser can show.
        expect(copy.backgrounds ?? {}).toEqual(Object.fromEntries(pictures.map(([name, slot]) => [name, { ...slot, image: `picture-${id}.jpg` }])));
    });
});

describe('the server\'s copies of the built-in admin themes', () => {
    it.each(BUILT_IN_ADMIN_THEMES)('$id has the same values', ({ id, tokens, backgrounds, style }) => {
        const copy = JSON.parse(readFileSync(resolve(process.cwd(), '..', 'Vora.Application', 'Themes', 'BuiltIn', id, 'manifest.json'), 'utf-8'));

        expect(copy).toEqual({ tokens, style });
        expect(backgrounds).toBeUndefined();
    });
});
