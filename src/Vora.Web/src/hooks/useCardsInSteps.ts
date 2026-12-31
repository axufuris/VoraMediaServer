import { startTransition, useEffect, useState } from 'react';

const STEP = 200;

// How many cards of a long grid to draw: the first screens at once, then the
// rest a step at a time in the background, so neither a click nor a scroll is
// ever held up by thousands of cards. It never goes back down, so a new order
// or a reload doesn't take cards away from under the reader.
//
// Every card ends up drawn. Leaving the ones out of view to the browser
// (content-visibility) froze the page for a second halfway down a large
// library, each time enough skipped cards had turned out another height.
export function useCardsInSteps(total: number, first: number): number {
    const [count, setCount] = useState(first);
    const more = count < total;

    useEffect(() => {
        if (!more) return;
        const frame = requestAnimationFrame(() => startTransition(() => setCount(count + STEP)));
        return () => cancelAnimationFrame(frame);
    }, [more, count]);

    return Math.min(count, total);
}
