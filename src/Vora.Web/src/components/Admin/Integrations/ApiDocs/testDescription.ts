import type { ApiDescription } from '../../../../api/Integrations/apiDescription';

const JSON_TYPE = 'application/json';
const itemId = { name: 'itemId', in: 'path', required: true, description: "The title's id.", schema: { type: 'string', format: 'uuid' }, example: 'xyz' };
const noKey = { description: 'No key was sent.' };

/** A small API description in the shape the server writes, for tests. */
export const DESCRIPTION: ApiDescription = {
    paths: {
        '/api/v1/libraries/{libraryId}/items': {
            get: {
                operationId: 'ListTitles',
                tags: ['Libraries'],
                summary: "List a library's titles",
                description: 'By title, a page at a time.',
                'x-vora-scope': 'library:read',
                parameters: [
                    { name: 'libraryId', in: 'path', required: true, description: "The library's id.", schema: { type: 'string', format: 'uuid' }, example: 'abc' },
                    { name: 'type', in: 'query', description: 'One kind of title.', schema: { type: 'string', enum: ['Movie', 'TvShow'] } },
                    { name: 'limit', in: 'query', description: 'How many.', schema: { type: 'integer', format: 'int32' }, example: 25 },
                ],
                responses: {
                    200: { description: 'A page of titles.', content: { [JSON_TYPE]: { schema: { $ref: '#/components/schemas/Page' }, example: { items: [{ title: 'Dune' }], total: 1 } } } },
                    401: noKey,
                    404: { description: 'No library has that id.' },
                },
            },
        },
        '/api/v1/items/{itemId}/watched': {
            post: { operationId: 'MarkWatched', tags: ['Libraries'], summary: 'Mark a title watched', description: "For the key's profile.", 'x-vora-scope': 'watched:write', parameters: [itemId], responses: { 204: { description: 'Done.' } } },
            delete: { operationId: 'MarkUnwatched', tags: ['Libraries'], summary: 'Mark a title unwatched', description: "For the key's profile.", 'x-vora-scope': 'watched:write', parameters: [itemId], responses: { 204: { description: 'Done.' } } },
        },
        '/api/v1/requests': {
            post: {
                operationId: 'CreateRequest',
                tags: ['Requests'],
                summary: 'Request a movie or show',
                description: "Made as the key's profile.",
                'x-vora-scope': 'requests:write',
                requestBody: { required: true, content: { [JSON_TYPE]: { schema: { allOf: [{ $ref: '#/components/schemas/Create' }] }, example: { tmdbId: '693134' } } } },
                responses: {
                    201: { description: 'A new request.', content: { [JSON_TYPE]: { schema: { $ref: '#/components/schemas/Result' }, example: { outcome: 'Requested' } } } },
                    200: { description: 'Asked for before.', content: { [JSON_TYPE]: { schema: { $ref: '#/components/schemas/Result' } } } },
                    409: { description: 'Already on this server.' },
                },
            },
        },
    },
    components: {
        schemas: {
            Page: {
                type: 'object',
                properties: {
                    items: { type: 'array', description: 'The entries.', items: { $ref: '#/components/schemas/Title' } },
                    total: { type: 'integer', description: 'How many in all.' },
                },
            },
            Title: {
                type: 'object',
                properties: {
                    title: { type: 'string', description: 'Its name.' },
                    show: { allOf: [{ $ref: '#/components/schemas/Title' }], description: 'The show it is part of.', nullable: true },
                },
            },
            Create: { type: 'object', properties: { tmdbId: { description: 'The TMDB id.', oneOf: [{ type: 'string' }, { type: 'integer' }] } } },
            Result: { type: 'object', properties: { outcome: { type: 'string', description: 'What came of it.' } } },
        },
    },
};
