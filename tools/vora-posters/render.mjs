import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { withBrowser } from './browser.mjs';
import { CATEGORIES, POSTERS } from './posters.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const outputRoot = resolve(here, '../../src/Vora.Application/Assets/Posters');
const width = 1000;
const height = 1500;

const args = process.argv.slice(2);
let sheetPath = null;
const wanted = [];
for (let index = 0; index < args.length; index++) {
    if (args[index] === '--sheet') {
        sheetPath = resolve(args[++index] ?? 'posters-sheet.jpg');
    } else {
        wanted.push(args[index]);
    }
}

function versionOf(bytes) {
    return createHash('sha256').update(bytes).digest('hex').slice(0, 12);
}

function writeManifest() {
    const missing = POSTERS.filter(poster => !existsSync(join(outputRoot, poster.category, `${poster.id}.jpg`)));
    if (missing.length > 0) {
        console.log(`posters.json not written: ${missing.length} poster(s) not drawn yet (${missing.map(poster => poster.id).join(', ')}).`);
        return;
    }
    const posters = POSTERS.map(poster => {
        const file = `${poster.category}/${poster.id}.jpg`;
        const path = join(outputRoot, file);
        return {
            id: poster.id,
            category: poster.category,
            title: poster.title,
            aliases: poster.aliases,
            file,
            version: versionOf(readFileSync(path)),
        };
    });
    const manifest = { categories: CATEGORIES.map(({ id, name }) => ({ id, name })), posters };
    writeFileSync(join(outputRoot, 'posters.json'), JSON.stringify(manifest, null, 2) + '\n');
}

await withBrowser({ '/posters/': outputRoot + sep, '/': here + sep }, async ({ base, openPage, capture }) => {
    if (sheetPath) {
        const ids = wanted.length > 0 ? wanted : POSTERS.map(poster => poster.id);
        const columns = Math.min(8, ids.length);
        const rows = Math.ceil(ids.length / columns);
        const tileWidth = 250;
        const sheetWidth = columns * tileWidth + (columns + 1) * 16;
        const sheetHeight = rows * tileWidth * 1.5 + (rows + 1) * 16;
        const send = await openPage(sheetWidth, sheetHeight);
        const bytes = await capture(send, `${base}/sheet.html?ids=${ids.join(',')}&columns=${columns}`, sheetWidth, sheetHeight);
        writeFileSync(sheetPath, bytes);
        console.log(`Wrote ${sheetPath}`);
    } else {
        const unknown = wanted.filter(id => !POSTERS.some(poster => poster.id === id));
        if (unknown.length > 0) throw new Error(`Unknown posters: ${unknown.join(', ')}`);

        const send = await openPage(width, height);
        const chosen = wanted.length > 0 ? POSTERS.filter(poster => wanted.includes(poster.id)) : POSTERS;
        for (const poster of chosen) {
            const bytes = await capture(send, `${base}/poster.html?id=${poster.id}`, width, height);
            const file = join(outputRoot, poster.category, `${poster.id}.jpg`);
            mkdirSync(dirname(file), { recursive: true });
            writeFileSync(file, bytes);
            console.log(`${poster.category}/${poster.id}.jpg  ${Math.round(bytes.length / 1024)} KB`);
        }
        writeManifest();
    }
});
