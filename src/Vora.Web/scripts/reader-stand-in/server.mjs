import { createServer } from 'node:http'
import { existsSync, readFileSync, readdirSync } from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { hostileBook, openEpub, readZip, typeOf } from './epub.mjs'

const built = path.join(path.dirname(fileURLToPath(import.meta.url)), '../../dist-reader')
const booksFolder = process.env.BOOKS
const port = Number(process.env.PORT ?? 18190)
const books = new Map([['hostile', openEpub(hostileBook())]])
if (booksFolder)
    for (const file of readdirSync(booksFolder).filter(name => name.endsWith('.epub')))
        books.set(file.replace('.epub', ''), openEpub(readZip(path.join(booksFolder, file))))

const asked = []
const saved = []

createServer((request, response) => {
    const url = new URL(request.url, 'http://localhost')
    const send = (status, type, body) => {
        response.writeHead(status, { 'content-type': type, 'cache-control': 'no-store', 'access-control-allow-origin': '*' })
        response.end(body)
    }
    const json = value => send(200, 'application/json', JSON.stringify(value))
    const missing = () => send(404, 'text/plain', 'Not found')

    if (url.pathname.startsWith('/leak/')) {
        asked.push(url.pathname)
        return send(204, 'text/plain', '')
    }
    if (url.pathname === '/leaks') return json(asked.splice(0))
    if (url.pathname === '/books') return json([...books].map(([id, book]) => ({ id, title: book.manifest.metadata.title, narrated: book.narration.length > 0 })))

    const [, , , id, token, ...rest] = url.pathname.split('/')
    if (url.pathname === `/api/books/${id}/read-url` && books.has(id))
        return json({ baseUrl: `/api/books/read/${id}/`, expiresAt: new Date(Date.now() + 86400000) })
    if (url.pathname === `/api/books/${id}/progress` && request.method === 'POST') {
        let body = ''
        request.on('data', piece => { body += piece })
        return request.on('end', () => {
            saved.push({ id, ...JSON.parse(body) })
            json({ bookId: id })
        })
    }
    if (url.pathname === '/saved') return json(saved)
    if (url.pathname.startsWith('/api/books/read/') && books.has(token)) {
        const book = books.get(token)
        const name = decodeURIComponent(rest.join('/'))
        if (name === 'manifest.json') return json(book.manifest)
        if (name === 'positions.json') return json(book.positions)
        if (name === 'narration.json') return book.narration.length ? json(book.narration) : missing()
        const body = name.startsWith('content/') && book.entries.get(name.slice('content/'.length))
        return body ? send(200, typeOf(name), body) : missing()
    }

    const file = path.join(built, path.normalize(url.pathname.slice(1) || 'reader.html'))
    if (!file.startsWith(built) || !existsSync(file)) return missing()
    send(200, file.endsWith('.html') ? 'text/html; charset=utf-8' : typeOf(file), readFileSync(file))
}).listen(port, '0.0.0.0', () => console.log(`http://localhost:${port}/ with ${[...books.keys()].join(', ')}`))
