import { afterEach, describe, expect, it, vi } from 'vitest';
import { defaultApiBaseUrl } from './apiBase';

describe('defaultApiBaseUrl', () => {
    afterEach(() => {
        vi.unstubAllGlobals();
        vi.unstubAllEnvs();
    });

    it.each(['http://localhost:8080', 'http://127.0.0.1:18096', 'https://vora.example.com'])('asks the server the page came from at %s', origin => {
        vi.stubGlobal('location', { origin });

        expect(defaultApiBaseUrl()).toBe(`${origin}/api`);
    });

    it('asks the configured address first', () => {
        vi.stubEnv('VITE_API_BASE_URL', 'http://api.example.com/api');

        expect(defaultApiBaseUrl()).toBe('http://api.example.com/api');
    });
});
