import { apiClient } from '../client';
import type { LibraryItem } from './libraryService';

export interface TaggedPerson {
    id: string;
    name: string;
    photoUrl?: string | null;
}

export interface VideoPerson extends TaggedPerson {
    videoCount: number;
}

export interface VideoPersonDetails extends TaggedPerson {
    birthday?: string | null;
    note?: string | null;
    videos: LibraryItem[];
}

export interface VideoPersonEdit {
    name: string;
    birthday: string | null;
    note: string | null;
}

export interface PictureCrop {
    x: number;
    y: number;
    width: number;
    height: number;
}

export interface PeopleChange {
    mediaItemIds: string[];
    addPersonIds: string[];
    removePersonIds: string[];
}

interface PhotoAnswer {
    url: string;
}

const cropQuery = ({ x, y, width, height }: PictureCrop): string =>
    new URLSearchParams({ x: String(x), y: String(y), width: String(width), height: String(height) }).toString();

export const videoPeopleService = {
    getPeople: async (libraryId?: string, serverId?: string): Promise<VideoPerson[]> =>
        (await apiClient.get<VideoPerson[]>('/people', { serverId, params: { libraryId } })).data,

    getPerson: async (id: string, serverId?: string): Promise<VideoPersonDetails> =>
        (await apiClient.get<VideoPersonDetails>(`/people/${id}`, { serverId })).data,

    createPerson: async (name: string, serverId?: string): Promise<VideoPerson> =>
        (await apiClient.post<VideoPerson>('/people', { name }, { serverId })).data,

    updatePerson: async (id: string, edit: VideoPersonEdit, serverId?: string): Promise<void> => {
        await apiClient.put(`/people/${id}`, edit, { serverId });
    },

    deletePerson: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/people/${id}`, { serverId });
    },

    mergePeople: async (keptId: string, duplicateId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/people/${keptId}/merge`, { duplicateId }, { serverId });
    },

    changePeople: async (change: PeopleChange, serverId?: string): Promise<void> => {
        await apiClient.put('/people/tags', change, { serverId });
    },

    uploadPhoto: async (id: string, file: File, crop: PictureCrop, serverId?: string): Promise<string> => {
        const data = new FormData();
        data.append('file', file);
        return (await apiClient.post<PhotoAnswer>(`/people/${id}/photo?${cropQuery(crop)}`, data, {
            headers: { 'Content-Type': 'multipart/form-data' },
            serverId,
        })).data.url;
    },

    useVideoFrame: async (id: string, mediaItemId: string, seconds: number, crop: PictureCrop, serverId?: string): Promise<string> =>
        (await apiClient.post<PhotoAnswer>(`/people/${id}/photo/frame`, { mediaItemId, seconds, crop }, { serverId })).data.url,

    removePhoto: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/people/${id}/photo`, { serverId });
    },

    getFrame: async (mediaItemId: string, seconds: number, serverId?: string, signal?: AbortSignal): Promise<Blob> =>
        (await apiClient.get<Blob>(`/people/frames/${mediaItemId}`, { serverId, signal, params: { seconds }, responseType: 'blob' })).data,
};
