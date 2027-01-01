const TICK_MS = 500;

export const TOO_LONG = Symbol('too long');

export function within<T>(work: Promise<T>, milliseconds: number): Promise<T | typeof TOO_LONG> {
    return new Promise((resolve, reject) => {
        let left = milliseconds;
        const timer = window.setInterval(() => {
            if (document.hidden) return;
            left -= TICK_MS;
            if (left > 0) return;
            window.clearInterval(timer);
            resolve(TOO_LONG);
        }, TICK_MS);
        work.then(resolve, reject).finally(() => window.clearInterval(timer));
    });
}
