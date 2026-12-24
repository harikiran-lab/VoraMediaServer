import { apiClient } from '../client';
import type { AccountRequestApproval } from '../Discovery/requestApprovalService';

// What an account can reach, as an account, a template and the access editor hold it.
export interface AccessGrant {
    hasAllLibraryAccess: boolean;
    allowedLibraryIds: string[];
    hasAllIptvAccess: boolean;
    allowedIptvPlaylistIds: string[];
    canRequestMedia: boolean;
    requestApproval: AccountRequestApproval;
    enableAiRecommendations: boolean;
    canRecordLiveTv: boolean;
    dvrStorageQuotaBytes: number;
    canTimeshiftIptv: boolean;
    canAddCustomPodcastFeeds: boolean;
    canUseDiscover: boolean;
    canUseReleaseCalendar: boolean;
}

export interface AccessTemplateVM extends AccessGrant {
    id: string;
    name: string;
    description: string | null;
    isDefault: boolean;
    createdAt: string;
    updatedAt: string;
    accountCount: number;
}

export interface SaveAccessTemplateRequest extends AccessGrant {
    name: string;
    description: string | null;
    isDefault: boolean;
}

export interface ApplyAccessTemplateResponse {
    applied: number;
    skippedAdmins: number;
    notFound: number;
}

// Admin only. A template is a named set of access. New accounts take the default one
// (or the one picked in Add user or on an invitation); applying one to accounts copies
// its access to them and keeps them on it, so a later change to the template reaches
// them too. Editing an account's access by hand takes it off its template.
export const accessTemplateService = {
    list: async (serverId?: string): Promise<AccessTemplateVM[]> => {
        const response = await apiClient.get<AccessTemplateVM[]>('/access-templates', { serverId });
        return response.data;
    },
    create: async (request: SaveAccessTemplateRequest, serverId?: string): Promise<AccessTemplateVM> => {
        const response = await apiClient.post<AccessTemplateVM>('/access-templates', request, { serverId });
        return response.data;
    },
    update: async (id: string, request: SaveAccessTemplateRequest, serverId?: string): Promise<AccessTemplateVM> => {
        const response = await apiClient.put<AccessTemplateVM>(`/access-templates/${id}`, request, { serverId });
        return response.data;
    },
    remove: async (id: string, serverId?: string): Promise<void> => {
        await apiClient.delete(`/access-templates/${id}`, { serverId });
    },
    apply: async (id: string, userIds: string[], serverId?: string): Promise<ApplyAccessTemplateResponse> => {
        const response = await apiClient.post<ApplyAccessTemplateResponse>(`/access-templates/${id}/apply`, { userIds }, { serverId });
        return response.data;
    },
};
