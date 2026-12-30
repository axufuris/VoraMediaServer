import { apiBaseUrlForServer, apiClient } from '../client';
import type { PartialThemeManifest } from '../../theme/types';

export interface TemplateMetaVM {
    id: string;
    name: string;
    version: string;
    author?: string;
    description?: string;
    preview?: string;
    isBuiltIn: boolean;
    revision?: string | null;
}

export type ActiveTemplateSource = 'Default' | 'Profile' | 'Schedule' | 'Override';

export interface TemplateScheduleVM {
    id: string;
    templateId: string;
    name: string;
    startsAtUtc: string;
    endsAtUtc: string;
    priority: number;
    enabled: boolean;
    templateMissing: boolean;
}

export interface ActiveTemplateVM {
    templateId: string;
    revision?: string | null;
    source: ActiveTemplateSource;
    schedule?: TemplateScheduleVM | null;
}

export interface SetActiveTemplateResponse {
    templateId: string;
    source: ActiveTemplateSource;
}

export interface CreateTemplateScheduleRequest {
    templateId: string;
    name: string;
    startsAtUtc: string;
    endsAtUtc: string;
    priority: number;
    enabled: boolean;
}

export type UpdateTemplateScheduleRequest = CreateTemplateScheduleRequest;

export interface TemplateSharing {
    everyone: boolean;
    /** Every profile on the account. */
    accountIds: string[];
    profileIds: string[];
}

export interface AdminTemplateVM {
    template: TemplateMetaVM;
    canEdit: boolean;
    sharing: TemplateSharing;
    warnings: string[];
    manifest: PartialThemeManifest | null;
}

export interface TemplateCheckVM {
    problem: string | null;
    warnings: string[];
}

export interface HolidayTemplateVM {
    id: string;
    name: string;
    description: string;
    /** A small picture as a `data:` address. */
    thumbnail: string;
    added: boolean;
}

const adminPath = (id: string, action = '') => `/admin/templates/${encodeURIComponent(id)}${action}`;

function withPreviewAddress(template: TemplateMetaVM, serverId?: string): TemplateMetaVM {
    return template.preview?.startsWith('/api/')
        ? { ...template, preview: apiBaseUrlForServer(serverId) + template.preview.slice('/api'.length) }
        : template;
}

/** Why the server refused a change, in words the admin can act on. */
export function templateErrorMessage(err: unknown): string {
    const message = (err as { response?: { data?: { message?: unknown } } } | null)?.response?.data?.message;
    return typeof message === 'string' ? message : 'Please try again.';
}

export const clientTemplateService = {
    getActive: async (serverId?: string): Promise<ActiveTemplateVM> => {
        const response = await apiClient.get<ActiveTemplateVM>('/templates/active', { serverId });
        return response.data;
    },

    getAll: async (serverId?: string): Promise<TemplateMetaVM[]> => {
        const response = await apiClient.get<TemplateMetaVM[]>('/templates', { serverId });
        return response.data.map(template => withPreviewAddress(template, serverId));
    },

    assetsBaseUrl: (templateId: string, serverId?: string): string =>
        `${apiBaseUrlForServer(serverId)}/templates/${encodeURIComponent(templateId)}/assets/`,

    setActive: async (templateId: string, serverId?: string): Promise<SetActiveTemplateResponse> => {
        const response = await apiClient.put<SetActiveTemplateResponse>('/templates/active', { templateId }, { serverId });
        return response.data;
    },

    clearActive: async (serverId?: string): Promise<void> => {
        await apiClient.delete('/templates/active', { serverId });
    },

    getManifest: async (templateId: string, serverId?: string): Promise<PartialThemeManifest> => {
        const response = await apiClient.get<PartialThemeManifest>(`/templates/${encodeURIComponent(templateId)}/manifest`, { serverId });
        return response.data;
    },

    getAdminTemplates: async (serverId?: string): Promise<AdminTemplateVM[]> => {
        const response = await apiClient.get<AdminTemplateVM[]>('/admin/templates', { serverId });
        return response.data.map(item => ({ ...item, template: withPreviewAddress(item.template, serverId) }));
    },

    getAdminTemplate: async (id: string, serverId?: string): Promise<AdminTemplateVM> => {
        const response = await apiClient.get<AdminTemplateVM>(adminPath(id), { serverId });
        return response.data;
    },

    check: async (manifest: PartialThemeManifest, serverId?: string): Promise<TemplateCheckVM> => {
        const response = await apiClient.post<TemplateCheckVM>('/admin/templates/check', manifest, { serverId });
        return response.data;
    },

    create: async (manifest: Omit<PartialThemeManifest, 'id'>, serverId?: string): Promise<AdminTemplateVM> => {
        const response = await apiClient.post<AdminTemplateVM>('/admin/templates', { manifest }, { serverId });
        return response.data;
    },

    copy: async (id: string, name: string, serverId?: string): Promise<AdminTemplateVM> => {
        const response = await apiClient.post<AdminTemplateVM>(adminPath(id, '/copy'), { name }, { serverId });
        return response.data;
    },

    // 409 when someone else saved it after `revision`.
    update: async (id: string, manifest: PartialThemeManifest, revision: string | null | undefined, serverId?: string): Promise<AdminTemplateVM> => {
        const response = await apiClient.put<AdminTemplateVM>(adminPath(id), { manifest, revision }, { serverId });
        return response.data;
    },

    remove: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(adminPath(id), { serverId });
    },

    setSharing: async (id: string, sharing: TemplateSharing, serverId?: string): Promise<AdminTemplateVM> => {
        const response = await apiClient.put<AdminTemplateVM>(adminPath(id, '/sharing'), sharing, { serverId });
        return response.data;
    },

    addPicture: async (id: string, file: File, serverId?: string): Promise<string> => {
        const form = new FormData();
        form.append('file', file);
        const response = await apiClient.post<{ name: string }, FormData>(adminPath(id, '/pictures'), form, {
            serverId,
            headers: { 'Content-Type': 'multipart/form-data' },
        });
        return response.data.name;
    },

    exportTemplate: async (id: string, serverId?: string): Promise<Blob> => {
        const response = await apiClient.get<Blob>(adminPath(id, '/export'), { serverId, responseType: 'blob' });
        return response.data;
    },

    importTemplate: async (file: File, serverId?: string): Promise<AdminTemplateVM> => {
        const form = new FormData();
        form.append('file', file);
        const response = await apiClient.post<AdminTemplateVM, FormData>('/admin/templates/import', form, {
            serverId,
            headers: { 'Content-Type': 'multipart/form-data' },
        });
        return response.data;
    },

    getHolidays: async (serverId?: string): Promise<HolidayTemplateVM[]> => {
        const response = await apiClient.get<HolidayTemplateVM[]>('/admin/templates/holidays', { serverId });
        return response.data;
    },

    addHoliday: async (id: string, serverId?: string): Promise<AdminTemplateVM> => {
        const response = await apiClient.post<AdminTemplateVM>(`/admin/templates/holidays/${encodeURIComponent(id)}`, undefined, { serverId });
        return response.data;
    },

    getDefault: async (serverId?: string): Promise<string> => {
        const response = await apiClient.get<{ templateId: string }>('/admin/templates/default', { serverId });
        return response.data.templateId;
    },

    setDefault: async (templateId: string, serverId?: string): Promise<void> => {
        await apiClient.put('/admin/templates/default', { templateId }, { serverId });
    },

    rescan: async (serverId?: string): Promise<number> => {
        const response = await apiClient.post<{ bundleCount: number }>('/admin/templates/rescan', undefined, { serverId });
        return response.data.bundleCount;
    },

    getSchedules: async (serverId?: string): Promise<TemplateScheduleVM[]> => {
        const response = await apiClient.get<TemplateScheduleVM[]>('/admin/templates/schedules', { serverId });
        return response.data;
    },

    createSchedule: async (request: CreateTemplateScheduleRequest, serverId?: string): Promise<TemplateScheduleVM> => {
        const response = await apiClient.post<TemplateScheduleVM>('/admin/templates/schedules', request, { serverId });
        return response.data;
    },

    updateSchedule: async (id: string, request: UpdateTemplateScheduleRequest, serverId?: string): Promise<TemplateScheduleVM> => {
        const response = await apiClient.put<TemplateScheduleVM>(`/admin/templates/schedules/${encodeURIComponent(id)}`, request, { serverId });
        return response.data;
    },

    deleteSchedule: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/admin/templates/schedules/${encodeURIComponent(id)}`, { serverId });
    },
};
