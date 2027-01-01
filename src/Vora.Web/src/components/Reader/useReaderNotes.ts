import { useCallback, useEffect, useMemo, useState } from 'react';
import { annotationService, type Annotation, type NewAnnotation } from '../../api/Books/annotationService';
import { useDialog } from '../../dialogs';
import type { MarkColor } from '../../reader/markColors';
import { errorDetail } from '../../utils/apiError';
import { saveBlob } from '../../utils/saveBlob';

export interface ReaderNotes {
    items: Annotation[];
    add: (annotation: NewAnnotation) => Promise<boolean>;
    update: (annotation: Annotation, change: { note?: string | null; color?: MarkColor }) => Promise<void>;
    remove: (annotation: Annotation) => Promise<void>;
    saveAsFile: () => Promise<boolean>;
}

export function useReaderNotes(bookId: string, title: string, serverId?: string): ReaderNotes {
    const dialog = useDialog();
    const [items, setItems] = useState<Annotation[]>([]);

    useEffect(() => {
        let current = true;
        annotationService.list(bookId, serverId)
            .then(saved => { if (current) setItems(before => [...saved, ...before.filter(item => !saved.some(other => other.id === item.id))]); })
            .catch(error => console.error('Failed to load the notes of a book', error));
        return () => { current = false; };
    }, [bookId, serverId]);

    const attempt = useCallback(async (work: () => Promise<void>): Promise<boolean> => {
        try {
            await work();
            return true;
        } catch (error) {
            await dialog.alert({ title: "Couldn't save this", message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
            return false;
        }
    }, [dialog]);

    const add = useCallback((annotation: NewAnnotation) => attempt(async () => {
        const saved = await annotationService.add(bookId, annotation, serverId);
        setItems(before => [...before, saved]);
    }), [attempt, bookId, serverId]);

    const update = useCallback(async (annotation: Annotation, change: { note?: string | null; color?: MarkColor }) => {
        const note = change.note === undefined ? annotation.note ?? null : change.note;
        const color = change.color ?? annotation.color ?? null;
        await attempt(async () => {
            await annotationService.update(bookId, annotation.id, note, color, serverId);
            setItems(before => before.map(item => (item.id === annotation.id ? { ...item, note, color } : item)));
        });
    }, [attempt, bookId, serverId]);

    const remove = useCallback(async (annotation: Annotation) => {
        await attempt(async () => {
            await annotationService.remove(bookId, annotation.id, serverId);
            setItems(before => before.filter(item => item.id !== annotation.id));
        });
    }, [attempt, bookId, serverId]);

    const saveAsFile = useCallback(() => attempt(async () => saveBlob(await annotationService.asMarkdown(bookId, serverId), `${title} - notes.md`)), [attempt, bookId, serverId, title]);

    return useMemo(() => ({ items, add, update, remove, saveAsFile }), [add, items, remove, saveAsFile, update]);
}
