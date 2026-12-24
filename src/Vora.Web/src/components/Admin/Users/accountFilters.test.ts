import { describe, expect, it } from 'vitest';
import type { UserProfileVM } from '../../../api/Users/profileService';
import type { UserVM } from '../../../api/Users/userService';
import { NO_FILTERS, featureLabels, filterAccounts, lastActiveLabel, signInOptions } from './accountFilters';

const profile = (name: string): UserProfileVM => ({ id: name, name } as UserProfileVM);

const user = (id: string, overrides: Partial<UserVM> = {}): UserVM => ({
    id,
    email: `${id}@example.com`,
    displayName: id,
    isAdmin: false,
    hasAllLibraryAccess: true,
    allowedLibraryIds: [],
    canRequestMedia: false,
    requestApproval: 'ServerDefault',
    enableAiRecommendations: false,
    emailNotifyOnRequestAvailable: false,
    hasAllIptvAccess: false,
    allowedIptvPlaylistIds: [],
    canRecordLiveTv: false,
    dvrStorageQuotaBytes: 0,
    canTimeshiftIptv: false,
    canAddCustomPodcastFeeds: false,
    canUseDiscover: true,
    canUseReleaseCalendar: true,
    hasPassword: true,
    signInProviders: [],
    profiles: [],
    ...overrides,
});

const ids = (users: UserVM[]) => users.map(u => u.id);

describe('filterAccounts', () => {
    const sam = user('Sam', { email: 'sam@home.net', profiles: [profile('Kids room')], lastActiveAt: '2026-12-10T10:00:00Z' });
    const alex = user('alex', { isAdmin: true, lastActiveAt: '2026-12-16T10:00:00Z' });
    const jo = user('Jo', { isDisabled: true, hasAllLibraryAccess: false, allowedLibraryIds: ['movies'], hasPassword: false, signInProviders: ['Authentik'] });
    const pat = user('Pat', { hasPassword: false, signInProviders: [] });
    const all = [sam, alex, jo, pat];

    it('sorts by name without regard to case, by default', () => {
        expect(ids(filterAccounts(all, NO_FILTERS))).toEqual(['alex', 'Jo', 'Pat', 'Sam']);
    });

    it('finds an account by its name, email or one of its profiles, every word', () => {
        expect(ids(filterAccounts(all, { ...NO_FILTERS, search: 'kids' }))).toEqual(['Sam']);
        expect(ids(filterAccounts(all, { ...NO_FILTERS, search: 'home.net' }))).toEqual(['Sam']);
        expect(ids(filterAccounts(all, { ...NO_FILTERS, search: 'sam room' }))).toEqual(['Sam']);
        expect(ids(filterAccounts(all, { ...NO_FILTERS, search: 'sam jo' }))).toEqual([]);
    });

    it('filters by role and by whether the account is turned off', () => {
        expect(ids(filterAccounts(all, { ...NO_FILTERS, role: 'admins' }))).toEqual(['alex']);
        expect(ids(filterAccounts(all, { ...NO_FILTERS, role: 'members' }))).toEqual(['Jo', 'Pat', 'Sam']);
        expect(ids(filterAccounts(all, { ...NO_FILTERS, status: 'off' }))).toEqual(['Jo']);
        expect(ids(filterAccounts(all, { ...NO_FILTERS, status: 'on' }))).toEqual(['alex', 'Pat', 'Sam']);
    });

    it('counts an account with every library as able to see any library', () => {
        expect(ids(filterAccounts(all, { ...NO_FILTERS, library: 'movies' }))).toEqual(['alex', 'Jo', 'Pat', 'Sam']);
        expect(ids(filterAccounts(all, { ...NO_FILTERS, library: 'music' }))).toEqual(['alex', 'Pat', 'Sam']);
    });

    it('filters by how the account signs in, including not yet', () => {
        expect(ids(filterAccounts(all, { ...NO_FILTERS, signIn: 'Authentik' }))).toEqual(['Jo']);
        expect(ids(filterAccounts(all, { ...NO_FILTERS, signIn: 'Password' }))).toEqual(['alex', 'Sam']);
        expect(ids(filterAccounts(all, { ...NO_FILTERS, signIn: 'none' }))).toEqual(['Pat']);
    });

    it('puts the most recently active first, and never-active accounts last by name', () => {
        expect(ids(filterAccounts(all, { ...NO_FILTERS, sort: 'lastActive' }))).toEqual(['alex', 'Sam', 'Jo', 'Pat']);
    });

    it('finds the accounts on a template, and the members on none', () => {
        const onKids = [user('Sam', { accessTemplateId: 't-kids' }), user('alex', { isAdmin: true }), user('Jo', { accessTemplateId: 't-family' }), user('Pat')];

        expect(ids(filterAccounts(onKids, { ...NO_FILTERS, template: 't-kids' }))).toEqual(['Sam']);
        expect(ids(filterAccounts(onKids, { ...NO_FILTERS, template: 'none' }))).toEqual(['Pat']);
        expect(ids(filterAccounts(onKids, NO_FILTERS))).toEqual(['alex', 'Jo', 'Pat', 'Sam']);
    });
});

describe('signInOptions', () => {
    it('lists Password first, then each provider once', () => {
        const users = [user('a', { signInProviders: ['Zitadel'] }), user('b', { hasPassword: false, signInProviders: ['Authentik', 'Zitadel'] })];
        expect(signInOptions(users)).toEqual(['Password', 'Authentik', 'Zitadel']);
    });
});

describe('lastActiveLabel', () => {
    const now = new Date(2026, 11, 17, 15, 0);

    it('reads as a day, not a time', () => {
        expect(lastActiveLabel(null, now)).toBe('Never');
        expect(lastActiveLabel(new Date(2026, 11, 17, 1, 0).toISOString(), now)).toBe('Today');
        expect(lastActiveLabel(new Date(2026, 11, 16, 23, 0).toISOString(), now)).toBe('Yesterday');
        expect(lastActiveLabel(new Date(2026, 11, 7, 12, 0).toISOString(), now)).toBe('10 days ago');
        expect(lastActiveLabel(new Date(2026, 8, 17, 12, 0).toISOString(), now)).toBe('3 months ago');
        expect(lastActiveLabel(new Date(2024, 11, 17, 12, 0).toISOString(), now)).toBe('2 years ago');
    });
});

describe('featureLabels', () => {
    it('names what an account can do beyond its libraries', () => {
        expect(featureLabels(user('a'), true)).toEqual([]);
        expect(featureLabels(user('b', { allowedIptvPlaylistIds: ['p'], canRecordLiveTv: true, canRequestMedia: true, requestApproval: 'Automatic', enableAiRecommendations: true }), true))
            .toEqual(['Live TV', 'DVR', 'Requests (auto-approved)', 'AI']);
    });

    it('names Discover and the release calendar only when the account has lost them', () => {
        expect(featureLabels(user('a', { canUseDiscover: false, canUseReleaseCalendar: false }), true)).toEqual(['No Discover', 'No calendar']);
        expect(featureLabels(user('b', { canUseReleaseCalendar: false }), true)).toEqual(['No calendar']);
    });

    it('leaves out Live TV and DVR on a server with no channel list', () => {
        expect(featureLabels(user('a', { hasAllIptvAccess: true, canRecordLiveTv: true, canRequestMedia: true }), false)).toEqual(['Requests']);
    });
});
