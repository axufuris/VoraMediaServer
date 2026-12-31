import { describe, expect, it } from 'vitest';
import type { AccessTemplateVM } from '../../../api/Users/accessTemplateService';
import { NEW_ACCOUNT_GRANT, defaultTemplate, newAccountsLine, templateRequest } from './accessTemplates';

const template = (id: string, isDefault: boolean): AccessTemplateVM => ({
    ...NEW_ACCOUNT_GRANT,
    id,
    name: id,
    description: null,
    isDefault,
    createdAt: '2026-12-17T00:00:00Z',
    updatedAt: '2026-12-17T00:00:00Z',
    accountCount: 0,
});

describe('access templates', () => {
    it('trims the name and saves an empty description as none', () => {
        const request = templateRequest('  Kids ', '   ', false, NEW_ACCOUNT_GRANT);

        expect(request.name).toBe('Kids');
        expect(request.description).toBeNull();
        expect(request.hasAllLibraryAccess).toBe(true);
    });

    it('copies the lists, so editing the request leaves the template alone', () => {
        const source = { ...NEW_ACCOUNT_GRANT, hasAllLibraryAccess: false, allowedLibraryIds: ['a'] };
        const request = templateRequest('Kids', 'For the kids', false, source);

        request.allowedLibraryIds.push('b');

        expect(source.allowedLibraryIds).toEqual(['a']);
        expect(request.description).toBe('For the kids');
    });

    it('says what new accounts get, by the default template or without one', () => {
        expect(newAccountsLine([template('Family', true), template('Kids', false)])).toBe('New accounts get the Family template.');
        expect(newAccountsLine([template('Kids', false)])).toBe('New accounts get every library, Discover, the release calendar and subtitle downloads. Everything else is off until you change their access.');
        expect(defaultTemplate([])).toBeNull();
    });
});
