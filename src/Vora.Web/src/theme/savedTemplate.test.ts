import { beforeEach, describe, expect, it } from 'vitest';
import { readSavedTemplate, saveTemplate } from './savedTemplate';
import type { PartialThemeManifest } from './types';

const manifest: PartialThemeManifest = { id: 'beach', name: 'Beach', version: '1', tokens: { colors: { accent500: '#fff' } } };

describe('savedTemplate', () => {
    beforeEach(() => localStorage.clear());

    it('keeps one template for each server', () => {
        saveTemplate('http://one/api', { id: 'beach', revision: 'a', manifest });
        saveTemplate('http://two/api', { id: 'beach', revision: 'b', manifest });
        expect(readSavedTemplate('http://one/api', 'beach')?.revision).toBe('a');
        expect(readSavedTemplate('http://two/api', 'beach')?.revision).toBe('b');
        expect(readSavedTemplate('http://one/api', 'snow')).toBeNull();
        expect(readSavedTemplate('http://three/api', 'beach')).toBeNull();
    });

    it('treats a damaged copy as none', () => {
        localStorage.setItem('vora_client_template_copies', '{"http://one/api":{"id":"beach","revision":"a"}}');
        expect(readSavedTemplate('http://one/api', 'beach')).toBeNull();
        localStorage.setItem('vora_client_template_copies', 'nonsense');
        expect(readSavedTemplate('http://one/api', 'beach')).toBeNull();
    });
});
