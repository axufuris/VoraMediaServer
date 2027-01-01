import { readdirSync, readFileSync } from 'node:fs';
import { defineConfig, type Plugin } from 'vite';

const classicScript: Plugin = {
    name: 'classic-script',
    transformIndexHtml: {
        order: 'post',
        handler: html => html
            .replace(/<script type="module" crossorigin src="[^"]+"><\/script>/, '')
            .replace('</body>', '<script src="reader.js"></script>\n</body>'),
    },
};

const licences: Plugin = {
    name: 'licences',
    generateBundle() {
        for (const name of readdirSync('public/licenses'))
            this.emitFile({ type: 'asset', fileName: `licenses/${name}`, source: readFileSync(`public/licenses/${name}`) });
    },
};

// Each rewrite fixes one Readium line that older Android WebViews get wrong: 83 and older report the
// screen's scale as the page's zoom and take "revert" for the name of a font, and nothing before 88
// accepts a selector list inside :not().
const REWRITES: [RegExp, string][] = [
    [/(\.documentElement\)\.zoom\),\w+=parseFloat\([^;]{20,120}\.zoom\);return\(\w+\|\|1\))/g, '$1/(parseFloat(getComputedStyle(document.documentElement).zoom)||1)'],
    [/font-family:\s*revert/g, 'font-family:inherit'],
    [/this\.wnd\.innerWidth\/3\*\((\w+)>0\?2:1\)/g, '($1>0?this.wnd.innerWidth-Math.min(this.wnd.innerWidth/3,100):Math.min(this.wnd.innerWidth/3,100))'],
    [/body\[onload\]:not\(body\[onload=(''|"")\]\)/g, "body[onload]:not([onload=''])"],
];

function oldWebViews(): Plugin {
    const used = new Set<number>();
    return {
        name: 'old-web-views',
        enforce: 'pre',
        transform: code => {
            const changed = REWRITES.reduce((text, [from, to], index) => {
                const next = text.replace(from, to);
                if (next !== text) used.add(index);
                return next;
            }, code);
            return changed === code ? null : { code: changed, map: null };
        },
        buildEnd(error) {
            if (!error && used.size !== REWRITES.length)
                throw new Error('Readium changed a line that vite.reader.config.ts fixes. Check the reader on an old Android WebView and on a tablet before updating.');
        },
    };
}

export default defineConfig({
    base: './',
    publicDir: false,
    plugins: [oldWebViews(), classicScript, licences],
    build: {
        outDir: 'dist-reader',
        target: 'chrome58',
        cssTarget: ['chrome58', 'safari15'],
        modulePreload: false,
        assetsInlineLimit: 0,
        chunkSizeWarningLimit: 800,
        rolldownOptions: {
            input: 'reader.html',
            output: { format: 'iife', entryFileNames: 'reader.js', assetFileNames: 'assets/[name][extname]' },
        },
    },
});
