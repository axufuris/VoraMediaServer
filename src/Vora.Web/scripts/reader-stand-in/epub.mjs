import { readFileSync } from 'node:fs'
import { inflateRawSync } from 'node:zlib'
import path from 'node:path/posix'

const TYPES = {
    xhtml: 'application/xhtml+xml', html: 'application/xhtml+xml', htm: 'application/xhtml+xml',
    css: 'text/css', jpg: 'image/jpeg', jpeg: 'image/jpeg', png: 'image/png', gif: 'image/gif',
    svg: 'image/svg+xml', otf: 'font/otf', ttf: 'font/ttf', woff: 'font/woff', woff2: 'font/woff2',
    js: 'text/javascript', mp3: 'audio/mpeg', m4a: 'audio/mp4', mp4: 'audio/mp4',
}

export function typeOf(name) {
    return TYPES[name.split('.').pop().toLowerCase()] ?? 'application/octet-stream'
}

export function readZip(file) {
    const data = readFileSync(file)
    let end = data.length - 22
    while (end >= 0 && data.readUInt32LE(end) !== 0x06054b50) end--
    if (end < 0) throw new Error(`${file} is not a zip file`)
    const count = data.readUInt16LE(end + 10)
    let at = data.readUInt32LE(end + 16)
    const entries = new Map()
    for (let i = 0; i < count; i++) {
        const method = data.readUInt16LE(at + 10)
        const packed = data.readUInt32LE(at + 20)
        const nameLength = data.readUInt16LE(at + 28)
        const skip = data.readUInt16LE(at + 30) + data.readUInt16LE(at + 32)
        const local = data.readUInt32LE(at + 42)
        const name = data.toString('utf8', at + 46, at + 46 + nameLength)
        const start = local + 30 + data.readUInt16LE(local + 26) + data.readUInt16LE(local + 28)
        const body = data.subarray(start, start + packed)
        entries.set(name, method === 0 ? body : inflateRawSync(body))
        at += 46 + nameLength + skip
    }
    return entries
}

const tags = (xml, name) => [...xml.matchAll(new RegExp(`<(?:[\\w-]+:)?${name}\\b([^>]*?)(?:/>|>([\\s\\S]*?)</(?:[\\w-]+:)?${name}>)`, 'g'))]
    .map(([, raw, body]) => ({
        body: body?.trim() ?? '',
        ...Object.fromEntries([...raw.matchAll(/([\w:-]+)\s*=\s*"([^"]*)"/g)].map(m => [m[1], m[2]])),
    }))

const address = name => `content/${encodeURI(name)}`

const seconds = (clock = '0') => clock.replace(/s$/, '').split(':').reduce((total, part) => total * 60 + Number(part), 0)

const afterFirst = (text, mark) => text.includes(mark) ? text.slice(text.indexOf(mark) + mark.length) : text
const plain = markup => markup.split('<').map((piece, index) => index ? afterFirst(piece, '>') : piece).join('')
const withoutComments = markup => markup.split('<!--').map((piece, index) => index ? afterFirst(piece, '-->') : piece).join('')
const words = page => plain(afterFirst(page, '</head>')).length

export function openEpub(entries) {
    const text = name => withoutComments(entries.get(name)?.toString('utf8') ?? '')
    const opfName = tags(text('META-INF/container.xml'), 'rootfile')[0]['full-path']
    const root = path.dirname(opfName)
    const opf = text(opfName)
    const items = new Map(tags(opf, 'item').map(i => [i.id, { ...i, name: path.join(root, decodeURIComponent(i.href)) }]))
    const spine = opf.match(/<(?:\w+:)?spine\b([^>]*)>/)[1]
    const metas = tags(opf, 'meta')
    const fixed = metas.some(m => m.property === 'rendition:layout' && m.body === 'pre-paginated')
    const spread = metas.find(m => m.property === 'rendition:spread')?.body
    const direction = spine.match(/page-progression-direction="(\w+)"/)?.[1]

    const readingOrder = tags(opf, 'itemref').map(ref => {
        const item = items.get(ref.idref)
        const page = /page-spread-(left|right|center)/.exec(ref.properties ?? '')?.[1]
        return {
            href: address(item.name),
            type: item['media-type'],
            ...(page ? { properties: { page } } : {}),
            overlay: items.get(item['media-overlay'])?.name,
        }
    })

    const nav = [...items.values()].find(i => /\bnav\b/.test(i.properties ?? ''))
    const navToc = nav ? text(nav.name).match(/<nav[^>]*epub:type="toc"[\s\S]*?<\/nav>/)?.[0] ?? '' : ''
    const toc = tags(navToc, 'a').map(a => ({
        href: `content/${path.join(path.dirname(nav.name), a.href)}`,
        title: plain(a.body).trim(),
    }))

    const manifest = {
        '@context': 'https://readium.org/webpub-manifest/context.jsonld',
        metadata: {
            '@type': 'http://schema.org/Book',
            conformsTo: 'https://readium.org/webpub-manifest/profiles/epub',
            title: tags(opf, 'title')[0]?.body ?? 'Untitled',
            language: tags(opf, 'language').map(l => l.body),
            ...(direction ? { readingProgression: direction } : {}),
            layout: fixed ? 'fixed' : 'reflowable',
            ...(spread ? { presentation: { spread } } : {}),
        },
        links: [
            { rel: 'self', href: 'manifest.json', type: 'application/webpub+json' },
            { href: 'positions.json', type: 'application/vnd.readium.position-list+json' },
        ],
        readingOrder: readingOrder.map(({ overlay: _, ...link }) => link),
        resources: [...items.values()].map(i => ({ href: address(i.name), type: i['media-type'] })),
        toc,
    }

    const lengths = readingOrder.map(link => Math.max(1, words(text(decodeURI(link.href).slice('content/'.length)))))
    const total = lengths.reduce((a, b) => a + b, 0)
    const positions = []
    let before = 0
    readingOrder.forEach((link, index) => {
        const pages = fixed ? 1 : Math.ceil(lengths[index] / 1024)
        for (let page = 0; page < pages; page++) positions.push({
            href: link.href,
            type: link.type,
            locations: {
                progression: page / pages,
                totalProgression: (before + lengths[index] * page / pages) / total,
                position: positions.length + 1,
            },
        })
        before += lengths[index]
    })

    const narration = []
    for (const link of readingOrder.filter(l => l.overlay))
        for (const par of tags(text(link.overlay), 'par')) {
            const [name, fragment] = path.join(path.dirname(link.overlay), tags(par.body, 'text')[0].src).split('#')
            const clip = tags(par.body, 'audio')[0]
            const href = address(name)
            const audio = address(path.join(path.dirname(link.overlay), clip?.src ?? ''))
            if (narration.at(-1)?.href !== href || narration.at(-1)?.audio !== audio) narration.push({ href, audio, items: [] })
            narration.at(-1).items.push({ fragment, begin: seconds(clip?.clipBegin), end: seconds(clip?.clipEnd) })
        }

    return { manifest, positions: { total: positions.length, positions }, narration, entries }
}

export function hostileBook() {
    const page = (title, body, head = '') => Buffer.from(`<?xml version="1.0" encoding="utf-8"?>
<html xmlns="http://www.w3.org/1999/xhtml" xmlns:xlink="http://www.w3.org/1999/xlink"><head><title>${title}</title>${head}</head><body>${body}</body></html>`)
    const hit = how => `parent.postMessage({ hostile: '${how}' }, '*')`
    return new Map([
        ['mimetype', Buffer.from('application/epub+zip')],
        ['META-INF/container.xml', Buffer.from('<container><rootfiles><rootfile full-path="book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>')],
        ['book.opf', Buffer.from(`<package><metadata><dc:title>Hostile sample</dc:title><dc:language>en</dc:language></metadata>
<manifest><item id="a" href="a.xhtml" media-type="application/xhtml+xml"/><item id="s" href="s.js" media-type="text/javascript"/></manifest>
<spine><itemref idref="a"/></spine></package>`)],
        ['s.js', Buffer.from(hit('script file'))],
        ['a.xhtml', page('Hostile', `<h1>Hostile sample</h1>
<p onclick="${hit('click handler')}">A page that tries to run its own code.</p>
<img src="missing.png" alt="" onerror="${hit('error handler')}"/>
<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10" onload="${hit('svg load')}"><script>${hit('svg script')}</script></svg>
<img src="/leak/image" alt=""/>
<iframe src="javascript:parent.parent.postMessage({hostile:'iframe'},'*')"></iframe>
<p style="background: url(/leak/style)">The end.</p>`,
        `<script>${hit('inline script')}</script><script src="s.js"></script><meta http-equiv="refresh" content="1;url=/leak/refresh"/>`)],
    ])
}
