import { readdirSync } from 'node:fs'
import { join, relative, sep } from 'node:path'
import { defineConfig, type Plugin } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

function vendorChunk(id: string): string {
    if (id.includes('react-rnd')) return 'vendor-react-rnd';
    if (id.includes('react-router')) return 'vendor-react';
    if (id.match(/[\\/]node_modules[\\/](react|react-dom|scheduler)[\\/]/)) return 'vendor-react';
    if (id.includes('@microsoft/signalr')) return 'vendor-signalr';
    if (id.includes('hls.js')) return 'vendor-hls';
    if (id.includes('axios')) return 'vendor-axios';
    if (id.includes('@readium')) return 'vendor-readium';
    return 'vendor';
}

const PUBLIC_FILES_KEPT = /^(favicon\.|icons|licenses|vora-)/;

// What the desktop app has to keep to open the web app without the server.
function offlineFiles(): Plugin {
    let publicDir = '';
    return {
        name: 'vora-offline-files',
        apply: 'build',
        configResolved: config => { publicDir = config.publicDir; },
        generateBundle(_options, bundle) {
            const kept = publicDir ? readdirSync(publicDir, { recursive: true, withFileTypes: true })
                .filter(entry => entry.isFile())
                .map(entry => relative(publicDir, join(entry.parentPath, entry.name)).split(sep).join('/'))
                .filter(name => PUBLIC_FILES_KEPT.test(name)) : [];
            const built = Object.keys(bundle).filter(name => !name.endsWith('.html') && !name.endsWith('.map'));
            this.emitFile({ type: 'asset', fileName: 'offline-files.json', source: JSON.stringify([...built, ...kept].sort().map(name => `/${name}`)) });
        },
    };
}

// https://vitejs.dev/config/
export default defineConfig({
    plugins: [
        react(),
        tailwindcss(),
        offlineFiles(),
    ],
    server: {
        port: 5173, // Locks the UI to port 5173 so your .NET CORS policy doesn't break
        strictPort: true,
        proxy: {
            // Intercepts any API calls and forwards them to the Docker container
            '/api': {
                target: 'http://localhost:8080',
                changeOrigin: true,
                secure: false // Ignores SSL certificate errors during local development
            },
            // NEW: Intercepts SignalR traffic and forwards the WebSockets to Docker!
            '/hubs': {
                target: 'http://localhost:8080',
                changeOrigin: true,
                secure: false,
                ws: true // CRITICAL: Tells Vite to keep the WebSocket connection alive!
            }
        }
    },
    build: {
        // vendor-hls is intentionally ~500 KB but is loaded lazily (only when
        // playback starts), so a slight bump keeps the warning meaningful for
        // anything *unexpectedly* large in the future. The start-up file is ~640 KB,
        // the same code that used to arrive as some 20 files.
        chunkSizeWarningLimit: 700,
        rolldownOptions: {
            output: {
                // Not .js: Nginx Proxy Manager's "Cache Assets" keeps whatever it got for
                // a .js address for 30 minutes, a 502 while the server restarts included,
                // and the page that needs the file stays broken that long.
                entryFileNames: 'assets/[name]-[hash].mjs',
                chunkFileNames: 'assets/[name]-[hash].mjs',
                codeSplitting: {
                    groups: [
                        // Vendor splits: stable third-party libraries get their own chunks
                        // so they cache across releases. Any node_modules import not
                        // matched explicitly falls through to the catch-all 'vendor'
                        // chunk, so new deps don't need a code change to be cached cleanly.
                        { name: vendorChunk, test: /node_modules/, priority: 2 },
                        // Everything the first page needs ships as one file. Split by
                        // which pages share it, it was 20 more to fetch before anything
                        // showed.
                        { name: 'app', tags: ['$initial'], priority: 1 },
                    ],
                },
            }
        }
    }
})