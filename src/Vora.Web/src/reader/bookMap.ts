import { fragmentOf, withoutFragment, type ReadingBook, type ReadingLink, type ReadingLocator, type SpokenPart } from './readingTypes';

export interface ContentsEntry {
    title: string;
    href: string;
    depth: number;
    chapter: number;
    at?: number;
    start: number;
}

export function contentsOf(book: ReadingBook): ContentsEntry[] {
    const chapterOf = (href: string) => book.manifest.readingOrder.findIndex(link => link.href === withoutFragment(href));
    const entries: ContentsEntry[] = [];
    const add = (links: ReadingLink[], depth: number): void => {
        for (const link of links) {
            const chapter = chapterOf(link.href);
            if (chapter >= 0 && link.title) {
                const isFirst = !entries.some(entry => entry.chapter === chapter);
                const at = link.properties?.progression ?? (isFirst || !fragmentOf(link.href) ? 0 : undefined);
                entries.push({ title: link.title, href: link.href, depth, chapter, at, start: withPosition(book, { href: link.href, type: '', locations: { progression: at ?? 0 } }).locations.totalProgression ?? 0 });
            }
            add(link.children ?? [], depth + 1);
        }
    };
    add(book.manifest.toc ?? [], 0);
    return entries;
}

export function currentEntry(contents: ContentsEntry[], chapter: number, hasReached: (entry: ContentsEntry) => boolean): ContentsEntry | undefined {
    let current: ContentsEntry | undefined;
    for (const entry of contents) {
        if (entry.chapter > chapter || (current && entry.chapter < current.chapter)) continue;
        if (entry.chapter < chapter || hasReached(entry)) current = entry;
    }
    return current;
}

export function withPosition(book: ReadingBook, locator: ReadingLocator): ReadingLocator {
    const progression = locator.locations.progression ?? 0;
    const inChapter = book.positions.filter(p => p.href === withoutFragment(locator.href));
    if (!inChapter.length) return locator;
    let at = inChapter[0];
    for (const position of inChapter) if ((position.locations.progression ?? 0) <= progression + 0.0005) at = position;
    const from = inChapter[0].locations.totalProgression ?? 0;
    const after = book.positions[book.positions.indexOf(inChapter[inChapter.length - 1]) + 1];
    const to = after?.locations.totalProgression ?? 1;
    return {
        ...locator,
        locations: {
            ...locator.locations,
            progression,
            position: at.locations.position,
            totalProgression: Math.min(1, from + (to - from) * progression),
        },
    };
}

export function placeAtProgress(book: ReadingBook, progress: number): ReadingLocator | undefined {
    let at: ReadingLocator | undefined = book.positions[0];
    for (const position of book.positions) if ((position.locations.totalProgression ?? 0) <= progress) at = position;
    return at;
}

export function pagesLeftInChapter(book: ReadingBook, contents: ContentsEntry[], locator: ReadingLocator, current: ContentsEntry | undefined): number {
    if (!current) return 0;
    const following = contents.slice(contents.indexOf(current) + 1).find(entry => entry.depth <= current.depth);
    const end = following?.start ?? 1;
    const page = locator.locations.position ?? 0;
    return book.positions.filter(p => (p.locations.position ?? 0) > page && (p.locations.totalProgression ?? 0) < end - 0.000001).length;
}

export function spokenAt(spoken: SpokenPart[], seconds: number): number {
    let low = 0;
    let high = spoken.length - 1;
    let found = -1;
    while (low <= high) {
        const middle = (low + high) >> 1;
        if (spoken[middle].begin <= seconds) {
            found = middle;
            low = middle + 1;
        } else high = middle - 1;
    }
    return found;
}
