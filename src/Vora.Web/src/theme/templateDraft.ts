type Json = Record<string, unknown>;

// The server refuses a template without these two blocks, so they stay when empty.
const KEPT_WHEN_EMPTY = ['tokens', 'colors'];

/** A copy with one setting changed. `undefined` takes it out, with any block that leaves empty. */
export function withSetting<T extends object>(draft: T, path: string, value: unknown): T {
    const [name, ...rest] = path.split('.');
    const copy: Json = { ...(draft as Json) };
    const next = rest.length === 0 ? value : withSetting((copy[name] ?? {}) as Json, rest.join('.'), value);
    const emptied = rest.length > 0 && Object.keys(next as Json).length === 0 && !KEPT_WHEN_EMPTY.includes(name);
    if (next === undefined || emptied) delete copy[name];
    else copy[name] = next;
    return copy as T;
}

/** A color, size or other value every template has, unlike an optional `style` setting. */
export const isToken = (path: string) => path.startsWith('tokens.');

export function readSetting(draft: object, path: string): unknown {
    return path.split('.').reduce<unknown>((at, name) => (at && typeof at === 'object' ? (at as Json)[name] : undefined), draft);
}
