import type { ComicTopic } from '../../api/Comics/comicService';

const serverRoot = (serverId?: string): string => (serverId ? `/server/${serverId}` : '');

export const issuePath = (issueId: string, serverId?: string): string => `${serverRoot(serverId)}/comic/${issueId}`;

const narrowed = (libraryId: string, serverId: string | undefined, by: Record<string, string>): string =>
    `${serverRoot(serverId)}/library/${libraryId}?${new URLSearchParams(by)}`;

export const topicParams = (topic: Pick<ComicTopic, 'id' | 'kind' | 'name'>): Record<string, string> =>
    ({ [topic.kind === 'StoryArc' ? 'arc' : 'topic']: topic.id, name: topic.name });

export const topicPath = (topic: ComicTopic, libraryId: string, serverId?: string): string => narrowed(libraryId, serverId, topicParams(topic));

export const creatorPath = (person: { id: string; name: string }, libraryId: string, serverId?: string): string =>
    narrowed(libraryId, serverId, { person: person.id, name: person.name });

export const publisherPath = (publisher: string, libraryId: string, serverId?: string): string => narrowed(libraryId, serverId, { publisher, name: publisher });
