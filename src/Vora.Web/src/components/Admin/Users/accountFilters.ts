import type { AccessGrant } from '../../../api/Users/accessTemplateService';
import type { UserVM } from '../../../api/Users/userService';
import { signInMethods } from './signInMethods';

export type RoleFilter = 'all' | 'admins' | 'members';
export type StatusFilter = 'all' | 'on' | 'off';
export type AccountSort = 'name' | 'lastActive' | 'email';

// The library filter is a library id, or 'all'. The sign-in filter is a method name as
// signInMethods gives it ('Password', a provider's name), 'none' for an account still
// waiting for its first provider sign-in, or 'all'. The template filter is a template id,
// 'none' for accounts on no template, or 'all'.
export interface AccountFilters {
    search: string;
    role: RoleFilter;
    status: StatusFilter;
    library: string;
    signIn: string;
    template: string;
    sort: AccountSort;
}

export const NO_FILTERS: AccountFilters = { search: '', role: 'all', status: 'all', library: 'all', signIn: 'all', template: 'all', sort: 'name' };

export function hasFilters(filters: AccountFilters): boolean {
    return filters.search.trim() !== '' || filters.role !== 'all' || filters.status !== 'all' || filters.library !== 'all' || filters.signIn !== 'all' || filters.template !== 'all';
}

function matchesTemplate(user: UserVM, template: string): boolean {
    if (template === 'all') return true;
    return template === 'none' ? !user.isAdmin && !user.accessTemplateId : user.accessTemplateId === template;
}

function matchesSearch(user: UserVM, term: string): boolean {
    if (term === '') return true;
    const haystack = [user.displayName, user.email, ...user.profiles.map(p => p.name)].join('\n').toLowerCase();
    return term.toLowerCase().split(/\s+/).every(word => haystack.includes(word));
}

function matchesSignIn(user: UserVM, signIn: string): boolean {
    if (signIn === 'all') return true;
    const methods = signInMethods(user);
    return signIn === 'none' ? methods.length === 0 : methods.includes(signIn);
}

export function canSeeLibrary(user: UserVM, libraryId: string): boolean {
    return user.hasAllLibraryAccess || user.allowedLibraryIds.includes(libraryId);
}

function compareText(a: string, b: string): number {
    return a.localeCompare(b, undefined, { sensitivity: 'base' });
}

function lastActiveTime(user: UserVM): number {
    return user.lastActiveAt ? new Date(user.lastActiveAt).getTime() : Number.NEGATIVE_INFINITY;
}

export function filterAccounts(users: UserVM[], filters: AccountFilters): UserVM[] {
    const term = filters.search.trim();
    const shown = users.filter(user =>
        matchesSearch(user, term)
        && (filters.role === 'all' || (filters.role === 'admins') === user.isAdmin)
        && (filters.status === 'all' || (filters.status === 'off') === (user.isDisabled ?? false))
        && (filters.library === 'all' || canSeeLibrary(user, filters.library))
        && matchesSignIn(user, filters.signIn)
        && matchesTemplate(user, filters.template));

    const byName = (a: UserVM, b: UserVM) => compareText(a.displayName, b.displayName) || compareText(a.email, b.email);
    const order: Record<AccountSort, (a: UserVM, b: UserVM) => number> = {
        name: byName,
        email: (a, b) => compareText(a.email, b.email),
        lastActive: (a, b) => (lastActiveTime(b) - lastActiveTime(a)) || byName(a, b),
    };
    return [...shown].sort(order[filters.sort]);
}

// Every sign-in method any account uses, Password first, for the sign-in filter.
export function signInOptions(users: UserVM[]): string[] {
    const providers = new Set<string>();
    let password = false;
    for (const user of users) {
        for (const method of signInMethods(user)) {
            if (method === 'Password') password = true;
            else providers.add(method);
        }
    }
    return [...(password ? ['Password'] : []), ...[...providers].sort(compareText)];
}

export function lastActiveLabel(value: string | null | undefined, now: Date = new Date()): string {
    if (!value) return 'Never';
    const then = new Date(value);
    const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
    const days = Math.round((startOfDay(now) - startOfDay(then)) / 86_400_000);
    if (days <= 0) return 'Today';
    if (days === 1) return 'Yesterday';
    if (days < 30) return `${days} days ago`;
    const months = Math.round(days / 30);
    if (months < 12) return months === 1 ? 'A month ago' : `${months} months ago`;
    const years = Math.round(days / 365);
    return years <= 1 ? 'A year ago' : `${years} years ago`;
}

// The features beyond libraries an account or template has, in a fixed order, for the
// table, the panel and the templates list. Live TV and DVR only count on a server with a
// channel list: every account starts with all of them, which means nothing until there is one.
export function featureLabels(grant: AccessGrant, hasLiveTv: boolean): string[] {
    const labels: string[] = [];
    if (hasLiveTv && (grant.hasAllIptvAccess || grant.allowedIptvPlaylistIds.length > 0)) labels.push('Live TV');
    if (hasLiveTv && grant.canRecordLiveTv) labels.push('DVR');
    if (grant.canRequestMedia) labels.push(requestFeatureLabel(grant.requestApproval));
    if (grant.enableAiRecommendations) labels.push('AI');
    if (grant.canAddCustomPodcastFeeds) labels.push('Podcast feeds');
    if (!grant.canUseDiscover) labels.push('No Discover');
    if (!grant.canUseReleaseCalendar) labels.push('No calendar');
    return labels;
}

function requestFeatureLabel(approval: AccessGrant['requestApproval']): string {
    switch (approval) {
        case 'Automatic': return 'Requests (auto-approved)';
        case 'Conditional': return 'Requests (rules)';
        case 'Manual': return 'Requests (you approve)';
        default: return 'Requests';
    }
}
