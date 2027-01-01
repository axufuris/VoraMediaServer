import { bookService } from '../../../api/Books/bookService';
import type { NamedKind } from '../../../api/Books/readingEditService';
import { comicService } from '../../../api/Comics/comicService';
import { libraryService } from '../../../api/Media/libraryService';
import { issueCount, seriesFacts } from '../../../utils/comicLabels';
import { bookCount } from '../../../utils/bookProgress';
import type { CatalogMatchOption } from '../CatalogOptionList';

export interface NamedTarget {
    kind: NamedKind;
    id: string;
    name: string;
    libraryId?: string;
}

const inLibraries = async (types: string[], load: (library: { id: string; type: string }) => Promise<CatalogMatchOption[]>, serverId?: string): Promise<CatalogMatchOption[]> => {
    const libraries = (await libraryService.getLibraries(serverId)).filter(library => types.includes(library.type));
    const found = new Map((await Promise.all(libraries.map(load))).flat().map(option => [option.key, option]));
    return [...found.values()].sort((one, other) => one.title.localeCompare(other.title));
};

export async function mergeCandidates({ kind, id, libraryId }: NamedTarget, serverId?: string): Promise<CatalogMatchOption[]> {
    const load = (): Promise<CatalogMatchOption[]> => {
        if (kind === 'comicSeries') {
            return comicService.getAllSeries({ libraryId, sort: 'Title' }, serverId)
                .then(found => found.map(series => ({ key: series.id, title: series.title, lines: [seriesFacts(series)], coverUrl: series.coverUrl })));
        }
        if (kind === 'bookSeries') {
            return inLibraries(['EBook', 'Audiobook'], async library => (await bookService.getSeries(library.id, serverId))
                .map(series => ({ key: series.id, title: series.name, lines: [series.authors, bookCount(series.books)].flatMap(line => (line ? [line] : [])), coverUrl: series.coverUrl })), serverId);
        }
        return inLibraries(['EBook', 'Audiobook', 'Comic'], async library => {
            if (library.type === 'Comic') {
                return (await comicService.getPeople(library.id, serverId)).map(person => ({ key: person.id, title: person.name, lines: [person.roles.join(', '), issueCount(person.issues)].filter(Boolean), coverUrl: person.imageUrl }));
            }
            const roles = library.type === 'EBook' ? ['Author'] as const : ['Author', 'Narrator'] as const;
            return (await Promise.all(roles.map(async role => (await bookService.getPeople(library.id, role, serverId))
                .map(person => ({ key: person.id, title: person.name, lines: [role, bookCount(person.books)], coverUrl: person.imageUrl }))))).flat();
        }, serverId);
    };
    return (await load()).filter(option => option.key !== id);
}
