import { apiClient } from '../client';
import type { ApiDescription } from './apiDescription';

export interface ApiScope {
    id: string;
    name: string;
    description: string;
    serverWide: boolean;
}

export interface ApiKey {
    id: string;
    name: string;
    prefix: string;
    scopes: string[];
    allowedNetworks: string[];
    profileId: string;
    profileName: string;
    accountName: string;
    isEnabled: boolean;
    createdAt: string;
    expiresAt: string | null;
    isExpired: boolean;
    lastUsedAt: string | null;
    lastUsedFrom: string | null;
}

export interface SaveApiKey {
    name: string;
    scopes: string[];
    allowedNetworks: string[];
    profileId: string;
    isEnabled: boolean;
    expiresAt: string | null;
}

export interface CreatedApiKey {
    key: ApiKey;
    secret: string;
}

export type OutgoingWebhookFormat = 'Json' | 'Discord';

export interface OutgoingWebhookEvent {
    id: string;
    name: string;
    description: string;
    group: string;
}

export interface OutgoingWebhookDelivery {
    id: string;
    at: string;
    webhookId: string;
    webhookName: string;
    event: string;
    ok: boolean;
    statusCode: number | null;
    message: string;
    attempts: number;
    durationMs: number;
}

export interface OutgoingWebhook {
    id: string;
    name: string;
    url: string;
    format: OutgoingWebhookFormat;
    events: string[];
    isEnabled: boolean;
    createdAt: string;
    lastDelivery: OutgoingWebhookDelivery | null;
}

export interface SaveOutgoingWebhook {
    name: string;
    url: string;
    format: OutgoingWebhookFormat;
    events: string[];
    isEnabled: boolean;
}

export interface CreatedOutgoingWebhook {
    webhook: OutgoingWebhook;
    secret: string;
}

export interface OutgoingWebhookSecret {
    secret: string;
}

const KEYS = '/integrations/api-keys';
const HOOKS = '/integrations/webhooks';
const DESCRIPTION = '/v1/openapi.json';

const byId = (base: string, id: string) => `${base}/${encodeURIComponent(id)}`;

export const integrationsService = {
    getApiKeys: async (serverId?: string): Promise<ApiKey[]> => {
        const response = await apiClient.get<ApiKey[]>(KEYS, { serverId });
        return response.data;
    },

    getApiScopes: async (serverId?: string): Promise<ApiScope[]> => {
        const response = await apiClient.get<ApiScope[]>(`${KEYS}/scopes`, { serverId });
        return response.data;
    },

    createApiKey: async (body: SaveApiKey, serverId?: string): Promise<CreatedApiKey> => {
        const response = await apiClient.post<CreatedApiKey>(KEYS, body, { serverId });
        return response.data;
    },

    updateApiKey: async (id: string, body: SaveApiKey, serverId?: string): Promise<ApiKey> => {
        const response = await apiClient.put<ApiKey>(byId(KEYS, id), body, { serverId });
        return response.data;
    },

    replaceApiKey: async (id: string, serverId?: string, expiresAt?: string): Promise<CreatedApiKey> => {
        const response = await apiClient.post<CreatedApiKey>(`${byId(KEYS, id)}/replace`, expiresAt ? { expiresAt } : undefined, { serverId });
        return response.data;
    },

    deleteApiKey: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(byId(KEYS, id), { serverId });
    },

    getWebhooks: async (serverId?: string): Promise<OutgoingWebhook[]> => {
        const response = await apiClient.get<OutgoingWebhook[]>(HOOKS, { serverId });
        return response.data;
    },

    getWebhookEvents: async (serverId?: string): Promise<OutgoingWebhookEvent[]> => {
        const response = await apiClient.get<OutgoingWebhookEvent[]>(`${HOOKS}/events`, { serverId });
        return response.data;
    },

    createWebhook: async (body: SaveOutgoingWebhook, serverId?: string): Promise<CreatedOutgoingWebhook> => {
        const response = await apiClient.post<CreatedOutgoingWebhook>(HOOKS, body, { serverId });
        return response.data;
    },

    updateWebhook: async (id: string, body: SaveOutgoingWebhook, serverId?: string): Promise<OutgoingWebhook> => {
        const response = await apiClient.put<OutgoingWebhook>(byId(HOOKS, id), body, { serverId });
        return response.data;
    },

    regenerateWebhookSecret: async (id: string, serverId?: string): Promise<OutgoingWebhookSecret> => {
        const response = await apiClient.post<OutgoingWebhookSecret>(`${byId(HOOKS, id)}/secret`, undefined, { serverId });
        return response.data;
    },

    deleteWebhook: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(byId(HOOKS, id), { serverId });
    },

    testWebhook: async (id: string, serverId?: string): Promise<OutgoingWebhookDelivery> => {
        const response = await apiClient.post<OutgoingWebhookDelivery>(`${byId(HOOKS, id)}/test`, undefined, { serverId });
        return response.data;
    },

    getDeliveries: async (webhookId?: string, limit = 50, serverId?: string): Promise<OutgoingWebhookDelivery[]> => {
        const params: Record<string, string | number> = { limit };
        if (webhookId) params.webhookId = webhookId;
        const response = await apiClient.get<OutgoingWebhookDelivery[]>(`${HOOKS}/deliveries`, { params, serverId });
        return response.data;
    },

    getApiDescription: async (serverId?: string): Promise<ApiDescription> => {
        const response = await apiClient.get<ApiDescription>(DESCRIPTION, { serverId });
        return response.data;
    },

    downloadApiDescription: async (serverId?: string): Promise<Blob> => {
        const response = await apiClient.get<Blob>(DESCRIPTION, { serverId, responseType: 'blob' });
        return response.data;
    }
};
