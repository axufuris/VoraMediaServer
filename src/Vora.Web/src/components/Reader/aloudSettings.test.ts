import { beforeEach, expect, it } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import { useAloudSettings } from './aloudSettings';
import { useComicReaderSettings } from '../ComicReader/comicReaderSettings';

const readers = [
    { name: 'an e-book', key: 'reader_aloud_settings', use: useAloudSettings },
    { name: 'a comic', key: 'comic_reader_settings', use: (usual: number) => useComicReaderSettings(usual) },
];

beforeEach(() => localStorage.clear());

for (const { name, key, use } of readers) {
    const open = (usual: number) => renderHook(({ speed }) => use(speed), { initialProps: { speed: usual } });
    const speedNow = (usual: number) => open(usual).result.current[0].speed;

    it(`reads ${name} at the profile's speed until one is picked on this device`, () => {
        const { result, rerender } = open(1);
        rerender({ speed: 1.5 });
        expect(result.current[0].speed).toBe(1.5);

        act(() => result.current[1]({ speed: 1 }));
        expect(speedNow(1.5)).toBe(1);

        act(() => result.current[1]({ speed: 1.5 }));
        expect(speedNow(2)).toBe(2);
    });

    it(`takes a speed kept for ${name} before profiles had one, but not the 1 saved along with everything`, () => {
        localStorage.setItem(key, JSON.stringify({ speed: 1.25 }));
        expect(speedNow(2)).toBe(1.25);
        localStorage.setItem(key, JSON.stringify({ speed: 1 }));
        expect(speedNow(2)).toBe(2);
    });
}
