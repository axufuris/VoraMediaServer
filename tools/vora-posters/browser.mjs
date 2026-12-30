import { createServer } from 'node:http';
import { spawn } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { extname, join, resolve } from 'node:path';

const jpegQuality = 88;

const contentTypes = {
    '.html': 'text/html; charset=utf-8',
    '.mjs': 'text/javascript; charset=utf-8',
    '.css': 'text/css; charset=utf-8',
    '.jpg': 'image/jpeg',
};

function browserPath() {
    const candidates = [
        process.env.VORA_POSTER_BROWSER,
        'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
        'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
        'C:/Program Files/Google/Chrome/Application/chrome.exe',
        '/usr/bin/microsoft-edge',
        '/usr/bin/google-chrome',
        '/usr/bin/chromium',
        '/usr/bin/chromium-browser',
        '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
        '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge',
    ];
    const found = candidates.find(candidate => candidate && existsSync(candidate));
    if (!found) throw new Error('No Edge or Chrome found. Set VORA_POSTER_BROWSER to a Chromium browser.');
    return found;
}

function serveFolders(roots) {
    const server = createServer((request, response) => {
        const path = decodeURIComponent(new URL(request.url ?? '/', 'http://localhost').pathname);
        const prefix = Object.keys(roots).find(root => path.startsWith(root));
        const root = prefix ? roots[prefix] : null;
        const file = root ? resolve(root, '.' + path.slice(prefix.length - 1)) : null;
        if (!file || !file.startsWith(root) || !existsSync(file)) {
            response.writeHead(404).end();
            return;
        }
        response.writeHead(200, { 'Content-Type': contentTypes[extname(file)] ?? 'application/octet-stream', 'Cache-Control': 'no-store' });
        response.end(readFileSync(file));
    });
    return new Promise(done => server.listen(0, '127.0.0.1', () => done(server)));
}

async function launchBrowser() {
    const profile = mkdtempSync(join(tmpdir(), 'vora-posters-'));
    const browser = spawn(browserPath(), [
        '--headless=new',
        '--remote-debugging-port=0',
        `--user-data-dir=${profile}`,
        '--hide-scrollbars',
        '--force-device-scale-factor=1',
        '--no-first-run',
        '--no-default-browser-check',
        'about:blank',
    ], { stdio: ['ignore', 'ignore', 'pipe'] });

    const endpoint = await new Promise((done, fail) => {
        let output = '';
        browser.stderr.on('data', chunk => {
            output += chunk.toString();
            const match = output.match(/DevTools listening on (ws:\/\/\S+)/);
            if (match) done(match[1]);
        });
        browser.on('exit', code => fail(new Error(`The browser exited (${code}) before it was ready.`)));
    });

    return { browser, endpoint, profile };
}

function connect(endpoint) {
    const socket = new WebSocket(endpoint);
    const pending = new Map();
    let nextId = 1;

    socket.addEventListener('message', event => {
        const message = JSON.parse(event.data);
        const waiter = pending.get(message.id);
        if (!waiter) return;
        pending.delete(message.id);
        if (message.error) waiter.fail(new Error(message.error.message));
        else waiter.done(message.result);
    });

    const send = (method, params = {}, sessionId) => new Promise((done, fail) => {
        const id = nextId++;
        pending.set(id, { done, fail });
        socket.send(JSON.stringify({ id, method, params, sessionId }));
    });

    return new Promise(done => socket.addEventListener('open', () => done({ send, close: () => socket.close() })));
}

async function openPage(cdp, pageWidth, pageHeight) {
    const { targetId } = await cdp.send('Target.createTarget', { url: 'about:blank' });
    const { sessionId } = await cdp.send('Target.attachToTarget', { targetId, flatten: true });
    const send = (method, params) => cdp.send(method, params, sessionId);
    await send('Page.enable');
    await send('Emulation.setDeviceMetricsOverride', { width: pageWidth, height: pageHeight, deviceScaleFactor: 1, mobile: false });
    return send;
}

async function capture(send, url, clipWidth, clipHeight) {
    await send('Page.navigate', { url });
    const started = Date.now();
    for (;;) {
        const { result } = await send('Runtime.evaluate', { expression: 'window.__posterState ?? null', returnByValue: true });
        if (result.value === 'ready') break;
        if (typeof result.value === 'string' && result.value.startsWith('error')) throw new Error(`${url}: ${result.value}`);
        if (Date.now() - started > 30000) throw new Error(`${url} did not finish drawing.`);
        await new Promise(done => setTimeout(done, 50));
    }
    const { data } = await send('Page.captureScreenshot', {
        format: 'jpeg',
        quality: jpegQuality,
        clip: { x: 0, y: 0, width: clipWidth, height: clipHeight, scale: 1 },
    });
    return Buffer.from(data, 'base64');
}

export async function withBrowser(roots, work) {
    const server = await serveFolders(roots);
    const { browser, endpoint, profile } = await launchBrowser();
    try {
        const cdp = await connect(endpoint);
        await work({
            base: `http://127.0.0.1:${server.address().port}`,
            openPage: (pageWidth, pageHeight) => openPage(cdp, pageWidth, pageHeight),
            capture,
        });
        cdp.close();
    } finally {
        browser.kill();
        server.close();
        await new Promise(done => setTimeout(done, 300));
        rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
    }
}
