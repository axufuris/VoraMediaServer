export const GUIDED_KEY = 'comic_guided_series';
const MOST_REMEMBERED = 500;

function remembered(): string[] {
    try {
        const saved = JSON.parse(localStorage.getItem(GUIDED_KEY) ?? '[]') as string[] | null;
        return Array.isArray(saved) ? saved : [];
    } catch {
        return [];
    }
}

export function isGuided(seriesId: string): boolean {
    return remembered().includes(seriesId);
}

export function rememberGuided(seriesId: string, guided: boolean) {
    const others = remembered().filter(id => id !== seriesId);
    try {
        localStorage.setItem(GUIDED_KEY, JSON.stringify(guided ? [seriesId, ...others].slice(0, MOST_REMEMBERED) : others));
    } catch { /* storage is full or blocked, so the choice lasts until the reader closes */ }
}
