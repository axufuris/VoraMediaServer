type Made = Record<string, object | string | number | boolean | null | undefined>;
type Waiting = Promise<object | string | number | boolean | null | undefined | void>;

function add(target: object, name: string, value: object): void {
    if (name in target) return;
    Object.defineProperty(target, name, { value, configurable: true, writable: true });
}

function lastIndex<T>(list: ArrayLike<T>, test: (item: T, index: number) => boolean): number {
    for (let i = list.length - 1; i >= 0; i--) if (test(list[i], i)) return i;
    return -1;
}

add(window, 'globalThis', window);
add(window, 'queueMicrotask', (work: () => void) => void Promise.resolve().then(work));
add(Object, 'hasOwn', (target: object, name: PropertyKey) => Object.prototype.hasOwnProperty.call(target, name));
add(Object, 'fromEntries', (entries: Iterable<[string, Made[string]]>) => {
    const made: Made = {};
    for (const [name, value] of Array.from(entries)) made[name] = value;
    return made;
});
add(Promise, 'allSettled', (all: Iterable<Waiting>) => Promise.all(Array.from(all).map(one => Promise.resolve(one).then(
    value => ({ status: 'fulfilled', value }),
    (reason: Error) => ({ status: 'rejected', reason }),
))));
add(Promise.prototype, 'finally', function (this: Waiting, work: () => void) {
    return this.then(
        value => Promise.resolve(work()).then(() => value),
        (reason: Error) => Promise.resolve(work()).then(() => { throw reason; }),
    );
});
add(Array.prototype, 'at', function <T>(this: T[], index: number) { return this[index < 0 ? this.length + index : index]; });
add(String.prototype, 'at', function (this: string, index: number) { return this[index < 0 ? this.length + index : index]; });
add(Array.prototype, 'findLastIndex', function <T>(this: T[], test: (item: T, index: number) => boolean) { return lastIndex(this, test); });
add(Array.prototype, 'findLast', function <T>(this: T[], test: (item: T, index: number) => boolean) { return this[lastIndex(this, test)]; });
add(Array.prototype, 'flat', function <T>(this: (T | T[])[], depth = 1): T[] {
    return this.reduce<T[]>((all, item) => all.concat(Array.isArray(item) && depth > 1 ? (item.flat(depth - 1) as T[]) : item), []);
});
add(Array.prototype, 'flatMap', function <T, R>(this: T[], work: (item: T, index: number) => R | R[]): R[] {
    return this.map(work).reduce<R[]>((all, item) => all.concat(item), []);
});
add(String.prototype, 'replaceAll', function (this: string, from: string | RegExp, to: string) {
    return typeof from === 'string' ? this.split(from).join(to) : this.replace(from, to);
});
add(String.prototype, 'matchAll', function (this: string, pattern: RegExp) {
    const found: RegExpExecArray[] = [];
    const search = new RegExp(pattern.source, pattern.flags);
    for (let hit = search.exec(this); hit; hit = search.exec(this)) {
        found.push(hit);
        if (!hit[0]) search.lastIndex++;
    }
    return found[Symbol.iterator]();
});
add(String.prototype, 'trimStart', function (this: string) { return this.replace(/^\s+/, ''); });
add(String.prototype, 'trimEnd', function (this: string) { return this.replace(/\s+$/, ''); });

for (const kind of [Element, Document, DocumentFragment])
    add(kind.prototype, 'replaceChildren', function (this: ParentNode & Node, ...nodes: (Node | string)[]) {
        while (this.lastChild) this.removeChild(this.lastChild);
        this.append(...nodes);
    });

add(window, 'visualViewport', {
    scale: 1,
    get width() { return window.innerWidth; },
    get height() { return window.innerHeight; },
    addEventListener() { /* never zoomed */ },
    removeEventListener() { /* never zoomed */ },
});

class SizeWatcher {
    private readonly changed: () => void;
    private readonly watched = new Map<Element, string>();
    private frame = 0;

    constructor(changed: () => void) {
        this.changed = changed;
    }

    observe(element: Element): void {
        this.watched.set(element, '');
        if (!this.frame) this.frame = requestAnimationFrame(this.look);
    }

    unobserve(element: Element): void {
        this.watched.delete(element);
    }

    disconnect(): void {
        this.watched.clear();
    }

    private readonly look = (): void => {
        let differs = false;
        this.watched.forEach((before, element) => {
            const now = `${element.clientWidth}x${element.clientHeight}x${element.scrollWidth}x${element.scrollHeight}`;
            if (now === before) return;
            this.watched.set(element, now);
            differs = true;
        });
        if (differs) this.changed();
        this.frame = this.watched.size ? requestAnimationFrame(this.look) : 0;
    };
}
add(window, 'ResizeObserver', SizeWatcher);
