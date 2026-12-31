import { apiBaseUrlForServer, apiClient } from '../client';
import type { TemplateCheckVM, TemplateMetaVM } from './clientTemplateService';
import type { PartialThemeManifest } from '../../theme/types';

export interface AdminThemeVM {
    theme: TemplateMetaVM;
    canEdit: boolean;
    warnings: string[];
    manifest: PartialThemeManifest | null;
}

export interface ActiveThemeVM {
    themeId: string;
    revision?: string | null;
}

const ROOT = '/admin/themes';
const pathOf = (id: string, action = '') => `${ROOT}/${encodeURIComponent(id)}${action}`;

function withPreviewAddress(item: AdminThemeVM, serverId?: string): AdminThemeVM {
    const { preview } = item.theme;
    return preview?.startsWith('/api/')
        ? { ...item, theme: { ...item.theme, preview: apiBaseUrlForServer(serverId) + preview.slice('/api'.length) } }
        : item;
}

const asForm = (file: File) => {
    const form = new FormData();
    form.append('file', file);
    return form;
};

export const themeService = {
    getAll: async (serverId?: string): Promise<AdminThemeVM[]> => {
        const response = await apiClient.get<AdminThemeVM[]>(ROOT, { serverId });
        return response.data.map(item => withPreviewAddress(item, serverId));
    },

    get: async (id: string, serverId?: string): Promise<AdminThemeVM> => {
        const response = await apiClient.get<AdminThemeVM>(pathOf(id), { serverId });
        return response.data;
    },

    getActive: async (serverId?: string): Promise<ActiveThemeVM> => {
        const response = await apiClient.get<ActiveThemeVM>(`${ROOT}/active`, { serverId });
        return response.data;
    },

    setActiveId: async (themeId: string, serverId?: string): Promise<void> => {
        await apiClient.put(`${ROOT}/active`, { themeId }, { serverId });
    },

    getManifest: async (id: string, serverId?: string): Promise<PartialThemeManifest> => {
        const response = await apiClient.get<PartialThemeManifest>(pathOf(id, '/manifest'), { serverId });
        return response.data;
    },

    assetsBaseUrl: (id: string, serverId?: string): string => `${apiBaseUrlForServer(serverId)}${pathOf(id, '/assets/')}`,

    check: async (manifest: PartialThemeManifest, serverId?: string): Promise<TemplateCheckVM> => {
        const response = await apiClient.post<TemplateCheckVM>(`${ROOT}/check`, manifest, { serverId });
        return response.data;
    },

    create: async (manifest: Omit<PartialThemeManifest, 'id'>, serverId?: string): Promise<AdminThemeVM> => {
        const response = await apiClient.post<AdminThemeVM>(ROOT, { manifest }, { serverId });
        return response.data;
    },

    copy: async (id: string, name: string, serverId?: string): Promise<AdminThemeVM> => {
        const response = await apiClient.post<AdminThemeVM>(pathOf(id, '/copy'), { name }, { serverId });
        return response.data;
    },

    // 409 when someone else saved it after `revision`.
    update: async (id: string, manifest: PartialThemeManifest, revision: string | null | undefined, serverId?: string): Promise<AdminThemeVM> => {
        const response = await apiClient.put<AdminThemeVM>(pathOf(id), { manifest, revision }, { serverId });
        return response.data;
    },

    remove: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(pathOf(id), { serverId });
    },

    addPicture: async (id: string, file: File, serverId?: string): Promise<string> => {
        const response = await apiClient.post<{ name: string }, FormData>(pathOf(id, '/pictures'), asForm(file), {
            serverId,
            headers: { 'Content-Type': 'multipart/form-data' },
        });
        return response.data.name;
    },

    exportTheme: async (id: string, serverId?: string): Promise<Blob> => {
        const response = await apiClient.get<Blob>(pathOf(id, '/export'), { serverId, responseType: 'blob' });
        return response.data;
    },

    importTheme: async (file: File, serverId?: string): Promise<AdminThemeVM> => {
        const response = await apiClient.post<AdminThemeVM, FormData>(`${ROOT}/import`, asForm(file), {
            serverId,
            headers: { 'Content-Type': 'multipart/form-data' },
        });
        return response.data;
    },
};
