import type { AccessGrant, AccessTemplateVM, SaveAccessTemplateRequest } from '../../../api/Users/accessTemplateService';
import type { LibrarySummary } from '../../../api/Media/libraryService';
import type { UserVM } from '../../../api/Users/userService';

// What a new account gets when no template applies: every library and channel list,
// Discover and the release calendar, nothing else. The server builds the same in AuthManager.BuildUser.
export const NEW_ACCOUNT_GRANT: AccessGrant = {
    hasAllLibraryAccess: true,
    allowedLibraryIds: [],
    hasAllIptvAccess: true,
    allowedIptvPlaylistIds: [],
    canRequestMedia: false,
    requestApproval: 'ServerDefault',
    enableAiRecommendations: false,
    canRecordLiveTv: false,
    dvrStorageQuotaBytes: 0,
    canTimeshiftIptv: false,
    canAddCustomPodcastFeeds: false,
    canUseDiscover: true,
    canUseReleaseCalendar: true,
};

export function grantOf(source: AccessGrant): AccessGrant {
    return {
        hasAllLibraryAccess: source.hasAllLibraryAccess,
        allowedLibraryIds: [...source.allowedLibraryIds],
        hasAllIptvAccess: source.hasAllIptvAccess,
        allowedIptvPlaylistIds: [...source.allowedIptvPlaylistIds],
        canRequestMedia: source.canRequestMedia,
        requestApproval: source.requestApproval,
        enableAiRecommendations: source.enableAiRecommendations,
        canRecordLiveTv: source.canRecordLiveTv,
        dvrStorageQuotaBytes: source.dvrStorageQuotaBytes,
        canTimeshiftIptv: source.canTimeshiftIptv,
        canAddCustomPodcastFeeds: source.canAddCustomPodcastFeeds,
        canUseDiscover: source.canUseDiscover,
        canUseReleaseCalendar: source.canUseReleaseCalendar,
    };
}

export function templateRequest(name: string, description: string, isDefault: boolean, grant: AccessGrant): SaveAccessTemplateRequest {
    const trimmed = description.trim();
    return { ...grantOf(grant), name: name.trim(), description: trimmed === '' ? null : trimmed, isDefault };
}

export function templateOf(user: UserVM, templates: AccessTemplateVM[]): AccessTemplateVM | null {
    if (!user.accessTemplateId) return null;
    return templates.find(t => t.id === user.accessTemplateId) ?? null;
}

export function defaultTemplate(templates: AccessTemplateVM[]): AccessTemplateVM | null {
    return templates.find(t => t.isDefault) ?? null;
}

export function initialTemplateId(templates: AccessTemplateVM[]): string {
    return defaultTemplate(templates)?.id ?? '';
}

// One line on what a person signing up, or added without a template picked, ends up with.
export function newAccountsLine(templates: AccessTemplateVM[]): string {
    const fallback = defaultTemplate(templates);
    return fallback
        ? `New accounts get the ${fallback.name} template.`
        : 'New accounts get every library and nothing else until you change their access.';
}

export function libraryLine(grant: AccessGrant, libraries: LibrarySummary[]): { text: string; title?: string } {
    if (grant.hasAllLibraryAccess) return { text: 'All libraries' };
    const names = libraries.filter(l => grant.allowedLibraryIds.includes(l.id)).map(l => l.name);
    if (names.length === 0) return { text: 'No libraries' };
    return { text: `${names.length} of ${libraries.length}`, title: names.join(', ') };
}
