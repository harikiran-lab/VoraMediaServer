import { apiClient, createDirectClient } from '../client';
import type { AccessGrant } from './accessTemplateService';
import type { UserProfileVM } from './profileService';

export interface UserVM extends AccessGrant {
    id: string;
    email: string;
    displayName: string;
    isAdmin: boolean;
    emailNotifyOnRequestAvailable: boolean;
    accessTemplateId?: string | null;
    hasPassword?: boolean;
    signInProviders?: string[];
    isDisabled?: boolean;
    disabledAt?: string | null;
    lastActiveAt?: string | null;
    profiles: UserProfileVM[];
}

export interface UserProfileHistoryDto {
    sessionId: string;
    title: string;
    tvShowTitle?: string;
    seasonNumber?: number;
    episodeNumber?: number;
    endEpisodeNumber?: number;
    releaseYear?: number;
    type: string;
    contentRating?: string;
    durationMinutes: number;
    pausedMinutes: number;
    timeStarted: string;
    timeStopped?: string;
    profileId: string;
    profileName: string;
    isGrouped: boolean;
    subSessions?: UserProfileHistoryDto[];
}

export const userService = {
    getAllUsers: async (serverId?: string): Promise<UserVM[]> => {
        const response = await apiClient.get<UserVM[]>('/users', { serverId });
        return response.data;
    },
    // Admin only. Adds an account directly, whatever the registration mode; the
    // account gets a first profile named after it, and the access of the template given,
    // else the default template. 409 when the email is taken.
    createUser: async (email: string, displayName: string, password: string, accessTemplateId: string | null, serverId?: string): Promise<{ id: string }> => {
        const response = await apiClient.post<{ id: string }>('/users', { email, displayName, password, accessTemplateId }, { serverId });
        return response.data;
    },

    // Admin only. An account with no password: the person signs in through a provider,
    // and it links on their first verified sign-in with the same email.
    createSsoOnlyUser: async (email: string, displayName: string, accessTemplateId: string | null, serverId?: string): Promise<{ id: string }> => {
        const response = await apiClient.post<{ id: string }>('/users', { email, displayName, ssoOnly: true, accessTemplateId }, { serverId });
        return response.data;
    },

    getUserAccount: async (userId: string, serverId?: string): Promise<UserVM> => {
        const response = await apiClient.get<UserVM>(`/users/${userId}`, { serverId });
        return response.data;
    },

    getMyLiveTvPermissions: async (serverId?: string): Promise<{ canTimeshift: boolean; canRecord: boolean }> => {
        const response = await apiClient.get<{ canTimeshift: boolean; canRecord: boolean }>('/users/profiles/me/live-tv-permissions', { serverId });
        return response.data;
    },

    updateAccount: async (userId: string, email: string, displayName: string, newPassword?: string, emailNotifyOnRequestAvailable?: boolean, serverId?: string): Promise<{ emailVerificationSent: boolean }> => {
        const response = await apiClient.put<{ emailVerificationSent: boolean }>(`/users/${userId}`, { email, displayName, newPassword, emailNotifyOnRequestAvailable }, { serverId });
        return response.data ?? { emailVerificationSent: false };
    },

    // Admin only. Sets the account's access by hand, which takes it off its template.
    updateUserAccess: async (userId: string, grant: AccessGrant, serverId?: string): Promise<void> => {
        await apiClient.put(`/users/${userId}/access`, grant, { serverId });
    },

    // Admin only. A turned-off account keeps its profiles, history and settings but can't
    // sign in, and every session it has ends. 400 for the admin's own account.
    disableUser: async (userId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/users/${userId}/disable`, null, { serverId });
    },

    enableUser: async (userId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/users/${userId}/enable`, null, { serverId });
    },

    // Admin only. Removes the account with its profiles, history, ratings and devices.
    deleteUser: async (userId: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/users/${userId}`, { serverId });
    },

    // Admin only. Signs the account out everywhere; 400 when shorter than 8 characters.
    setPassword: async (userId: string, newPassword: string, serverId?: string): Promise<void> => {
        await apiClient.put(`/users/${userId}/password`, { newPassword }, { serverId });
    },

    // Admin only. 409 when email isn't set up on the server.
    sendPasswordReset: async (userId: string, serverId?: string): Promise<void> => {
        await apiClient.post(`/users/${userId}/password-reset-email`, null, { serverId });
    },

    getPlayHistory: async (userId: string, profileId: string | null, page: number, pageSize: number, search: string, typeFilter: string, serverId?: string): Promise<{ data: UserProfileHistoryDto[], total: number }> => {
        const response = await apiClient.get<{ data: UserProfileHistoryDto[], total: number }>(`/users/${userId}/play-history`, {
            params: { profileId, page, pageSize, search, typeFilter },
            serverId
        });
        return response.data;
    },

    getUserAccountWithToken: async (baseUrl: string, token: string, userId: string): Promise<UserVM> => {
        const client = createDirectClient(baseUrl, token);
        const response = await client.get<UserVM>(`/users/${userId}`);
        return response.data;
    }
};
