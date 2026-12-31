const NAMES: Record<string, string> = { movie: 'Movies', tvshow: 'Shows' };
const FIRST = ['movie', 'tvshow'];

export const sameRequestType = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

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

/** Each type once, movies and shows first and the rest by name. */
export function orderRequestTypes(types: string[]): string[] {
    const rank = (type: string) => {
        const index = FIRST.indexOf(type.toLowerCase());
        return index < 0 ? FIRST.length : index;
    };
    return types
        .filter((type, i) => types.findIndex(other => sameRequestType(other, type)) === i)
        .sort((a, b) => rank(a) - rank(b) || requestTypeLabel(a).localeCompare(requestTypeLabel(b)));
}
