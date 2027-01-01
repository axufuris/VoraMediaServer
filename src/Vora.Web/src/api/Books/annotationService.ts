import { apiClient } from '../client';
import type { MarkColor } from '../../reader/markColors';

export type AnnotationKind = 'Bookmark' | 'Highlight' | 'Note';

export interface NewAnnotation {
    kind: AnnotationKind;
    locator: string;
    quotedText?: string | null;
    note?: string | null;
    color?: MarkColor | null;
}

export interface Annotation extends NewAnnotation {
    id: string;
    createdAt: string;
    updatedAt?: string | null;
}

export const annotationService = {
    list: async (bookId: string, serverId?: string): Promise<Annotation[]> =>
        (await apiClient.get<Annotation[]>(`/books/${bookId}/annotations`, { serverId })).data,

    asMarkdown: async (bookId: string, serverId?: string): Promise<Blob> =>
        (await apiClient.get<Blob>(`/books/${bookId}/annotations/markdown`, { serverId, responseType: 'blob' })).data,

    add: async (bookId: string, annotation: NewAnnotation, serverId?: string): Promise<Annotation> =>
        (await apiClient.post<Annotation>(`/books/${bookId}/annotations`, annotation, { serverId })).data,

    update: async (bookId: string, annotationId: string, note: string | null, color: MarkColor | null, serverId?: string): Promise<void> => {
        await apiClient.put(`/books/${bookId}/annotations/${annotationId}`, { note, color }, { serverId });
    },

    remove: async (bookId: string, annotationId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/books/${bookId}/annotations/${annotationId}`, { serverId });
    },
};
