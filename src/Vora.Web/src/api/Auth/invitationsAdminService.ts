import { apiClient } from '../client';

export interface Invitation {
    id: string;
    email: string;
    createdAt: string;
    expiresAt: string;
    invitedByUserId: string | null;
    accessTemplateId?: string | null;
}

export interface CreateInvitationResponse {
    invitation: Invitation;
    emailSent: boolean;
    message: string | null;
}

export const invitationsAdminService = {
    list: async (serverId?: string): Promise<Invitation[]> => {
        const response = await apiClient.get<Invitation[]>('/auth/invitations', { serverId });
        return response.data;
    },
    // The account made from the invitation takes the template's access; null leaves it to
    // the default template.
    create: async (email: string, expiresInDays: number | null, accessTemplateId: string | null, serverId?: string): Promise<CreateInvitationResponse> => {
        const response = await apiClient.post<CreateInvitationResponse>('/auth/invitations', { email, expiresInDays, accessTemplateId }, { serverId });
        return response.data;
    },
    // Moves the expiry to that many days from now; the link already sent keeps working.
    setExpiry: async (id: string, expiresInDays: number, serverId?: string): Promise<Invitation> => {
        const response = await apiClient.put<Invitation>(`/auth/invitations/${id}/expiry`, { expiresInDays }, { serverId });
        return response.data;
    },
    revoke: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/auth/invitations/${id}`, { serverId });
    },
};
