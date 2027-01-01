const NAMES: Record<string, string> = { movie: 'Movies', tvshow: 'Shows', book: 'Books', ebook: 'E-books', audiobook: 'Audiobooks', comic: 'Comics' };
const FIRST = ['movie', 'tvshow', 'book', 'ebook', 'audiobook', 'comic'];
const BOOK_FORMATS = ['EBook', 'Audiobook'];

export const sameRequestType = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

export const isReadingType = (type: string) => ['ebook', 'audiobook', 'comic'].includes(type.toLowerCase());

/** What can be asked of a server: one set up for books takes both of their formats. */
export const requestTypesOf = (serverType: string) => sameRequestType(serverType, 'Book') ? BOOK_FORMATS : [serverType];

/** The server a request goes to, one set up for just that type before one that takes every book. */
export function serverForRequest<T extends { mediaType: string; isDefault: boolean; isEnabled: boolean }>(servers: T[], type: string): T | undefined {
    const usable = servers.filter(s => s.isDefault && s.isEnabled);
    return usable.find(s => sameRequestType(s.mediaType, type)) ?? usable.find(s => requestTypesOf(s.mediaType).some(t => sameRequestType(t, type)));
}

/** The tab name of a requestable type. A type with no name of its own gets its plural: `ComicBook` is "Comic books". */
export function requestTypeLabel(type: string): string {
    const known = NAMES[type.toLowerCase()];
    if (known) return known;
    const words = type.replace(/([a-z0-9])([A-Z])/g, '$1 $2').toLowerCase().trim();
    if (!words) return 'Other';
    const name = words.charAt(0).toUpperCase() + words.slice(1);
    return name.endsWith('s') ? name : `${name}s`;
}

export const requestTypesLabel = (types: string[]) => types.map(requestTypeLabel).join(', ');

/** Each type once, the ones Vora knows first and the rest by name. */
export function orderRequestTypes(types: string[]): string[] {
    const rank = (type: string) => {
        const index = FIRST.indexOf(type.toLowerCase());
        return index < 0 ? FIRST.length : index;
    };
    return types
        .filter((type, i) => types.findIndex(other => sameRequestType(other, type)) === i)
        .sort((a, b) => rank(a) - rank(b) || requestTypeLabel(a).localeCompare(requestTypeLabel(b)));
}
