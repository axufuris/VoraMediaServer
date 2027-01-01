import { serverVault } from './serverVault';

export const serverAddress = (path: string, serverId?: string): string => {
    const server = serverId ? serverVault.getServer(serverId) : serverVault.getActiveServer();
    const base = server?.url || (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/api\/?$/, '') || '';
    return `${base.replace(/\/+$/, '')}${path}`;
};
