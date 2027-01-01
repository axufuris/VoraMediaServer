const REMOVED = 'script, iframe, frame, object, embed, form, base, meta[http-equiv]';
const ADDRESSES = ['href', 'src', 'xlink:href', 'action', 'formaction'];

export function cleanChapter(chapter: Document): Document {
    chapter.querySelectorAll(REMOVED).forEach(node => node.remove());
    chapter.querySelectorAll('*').forEach(node => {
        for (const { name, value } of Array.from(node.attributes)) {
            const isAddress = ADDRESSES.includes(name.toLowerCase());
            const address = Array.from(value).filter(character => character > ' ').join('');
            if (/^on/i.test(name) || (isAddress && /^(javascript|vbscript):/i.test(address))) node.removeAttribute(name);
        }
    });
    return chapter;
}

export function parseChapter(text: string): Document {
    const strict = new DOMParser().parseFromString(text, 'application/xhtml+xml');
    return strict.querySelector('parsererror') || !strict.body ? new DOMParser().parseFromString(text, 'text/html') : strict;
}
