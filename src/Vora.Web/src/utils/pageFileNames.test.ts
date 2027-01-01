import type { UserConfig } from 'vite';
import { expect, it } from 'vitest';
import config from '../../vite.config';

// The start of the address rule in Nginx Proxy Manager's "Cache Assets".
const KEPT_BY_THE_PROXY = /^.*\.(css|js|jpe?g|gif|png|webp|woff|woff2|eot|ttf|svg|ico|css\.map|js\.map)$/i;

it('gives page files names a caching proxy does not hold on to', () => {
    const output = (config as UserConfig).build?.rolldownOptions?.output;
    if (!output || Array.isArray(output)) throw new Error('One output was expected');

    for (const name of [output.entryFileNames, output.chunkFileNames]) {
        expect(name).toBe('assets/[name]-[hash].mjs');
        expect(KEPT_BY_THE_PROXY.test('/assets/HomePage-3f9a1c.mjs')).toBe(false);
    }
});
