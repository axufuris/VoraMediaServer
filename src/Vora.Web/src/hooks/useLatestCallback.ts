import { useCallback, useLayoutEffect, useRef } from 'react';

// A callback whose identity never changes but which always runs the newest
// version of `fn`, for handing to memoized rows that would otherwise redraw
// each time their parent does.
export function useLatestCallback<Args extends unknown[]>(fn: (...args: Args) => void): (...args: Args) => void {
    const latest = useRef(fn);
    useLayoutEffect(() => { latest.current = fn; });
    return useCallback((...args: Args) => latest.current(...args), []);
}
