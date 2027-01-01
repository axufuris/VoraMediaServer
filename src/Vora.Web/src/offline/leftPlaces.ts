import { StorageKeys } from '../utils/storageKeys';

export interface LeftPlace {
    profileId: string;
    path: string;
    body: object;
    at: number;
}

function readAll(): LeftPlace[] {
    try {
        return JSON.parse(localStorage.getItem(StorageKeys.leftPlaces) ?? '[]') as LeftPlace[];
    } catch {
        return [];
    }
}

function writeAll(places: LeftPlace[]): void {
    if (places.length > 0) localStorage.setItem(StorageKeys.leftPlaces, JSON.stringify(places));
    else localStorage.removeItem(StorageKeys.leftPlaces);
}

const isSame = (a: LeftPlace, b: LeftPlace): boolean => a.profileId === b.profileId && a.path === b.path;

export function writeLeftPlace(profileId: string, path: string, body: object): LeftPlace {
    const { secondsAgo = 0 } = body as { secondsAgo?: number };
    const place = { profileId, path, body, at: Date.now() - secondsAgo * 1000 };
    writeAll([...readAll().filter(other => !isSame(other, place)), place]);
    return place;
}

export const forgetLeftPlace = (place: LeftPlace): void => {
    writeAll(readAll().filter(other => !isSame(other, place) || other.at !== place.at));
};

export const forgetLeftPlaces = (): void => writeAll([]);

export function takeLeftPlaces(profileId: string): { path: string; body: object }[] {
    const places = readAll();
    const own = places.filter(place => place.profileId === profileId);
    if (own.length > 0) writeAll(places.filter(place => place.profileId !== profileId));
    return own.map(({ path, body, at }) => ({ path, body: { ...body, secondsAgo: Math.max(0, Math.round((Date.now() - at) / 1000)) } }));
}
