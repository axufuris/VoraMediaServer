export const downloadsPath = (serverId?: string): string => (serverId ? `/server/${serverId}/downloads` : '/downloads');
