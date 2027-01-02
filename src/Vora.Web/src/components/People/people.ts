import type { LibraryItem } from '../../api/Media/libraryService';
import type { TaggedPerson, VideoPerson } from '../../api/Media/videoPeopleService';
import { searchable } from '../../utils/searchable';

export const personPath = (id: string, serverId?: string): string => (serverId ? `/server/${serverId}/people/${id}` : `/people/${id}`);

export const videoCountLabel = (count: number): string => `${count.toLocaleString()} ${count === 1 ? 'video' : 'videos'}`;

const tidyName = (text: string): string => text.trim().replace(/\s+/g, ' ');

export function peopleMatching<T extends TaggedPerson>(people: T[], search: string): T[] {
    const words = searchable(search).split(/\s+/).filter(Boolean);
    return people.filter(person => {
        const name = searchable(person.name);
        return words.every(word => name.includes(word));
    });
}

export function newPersonName(people: TaggedPerson[], search: string): string | null {
    const name = tidyName(search);
    const key = name.toLowerCase();
    return name && !people.some(person => person.name.toLowerCase() === key) ? name : null;
}

export const videoHasEveryone = (video: Pick<LibraryItem, 'personIds'>, personIds: string[]): boolean =>
    personIds.every(id => video.personIds?.includes(id));

export function peopleInVideos(people: VideoPerson[], videos: Pick<LibraryItem, 'personIds'>[]): VideoPerson[] {
    const present = new Set(videos.flatMap(video => video.personIds ?? []));
    return people.filter(person => present.has(person.id));
}
