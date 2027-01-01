import { readingEditService } from '../../../api/Books/readingEditService';
import { draftOf, editsFrom, fieldsOf, type Draft, type ReadingField } from '../Editing/readingFields';
import type { ManyKind } from './SelectionBar';

const SHARED: Record<ManyKind, readonly string[]> = {
    book: ['seriesName', 'authors', 'narrators', 'publisher', 'language', 'ageRating', 'genres'],
    comicSeries: ['publisher', 'ageRating', 'direction'],
};

export const sharedFields = (kind: ManyKind): ReadingField[] => fieldsOf(kind).filter(field => SHARED[kind].includes(field.key));

export interface ManyChange {
    values: Draft;
    firstNumber: number | null;
}

export async function applyToOne(kind: ManyKind, { values, firstNumber }: ManyChange, id: string, index: number, serverId?: string): Promise<void> {
    const edits = await readingEditService.getEdits(kind, id, serverId);
    const numbered: Draft = firstNumber === null ? {} : { seriesPosition: `${firstNumber + index}` };
    const locks = fieldsOf(kind).filter(field => field.key in values).map(field => field.lock);
    await readingEditService.saveEdits(kind, id, editsFrom({ ...draftOf(edits), ...values, ...numbered }, [...new Set([...edits.lockedFields, ...locks])]), serverId);
}
