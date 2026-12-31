import type { ApiContent, ApiDescription, ApiSchema, JsonValue } from '../../../../api/Integrations/apiDescription';

export interface ApiField {
    name: string;
    type: string;
    description: string;
    canBeEmpty: boolean;
    choices: string[];
    fields: ApiField[];
}

export interface ApiInput extends ApiField {
    place: 'path' | 'query';
    required: boolean;
    example: string | null;
}

export interface ApiBody {
    required: boolean;
    fields: ApiField[];
    example: JsonValue | undefined;
}

export interface ApiAnswer {
    code: string;
    description: string;
}

export interface ApiCall {
    id: string;
    group: string;
    method: string;
    path: string;
    summary: string;
    description: string;
    scope: string | null;
    inputs: ApiInput[];
    body: ApiBody | null;
    answers: ApiAnswer[];
    answerIsList: boolean;
    answerFields: ApiField[];
    answerExample: JsonValue | undefined;
}

export interface ApiGroup {
    name: string;
    calls: ApiCall[];
}

export const KEY_PLACEHOLDER = 'YOUR_KEY';

const JSON_TYPE = 'application/json';
const METHODS = ['get', 'post', 'put', 'patch', 'delete'];
const DEEPEST = 6;

const FORMATS: Record<string, string> = { uuid: 'id', 'date-time': 'date and time', date: 'date' };
const TYPES: Record<string, string> = { string: 'text', integer: 'whole number', number: 'number', boolean: 'true or false', object: 'object' };

type Schemas = Record<string, ApiSchema>;

/** The schema behind a reference, keeping what the reference itself says about it. */
function resolve(schema: ApiSchema | undefined, schemas: Schemas): ApiSchema {
    if (!schema) return {};
    const target = schema.$ref ? schemas[schema.$ref.split('/').pop() ?? ''] : schema.allOf?.length === 1 ? schema.allOf[0] : undefined;
    if (!target) return schema;
    const resolved = resolve(target, schemas);
    return { ...resolved, description: schema.description ?? resolved.description, nullable: schema.nullable ?? resolved.nullable };
}

function typeName(schema: ApiSchema, schemas: Schemas): string {
    if (schema.oneOf) return [...new Set(schema.oneOf.map(option => typeName(resolve(option, schemas), schemas)))].join(' or ');
    if (schema.type === 'array') return `list of ${typeName(resolve(schema.items, schemas), schemas)}`;
    return FORMATS[schema.format ?? ''] ?? TYPES[schema.type ?? ''] ?? 'text';
}

function readField(name: string, raw: ApiSchema | undefined, schemas: Schemas, depth: number): ApiField {
    const schema = resolve(raw, schemas);
    const entry = schema.type === 'array' ? resolve(schema.items, schemas) : schema;
    return {
        name,
        type: typeName(schema, schemas),
        description: schema.description ?? '',
        canBeEmpty: schema.nullable ?? false,
        choices: (entry.enum ?? []).map(String),
        fields: depth < DEEPEST ? readFields(entry, schemas, depth + 1) : [],
    };
}

function readFields(schema: ApiSchema, schemas: Schemas, depth = 0): ApiField[] {
    return Object.entries(schema.properties ?? {}).map(([name, property]) => readField(name, property, schemas, depth));
}

const jsonOf = (content?: Record<string, ApiContent>): ApiContent | undefined => content?.[JSON_TYPE];

/** Every call in the description, in its order, under the group the server put it in. */
export function readApiGroups(description: ApiDescription): ApiGroup[] {
    const schemas = description.components?.schemas ?? {};
    const groups = new Map<string, ApiCall[]>();

    for (const [path, methods] of Object.entries(description.paths)) {
        for (const method of METHODS) {
            const operation = methods[method];
            if (!operation) continue;

            const answers = Object.entries(operation.responses ?? {}).sort(([a], [b]) => a.localeCompare(b));
            const success = answers.filter(([code]) => code.startsWith('2')).map(([, answer]) => jsonOf(answer.content));
            const main = success.find(content => content?.example !== undefined) ?? success.find(content => content !== undefined);
            const answer = resolve(main?.schema, schemas);
            const body = jsonOf(operation.requestBody?.content);
            const group = operation.tags?.[0] ?? 'Other';

            const call: ApiCall = {
                id: operation.operationId ?? `${method} ${path}`,
                group,
                method: method.toUpperCase(),
                path,
                summary: operation.summary ?? path,
                description: operation.description ?? '',
                scope: operation['x-vora-scope'] ?? null,
                inputs: (operation.parameters ?? []).map(parameter => ({
                    ...readField(parameter.name, parameter.schema, schemas, 0),
                    description: parameter.description ?? parameter.schema?.description ?? '',
                    place: parameter.in === 'path' ? 'path' : 'query',
                    required: parameter.required ?? false,
                    example: parameter.example === undefined || parameter.example === null ? null : String(parameter.example),
                })),
                body: body ? {
                    required: operation.requestBody?.required ?? false,
                    fields: readFields(resolve(body.schema, schemas), schemas),
                    example: body.example,
                } : null,
                answers: answers.map(([code, item]) => ({ code, description: item.description ?? '' })),
                answerIsList: answer.type === 'array',
                answerFields: readFields(answer.type === 'array' ? resolve(answer.items, schemas) : answer, schemas),
                answerExample: main?.example,
            };
            groups.set(group, [...(groups.get(group) ?? []), call]);
        }
    }
    return [...groups].map(([name, calls]) => ({ name, calls }));
}

/** The calls that hold every typed word, and need `scope` when one is chosen. Empty groups are left out. */
export function searchApiGroups(groups: ApiGroup[], text: string, scope: string): ApiGroup[] {
    const words = text.toLowerCase().split(/\s+/).filter(Boolean);
    return groups
        .map(group => ({
            ...group,
            calls: group.calls.filter(call => {
                if (scope && call.scope !== scope) return false;
                const haystack = [call.group, call.method, call.path, call.summary, call.description, call.scope ?? '', ...call.inputs.map(input => input.name)].join(' ').toLowerCase();
                return words.every(word => haystack.includes(word));
            }),
        }))
        .filter(group => group.calls.length > 0);
}

/** The path without the part every call shares. */
export const shortPath = (path: string): string => path.replace(/^\/api\/v1(?=\/)/, '');

/** A command that makes the call, written so it runs in a Linux or macOS shell and in the Windows Command Prompt. */
export function curlCommand(call: Pick<ApiCall, 'method' | 'path' | 'inputs' | 'body'>, address: string): string {
    const path = call.inputs
        .filter(input => input.place === 'path' && input.example !== null)
        .reduce((current, input) => current.replace(`{${input.name}}`, encodeURIComponent(input.example ?? '')), call.path);
    const query = call.inputs
        .filter(input => input.place === 'query' && input.example !== null)
        .map(input => `${encodeURIComponent(input.name)}=${encodeURIComponent(input.example ?? '')}`)
        .join('&');

    const parts = ['curl'];
    if (call.method !== 'GET') parts.push(`-X ${call.method}`);
    parts.push(`-H "X-Api-Key: ${KEY_PLACEHOLDER}"`);
    if (call.body?.example !== undefined) {
        parts.push('-H "Content-Type: application/json"', `-d "${JSON.stringify(call.body.example).replace(/["\\]/g, '\\$&')}"`);
    }
    parts.push(`"${address}${path}${query ? `?${query}` : ''}"`);
    return parts.join(' ');
}
