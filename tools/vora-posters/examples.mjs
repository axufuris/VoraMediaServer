import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { EXAMPLES } from './art/examples.mjs';
import { withBrowser } from './browser.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const outputRoot = resolve(here, '../../src/Vora.Web/public/Overlays/Examples');

await withBrowser({ '/': here + sep }, async ({ base, openPage, capture }) => {
    mkdirSync(outputRoot, { recursive: true });
    for (const { id, width, height } of EXAMPLES) {
        const send = await openPage(width, height);
        const bytes = await capture(send, `${base}/example.html?id=${id}`, width, height);
        writeFileSync(join(outputRoot, `${id}.jpg`), bytes);
        console.log(`${id}.jpg  ${Math.round(bytes.length / 1024)} KB`);
    }
});
