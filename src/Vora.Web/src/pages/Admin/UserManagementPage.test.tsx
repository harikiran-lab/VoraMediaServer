import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { RouterProvider, createMemoryRouter, useLocation } from 'react-router-dom';
import UserManagementPage from './UserManagementPage';
import type { UserVM } from '../../api/Users/userService';
import type { LibrarySummary } from '../../api/Media/libraryService';
import type { ClientDeviceVM } from '../../api/Users/deviceService';
import type { AccessGrant, AccessTemplateVM, ApplyAccessTemplateResponse, SaveAccessTemplateRequest } from '../../api/Users/accessTemplateService';
import type { RequestApprovalMode } from '../../api/Discovery/requestApprovalService';

const mocks = vi.hoisted(() => {
    const alert = vi.fn();
    const confirm = vi.fn();
    return {
        getAllUsers: vi.fn<(serverId?: string) => Promise<UserVM[]>>(),
        disableUser: vi.fn<(userId: string, serverId?: string) => Promise<void>>(),
        enableUser: vi.fn<(userId: string, serverId?: string) => Promise<void>>(),
        deleteUser: vi.fn<(userId: string, serverId?: string) => Promise<void>>(),
        setPassword: vi.fn<(userId: string, newPassword: string, serverId?: string) => Promise<void>>(),
        sendPasswordReset: vi.fn<(userId: string, serverId?: string) => Promise<void>>(),
        getLibraries: vi.fn<(serverId?: string) => Promise<LibrarySummary[]>>(),
        getDevices: vi.fn<(serverId?: string) => Promise<ClientDeviceVM[]>>(),
        userIdForServer: vi.fn<(serverId?: string) => string | null>(),
        updateUserAccess: vi.fn<(userId: string, grant: AccessGrant, serverId?: string) => Promise<void>>(),
        listTemplates: vi.fn<(serverId?: string) => Promise<AccessTemplateVM[]>>(),
        createTemplate: vi.fn<(request: SaveAccessTemplateRequest, serverId?: string) => Promise<AccessTemplateVM>>(),
        updateTemplate: vi.fn<(id: string, request: SaveAccessTemplateRequest, serverId?: string) => Promise<AccessTemplateVM>>(),
        removeTemplate: vi.fn<(id: string, serverId?: string) => Promise<void>>(),
        applyTemplate: vi.fn<(id: string, userIds: string[], serverId?: string) => Promise<ApplyAccessTemplateResponse>>(),
        getApprovalSettings: vi.fn<(serverId?: string) => Promise<{ mode: RequestApprovalMode }>>(),
        alert,
        confirm,
        dialog: { alert, confirm, prompt: vi.fn() },
    };
});

vi.mock('../../api/Users/userService', () => ({
    userService: {
        getAllUsers: mocks.getAllUsers,
        disableUser: mocks.disableUser,
        enableUser: mocks.enableUser,
        deleteUser: mocks.deleteUser,
        setPassword: mocks.setPassword,
        sendPasswordReset: mocks.sendPasswordReset,
        updateUserAccess: mocks.updateUserAccess,
    },
}));
vi.mock('../../api/Users/accessTemplateService', () => ({
    accessTemplateService: {
        list: mocks.listTemplates,
        create: mocks.createTemplate,
        update: mocks.updateTemplate,
        remove: mocks.removeTemplate,
        apply: mocks.applyTemplate,
    },
}));
vi.mock('../../api/Media/libraryService', () => ({ libraryService: { getLibraries: mocks.getLibraries } }));
vi.mock('../../api/Iptv/iptvAdminService', () => ({ iptvAdminService: { getPlaylists: () => Promise.resolve([]) } }));
vi.mock('../../api/Users/deviceService', () => ({ deviceService: { getDevices: mocks.getDevices } }));
vi.mock('../../api/client', () => ({ userIdForServer: mocks.userIdForServer }));
vi.mock('../../api/Discovery/requestApprovalService', async importOriginal => {
    const actual = await importOriginal<typeof import('../../api/Discovery/requestApprovalService')>();
    return { ...actual, requestApprovalService: { ...actual.requestApprovalService, getSettings: mocks.getApprovalSettings } };
});
vi.mock('../../dialogs', () => ({ useDialog: () => mocks.dialog }));
vi.mock('../../components/Admin/Users/SignUpCard', () => ({ default: () => <div>Sign-up card</div> }));
vi.mock('../../components/Admin/Users/InvitationsPanel', () => ({ default: () => <div>Invitations panel</div> }));

const user = (id: string, displayName: string, overrides: Partial<UserVM> = {}): UserVM => ({
    id,
    email: `${displayName.toLowerCase()}@example.com`,
    displayName,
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
    isDisabled: false,
    profiles: [],
    ...overrides,
});

const template = (id: string, name: string, overrides: Partial<AccessTemplateVM> = {}): AccessTemplateVM => ({
    id,
    name,
    description: null,
    isDefault: false,
    createdAt: '2026-12-17T00:00:00Z',
    updatedAt: '2026-12-17T00:00:00Z',
    accountCount: 0,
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
    ...overrides,
});

const family = template('t-family', 'Family', { isDefault: true, accountCount: 1 });
const kids = template('t-kids', 'Kids', { hasAllLibraryAccess: false, allowedLibraryIds: ['lib-tv'] });

const me = user('me', 'Andy', { isAdmin: true });
const sam = user('u-sam', 'Sam', { hasAllLibraryAccess: false, allowedLibraryIds: ['lib-movies'], accessTemplateId: 't-family' });
const jo = user('u-jo', 'Jo', { isDisabled: true, disabledAt: '2026-12-01T00:00:00Z' });

const Where = () => <div data-testid="where">{useLocation().pathname}</div>;

const renderPage = (path: string) => {
    const router = createMemoryRouter(
        [{ path: '/admin/users/:tab?', element: <><UserManagementPage /><Where /></> }],
        { initialEntries: [path] }
    );
    render(<RouterProvider router={router} />);
};

const row = (name: string) => screen.getByRole('button', { name }).closest('tr') as HTMLElement;

describe('UserManagementPage', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(m => { if (typeof m === 'function') m.mockReset(); });
        mocks.getAllUsers.mockResolvedValue([me, sam, jo]);
        mocks.getLibraries.mockResolvedValue([
            { id: 'lib-movies', name: 'Movies', type: 'Movies', isBeingWatched: false },
            { id: 'lib-tv', name: 'TV', type: 'TvShows', isBeingWatched: false },
        ]);
        mocks.getDevices.mockResolvedValue([]);
        mocks.userIdForServer.mockReturnValue('me');
        mocks.confirm.mockResolvedValue(true);
        mocks.disableUser.mockResolvedValue(undefined);
        mocks.enableUser.mockResolvedValue(undefined);
        mocks.deleteUser.mockResolvedValue(undefined);
        mocks.updateUserAccess.mockResolvedValue(undefined);
        mocks.listTemplates.mockResolvedValue([family, kids]);
        mocks.applyTemplate.mockResolvedValue({ applied: 1, skippedAdmins: 0, notFound: 0 });
        mocks.updateTemplate.mockResolvedValue(family);
        mocks.createTemplate.mockResolvedValue(kids);
        mocks.removeTemplate.mockResolvedValue(undefined);
        mocks.getApprovalSettings.mockResolvedValue({ mode: 'Conditional' });
    });

    afterEach(() => cleanup());

    it('opens on the Accounts tab and lists every account in a table', async () => {
        renderPage('/admin/users');

        await waitFor(() => expect(screen.getByTestId('where')).toHaveTextContent('/admin/users/accounts'));
        expect(await screen.findByRole('button', { name: 'Sam' })).toBeInTheDocument();
        expect(within(row('Sam')).getByText('1 of 2')).toBeInTheDocument();
        expect(within(row('Jo')).getByText('Off')).toBeInTheDocument();
        expect(within(row('Andy')).getByText('You')).toBeInTheDocument();
        expect(screen.getByRole('status')).toHaveTextContent('3 accounts');
    });

    it('narrows the table as you search', async () => {
        renderPage('/admin/users/accounts');
        await screen.findByRole('button', { name: 'Sam' });

        fireEvent.change(screen.getByLabelText('Search'), { target: { value: 'sam' } });

        expect(screen.queryByRole('button', { name: 'Jo' })).not.toBeInTheDocument();
        expect(screen.getByRole('status')).toHaveTextContent('1 of 3 accounts');
    });

    it("never lets you select your own account for a bulk action", async () => {
        renderPage('/admin/users/accounts');
        await screen.findByRole('button', { name: 'Sam' });

        expect(screen.getByRole('checkbox', { name: 'Select Andy' })).toBeDisabled();
        fireEvent.click(screen.getByRole('checkbox', { name: 'Select every account shown' }));

        expect(screen.getByText('2 selected')).toBeInTheDocument();
    });

    it('turns off the selected accounts that are on, after asking', async () => {
        renderPage('/admin/users/accounts');
        await screen.findByRole('button', { name: 'Sam' });

        fireEvent.click(screen.getByRole('checkbox', { name: 'Select Sam' }));
        fireEvent.click(screen.getByRole('checkbox', { name: 'Select Jo' }));
        fireEvent.click(within(screen.getByRole('region', { name: 'Selected accounts' })).getByRole('button', { name: 'Turn off' }));

        await waitFor(() => expect(mocks.disableUser).toHaveBeenCalledWith('u-sam', undefined));
        expect(mocks.disableUser).toHaveBeenCalledTimes(1);
        expect(mocks.confirm).toHaveBeenCalledWith(expect.objectContaining({ tone: 'danger', title: 'Turn off Sam?' }));
    });

    it('deletes nothing when the question is cancelled', async () => {
        mocks.confirm.mockResolvedValue(false);
        renderPage('/admin/users/accounts');
        await screen.findByRole('button', { name: 'Sam' });

        fireEvent.click(screen.getByRole('checkbox', { name: 'Select Sam' }));
        fireEvent.click(within(screen.getByRole('region', { name: 'Selected accounts' })).getByRole('button', { name: 'Delete' }));

        await waitFor(() => expect(mocks.confirm).toHaveBeenCalled());
        expect(mocks.deleteUser).not.toHaveBeenCalled();
    });

    it('says which accounts failed in a bulk action', async () => {
        mocks.deleteUser.mockRejectedValueOnce(new Error('boom'));
        renderPage('/admin/users/accounts');
        await screen.findByRole('button', { name: 'Sam' });

        fireEvent.click(screen.getByRole('checkbox', { name: 'Select every account shown' }));
        fireEvent.click(within(screen.getByRole('region', { name: 'Selected accounts' })).getByRole('button', { name: 'Delete' }));

        await waitFor(() => expect(mocks.alert).toHaveBeenCalled());
        expect(mocks.deleteUser).toHaveBeenCalledTimes(2);
        expect(mocks.alert).toHaveBeenCalledWith(expect.objectContaining({ title: 'Some accounts were not deleted' }));
    });

    it('opens an account in the side panel with what it can reach', async () => {
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Sam' }));

        const panel = screen.getByRole('dialog', { name: 'Sam' });
        expect(within(panel).getByText('Movies')).toBeInTheDocument();
        expect(within(panel).getByRole('button', { name: 'Edit access' })).toBeInTheDocument();
    });

    it("says an account's requests are off while the server has requests disabled, whatever its own mode", async () => {
        mocks.getAllUsers.mockResolvedValue([me, { ...sam, canRequestMedia: true, requestApproval: 'Automatic' }]);
        mocks.getApprovalSettings.mockResolvedValue({ mode: 'Disabled' });
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Sam' }));

        const panel = screen.getByRole('dialog', { name: 'Sam' });
        expect(await within(panel).findByText('No, requests are off for the whole server')).toBeInTheDocument();
    });

    it("shows an account's own approval mode while the server sends requests", async () => {
        mocks.getAllUsers.mockResolvedValue([me, { ...sam, canRequestMedia: true, requestApproval: 'Automatic' }]);
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Sam' }));

        const panel = screen.getByRole('dialog', { name: 'Sam' });
        expect(await within(panel).findByText('Yes, approved automatically')).toBeInTheDocument();
    });

    it('lists the devices an account last signed in on', async () => {
        mocks.getDevices.mockResolvedValue([
            { id: 'd1', deviceId: 'x', clientName: 'Vora Android', deviceName: 'Living room Shield', nickname: '', deviceType: 'TV', lastIpAddress: '', operatingSystem: 'Android', location: '', lastUserId: 'u-sam', lastConnectedAt: '2026-12-16T10:00:00Z', isBlocked: false },
            { id: 'd2', deviceId: 'y', clientName: 'Vora Web', deviceName: 'Edge', nickname: '', deviceType: 'Browser', lastIpAddress: '', operatingSystem: 'Windows', location: '', lastUserId: 'me', lastConnectedAt: '2026-12-16T10:00:00Z', isBlocked: false },
        ]);
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Sam' }));
        const panel = screen.getByRole('dialog', { name: 'Sam' });

        fireEvent.click(within(panel).getByRole('button', { name: 'Devices' }));

        expect(await within(panel).findByText('Living room Shield')).toBeInTheDocument();
        expect(within(panel).queryByText('Edge')).not.toBeInTheDocument();
    });

    it('sets a new password from the panel', async () => {
        mocks.setPassword.mockResolvedValue(undefined);
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Sam' }));
        const panel = screen.getByRole('dialog', { name: 'Sam' });
        fireEvent.click(within(panel).getByRole('button', { name: 'Account' }));

        const setButton = within(panel).getByRole('button', { name: 'Set password' });
        fireEvent.change(within(panel).getByLabelText('New password'), { target: { value: 'short' } });
        expect(setButton).toBeDisabled();
        fireEvent.change(within(panel).getByLabelText('New password'), { target: { value: 'a-long-password' } });
        fireEvent.click(setButton);

        await waitFor(() => expect(mocks.setPassword).toHaveBeenCalledWith('u-sam', 'a-long-password', undefined));
        expect(await within(panel).findByRole('status')).toHaveTextContent('Password changed');
    });

    it('turns a turned-off account back on from the panel', async () => {
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Jo' }));
        const panel = screen.getByRole('dialog', { name: 'Jo' });
        fireEvent.click(within(panel).getByRole('button', { name: 'Account' }));

        fireEvent.click(within(panel).getByRole('button', { name: 'Turn on' }));

        await waitFor(() => expect(mocks.enableUser).toHaveBeenCalledWith('u-jo', undefined));
    });

    it("offers no turn off or delete on the admin's own account", async () => {
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Andy' }));
        const panel = screen.getByRole('dialog', { name: 'Andy' });
        fireEvent.click(within(panel).getByRole('button', { name: 'Account' }));

        expect(within(panel).queryByRole('button', { name: 'Turn off' })).not.toBeInTheDocument();
        expect(within(panel).queryByRole('button', { name: 'Delete account' })).not.toBeInTheDocument();
        expect(within(panel).getByText(/your own account/)).toBeInTheDocument();
    });

    it("names each member's template in the table, and none for an admin", async () => {
        renderPage('/admin/users/accounts');
        await screen.findByRole('button', { name: 'Sam' });

        expect(within(row('Sam')).getByText('Family')).toBeInTheDocument();
        expect(within(row('Jo')).getByText('Own access')).toBeInTheDocument();
        expect(within(row('Andy')).getByText('Full access')).toBeInTheDocument();
    });

    it('puts the selected members on a template after asking, leaving admins out', async () => {
        renderPage('/admin/users/accounts');
        await screen.findByRole('button', { name: 'Sam' });

        fireEvent.click(screen.getByRole('checkbox', { name: 'Select Sam' }));
        fireEvent.click(screen.getByRole('checkbox', { name: 'Select Jo' }));
        fireEvent.change(screen.getByRole('combobox', { name: 'Apply a template to the selected accounts' }), { target: { value: 't-kids' } });

        await waitFor(() => expect(mocks.applyTemplate).toHaveBeenCalledWith('t-kids', ['u-sam', 'u-jo'], undefined));
        expect(mocks.confirm).toHaveBeenCalledWith(expect.objectContaining({ title: 'Put 2 accounts on Kids?' }));
    });

    it('applies nothing when the question is cancelled', async () => {
        mocks.confirm.mockResolvedValue(false);
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Jo' }));
        const panel = screen.getByRole('dialog', { name: 'Jo' });

        fireEvent.change(within(panel).getByRole('combobox', { name: 'Put this account on a template' }), { target: { value: 't-kids' } });

        await waitFor(() => expect(mocks.confirm).toHaveBeenCalled());
        expect(mocks.applyTemplate).not.toHaveBeenCalled();
    });

    it("shows an account's template in its panel and moves it to another", async () => {
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Sam' }));
        const panel = screen.getByRole('dialog', { name: 'Sam' });

        expect(within(panel).getByText('Family')).toBeInTheDocument();
        fireEvent.change(within(panel).getByRole('combobox', { name: 'Put this account on a template' }), { target: { value: 't-kids' } });

        await waitFor(() => expect(mocks.applyTemplate).toHaveBeenCalledWith('t-kids', ['u-sam'], undefined));
    });

    it("saves an access edit as the account's own access", async () => {
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Sam' }));
        fireEvent.click(within(screen.getByRole('dialog', { name: 'Sam' })).getByRole('button', { name: 'Edit access' }));

        expect(screen.getByText(/gives it access of its own/)).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Save access levels' }));

        await waitFor(() => expect(mocks.updateUserAccess).toHaveBeenCalledWith('u-sam', expect.objectContaining({ hasAllLibraryAccess: false, allowedLibraryIds: ['lib-movies'] }), undefined));
    });

    it('takes Discover and the release calendar away from one account and saves both off', async () => {
        renderPage('/admin/users/accounts');
        fireEvent.click(await screen.findByRole('button', { name: 'Sam' }));
        fireEvent.click(within(screen.getByRole('dialog', { name: 'Sam' })).getByRole('button', { name: 'Edit access' }));

        fireEvent.click(screen.getByRole('tab', { name: 'Discover' }));
        expect(screen.getByRole('checkbox', { name: /Show Discover/ })).toBeChecked();
        fireEvent.click(screen.getByRole('checkbox', { name: /Show Discover/ }));
        fireEvent.click(screen.getByRole('checkbox', { name: /Show the release calendar/ }));
        fireEvent.click(screen.getByRole('button', { name: 'Save access levels' }));

        await waitFor(() => expect(mocks.updateUserAccess).toHaveBeenCalledWith('u-sam', expect.objectContaining({ canUseDiscover: false, canUseReleaseCalendar: false }), undefined));
    });

    it('lists the templates with the default first marked', async () => {
        renderPage('/admin/users/templates');

        const familyCard = await screen.findByRole('listitem', { name: 'Family' });
        expect(within(familyCard).getByText('Default for new accounts')).toBeInTheDocument();
        expect(within(familyCard).queryByRole('button', { name: 'Make default' })).not.toBeInTheDocument();
        expect(within(screen.getByRole('listitem', { name: 'Kids' })).getByText('1 of 2')).toBeInTheDocument();
    });

    it("opens the accounts on a template from the template's account count", async () => {
        renderPage('/admin/users/templates');

        fireEvent.click(within(await screen.findByRole('listitem', { name: 'Family' })).getByRole('button', { name: '1 account' }));

        await waitFor(() => expect(screen.getByTestId('where')).toHaveTextContent('/admin/users/accounts'));
        expect(await screen.findByRole('button', { name: 'Sam' })).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Jo' })).not.toBeInTheDocument();
        expect(screen.getByLabelText('Template')).toHaveValue('t-family');
    });

    it('makes a template the default, keeping the rest of it', async () => {
        renderPage('/admin/users/templates');

        fireEvent.click(within(await screen.findByRole('listitem', { name: 'Kids' })).getByRole('button', { name: 'Make default' }));

        await waitFor(() => expect(mocks.updateTemplate).toHaveBeenCalledWith('t-kids', expect.objectContaining({ name: 'Kids', isDefault: true, allowedLibraryIds: ['lib-tv'] }), undefined));
    });

    it('creates a template from the New template dialog', async () => {
        renderPage('/admin/users/templates');

        fireEvent.click(await screen.findByRole('button', { name: 'New template' }));
        fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Guests' } });
        fireEvent.click(screen.getByRole('button', { name: 'Create template' }));

        await waitFor(() => expect(mocks.createTemplate).toHaveBeenCalledWith(expect.objectContaining({ name: 'Guests', isDefault: false, canUseDiscover: true, canUseReleaseCalendar: true }), undefined));
    });

    it('deletes a template only after a warning that names what happens to its accounts', async () => {
        renderPage('/admin/users/templates');

        fireEvent.click(within(await screen.findByRole('listitem', { name: 'Family' })).getByRole('button', { name: 'Delete' }));

        await waitFor(() => expect(mocks.removeTemplate).toHaveBeenCalledWith('t-family', undefined));
        expect(mocks.confirm).toHaveBeenCalledWith(expect.objectContaining({ tone: 'danger', message: expect.stringContaining('The account on it keeps its access') }));
    });

    it('shows sign-up and invitations on their own tab', async () => {
        renderPage('/admin/users/sign-up');

        expect(await screen.findByText('Sign-up card')).toBeInTheDocument();
        expect(screen.getByText('Invitations panel')).toBeInTheDocument();
        expect(screen.queryByLabelText('Search')).not.toBeInTheDocument();
    });
});
