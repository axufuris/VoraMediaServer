import { useEffect, useRef } from 'react';

export function usePagesAhead(addresses: string[]) {
    const held = useRef(new Map<string, HTMLImageElement>());
    const wanted = addresses.join('\n');
    useEffect(() => {
        const keep = new Set(wanted.split('\n').filter(Boolean));
        for (const address of held.current.keys()) if (!keep.has(address)) held.current.delete(address);
        for (const address of keep) {
            if (held.current.has(address)) continue;
            const image = new Image();
            image.src = address;
            held.current.set(address, image);
        }
    }, [wanted]);
}
