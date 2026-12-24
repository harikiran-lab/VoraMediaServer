import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import type { IptvPlaylistVM } from '../../../api/Iptv/iptvAdminService';
import type { LibrarySummary } from '../../../api/Media/libraryService';
import type { AccountRequestApproval, RequestApprovalMode } from '../../../api/Discovery/requestApprovalService';
import type { AccessTemplateVM } from '../../../api/Users/accessTemplateService';
import { deviceService, type ClientDeviceVM } from '../../../api/Users/deviceService';
import type { UserProfileVM } from '../../../api/Users/profileService';
import { userService, type UserVM } from '../../../api/Users/userService';
import { resolveReason } from '../../../utils/apiError';
import FeatureTabs from '../Features/FeatureTabs';
import HealthBadge from '../Primitives/HealthBadge';
import { resolveAdminPath } from '../Shell/adminNavData';
import { templateOf } from './accessTemplates';
import { lastActiveLabel } from './accountFilters';
import { signInMethodsLine } from './signInMethods';

export type AccountPanelTab = 'access' | 'profiles' | 'devices' | 'account';

const TABS: { key: AccountPanelTab; label: string }[] = [
    { key: 'access', label: 'Access' },
    { key: 'profiles', label: 'Profiles' },
    { key: 'devices', label: 'Devices' },
    { key: 'account', label: 'Account' },
];

const MIN_PASSWORD_LENGTH = 8;

const REQUEST_APPROVAL_ROW: Record<AccountRequestApproval, string> = {
    ServerDefault: 'Yes, approved by the server default',
    Conditional: 'Yes, approved by your rules',
    Manual: 'Yes, you approve them',
    Automatic: 'Yes, approved automatically',
};

function requestsRow(user: UserVM, serverApprovalMode?: RequestApprovalMode | null) {
    if (!user.canRequestMedia) return 'No';
    if (serverApprovalMode === 'Disabled') return 'No, requests are off for the whole server';
    return REQUEST_APPROVAL_ROW[user.requestApproval];
}

interface AccountPanelProps {
    user: UserVM;
    libraries: LibrarySummary[];
    iptvPlaylists: IptvPlaylistVM[];
    templates: AccessTemplateVM[];
    serverId?: string;
    // The server's approval mode, once read: Disabled stops every account's requests.
    serverApprovalMode?: RequestApprovalMode | null;
    isSelf: boolean;
    busy: boolean;
    escapeCloses: boolean;
    onClose: () => void;
    onEditAccess: () => void;
    onApplyTemplate: (template: AccessTemplateVM) => Promise<void>;
    onShowtimes: (profile: UserProfileVM) => void;
    onClearHistory: (profile: UserProfileVM) => void;
    onTurnOff: () => Promise<void>;
    onTurnOn: () => Promise<void>;
    onDelete: () => Promise<void>;
}

function AccessRow({ label, value }: { label: string; value: string }) {
    return (
        <div className="flex gap-4 py-2.5 border-b border-[var(--vora-border-subtle)] last:border-b-0">
            <dt className="w-36 shrink-0 text-xs font-semibold text-[var(--vora-text-muted)]">{label}</dt>
            <dd className="text-sm text-[var(--vora-text-primary)] min-w-0">{value}</dd>
        </div>
    );
}

function formatQuota(bytes: number): string {
    if (bytes <= 0) return 'no limit';
    const gb = bytes / 1024 ** 3;
    return gb >= 1024 ? `${(gb / 1024).toFixed(1)} TB` : `${Math.round(gb)} GB`;
}

function AccessTab({ user, libraries, iptvPlaylists, templates, serverApprovalMode, busy, onEditAccess, onApplyTemplate }: Pick<AccountPanelProps, 'user' | 'libraries' | 'iptvPlaylists' | 'templates' | 'serverApprovalMode' | 'busy' | 'onEditAccess' | 'onApplyTemplate'>) {
    const template = templateOf(user, templates);
    const others = templates.filter(t => t.id !== template?.id);
    const libraryNames = libraries.filter(l => user.allowedLibraryIds.includes(l.id)).map(l => l.name);
    const playlistNames = iptvPlaylists.filter(p => user.allowedIptvPlaylistIds.includes(p.id)).map(p => p.name);
    const hasLiveTv = iptvPlaylists.length > 0;
    const liveTv = !hasLiveTv ? 'No channel lists on this server yet' : user.hasAllIptvAccess ? 'Every channel list' : playlistNames.length > 0 ? playlistNames.join(', ') : 'No';
    return (
        <div className="space-y-4">
            {templates.length > 0 && !user.isAdmin && (
                <div className="vora-card p-4 space-y-3">
                    <div>
                        <p className="text-xs font-semibold text-[var(--vora-text-muted)]">Access template</p>
                        <p className="text-sm text-[var(--vora-text-primary)]">
                            {template ? template.name : 'None. This account has access of its own.'}
                        </p>
                        {template && <p className="text-xs text-[var(--vora-text-muted)] mt-0.5">Changes to the template reach this account. Editing its access here takes it off the template.</p>}
                    </div>
                    {others.length > 0 && (
                        <select
                            aria-label="Put this account on a template"
                            value=""
                            disabled={busy}
                            onChange={e => { const next = others.find(t => t.id === e.target.value); if (next) void onApplyTemplate(next); }}
                            className="vora-input w-full cursor-pointer disabled:opacity-50"
                        >
                            <option value="" disabled>{template ? 'Move to another template…' : 'Put on a template…'}</option>
                            {others.map(t => <option key={t.id} value={t.id}>{t.name}</option>)}
                        </select>
                    )}
                </div>
            )}
            {user.isAdmin && <p className="text-sm text-[var(--vora-text-secondary)]">Admins always reach every library and channel list, so access templates leave admin accounts out.</p>}
            <dl className="vora-card px-4 py-1">
                <AccessRow label="Libraries" value={user.hasAllLibraryAccess ? 'All libraries, including new ones' : libraryNames.length > 0 ? libraryNames.join(', ') : 'None'} />
                <AccessRow label="Live TV" value={liveTv} />
                {hasLiveTv && <AccessRow label="Record (DVR)" value={user.canRecordLiveTv ? `Yes, ${formatQuota(user.dvrStorageQuotaBytes)}` : 'No'} />}
                {hasLiveTv && <AccessRow label="Pause live TV" value={user.canTimeshiftIptv ? 'Yes' : 'No'} />}
                <AccessRow label="Requests" value={requestsRow(user, serverApprovalMode)} />
                <AccessRow label="AI recommendations" value={user.enableAiRecommendations ? 'Yes' : 'No'} />
                <AccessRow label="Own podcast feeds" value={user.canAddCustomPodcastFeeds ? 'Yes' : 'No'} />
                <AccessRow label="Discover" value={user.isAdmin || user.canUseDiscover ? 'Yes' : 'No'} />
                <AccessRow label="Release calendar" value={user.isAdmin || user.canUseReleaseCalendar ? 'Yes' : 'No'} />
            </dl>
            <p className="text-xs text-[var(--vora-text-muted)]">A profile can be limited further, by ratings or a schedule, from that profile's own settings.</p>
            <button type="button" onClick={onEditAccess} className="vora-button-primary">Edit access</button>
        </div>
    );
}

function ProfilesTab({ user, serverId, onShowtimes, onClearHistory }: Pick<AccountPanelProps, 'user' | 'serverId' | 'onShowtimes' | 'onClearHistory'>) {
    if (user.profiles.length === 0) {
        return <p className="text-sm text-[var(--vora-text-muted)]">No profiles yet.</p>;
    }
    const smallButton = 'text-[11px] font-semibold px-2 py-1 rounded border border-[var(--vora-border-subtle)] text-[var(--vora-text-secondary)] hover:text-[var(--vora-text-primary)] hover:border-[var(--vora-accent-500)] cursor-pointer';
    return (
        <ul className="space-y-2">
            {user.profiles.map(profile => (
                <li key={profile.id} className="vora-card p-3 flex items-center gap-3 flex-wrap">
                    <div className="w-10 h-10 rounded-full bg-[var(--vora-bg-sunken)] overflow-hidden flex items-center justify-center text-[var(--vora-text-secondary)] font-bold shrink-0">
                        {profile.profileImageUrl
                            ? <img src={profile.profileImageUrl} alt="" className="w-full h-full object-cover" />
                            : profile.name.charAt(0).toUpperCase()}
                    </div>
                    <div className="min-w-0 flex-1">
                        <div className="flex items-center gap-2">
                            <span className="text-sm font-semibold text-[var(--vora-text-primary)] truncate">{profile.name}</span>
                            {profile.isAdmin && <HealthBadge tone="neutral" showDot={false}>Main</HealthBadge>}
                            {profile.hasPin && <HealthBadge tone="neutral" showDot={false}>PIN</HealthBadge>}
                        </div>
                        {profile.showtimesLocation && (
                            <p className="text-xs text-[var(--vora-text-muted)] truncate">Showtimes near {profile.showtimesLocation}</p>
                        )}
                    </div>
                    <div className="flex flex-wrap gap-1.5">
                        <Link
                            to={resolveAdminPath(`/admin/users/${profile.id}/client-settings`, serverId)}
                            title={`Change ${profile.name}'s playback, audio, subtitle and sort settings, and what each of its devices uses`}
                            className={smallButton}
                        >
                            Client settings
                        </Link>
                        <button type="button" onClick={() => onShowtimes(profile)} title="Set movie showtimes location" className={smallButton}>Showtimes</button>
                        <button
                            type="button"
                            onClick={() => onClearHistory(profile)}
                            title={`Clear ${profile.name}'s watch history and ratings`}
                            className={`${smallButton} hover:text-[var(--vora-danger-text)] hover:border-[var(--vora-danger-500)]`}
                        >
                            Clear history
                        </button>
                    </div>
                </li>
            ))}
        </ul>
    );
}

function DevicesTab({ user, serverId }: Pick<AccountPanelProps, 'user' | 'serverId'>) {
    const [devices, setDevices] = useState<ClientDeviceVM[] | null>(null);
    const [error, setError] = useState<string | null>(null);

    useEffect(() => {
        let cancelled = false;
        deviceService.getDevices(serverId)
            .then(all => {
                if (cancelled) return;
                setDevices(all
                    .filter(d => d.lastUserId === user.id)
                    .sort((a, b) => new Date(b.lastConnectedAt).getTime() - new Date(a.lastConnectedAt).getTime()));
            })
            .catch(err => { if (!cancelled) setError(resolveReason(err) ?? 'Could not load devices.'); });
        return () => { cancelled = true; };
    }, [serverId, user.id]);

    if (error) return <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{error}</p>;
    if (devices === null) return <div className="vora-skeleton h-24" />;

    return (
        <div className="space-y-3">
            {devices.length === 0 ? (
                <p className="text-sm text-[var(--vora-text-muted)]">No device has signed in to this account yet.</p>
            ) : (
                <ul className="vora-card divide-y divide-[var(--vora-border-subtle)]">
                    {devices.map(device => (
                        <li key={device.id} className="px-4 py-3 flex items-center gap-3">
                            <div className="min-w-0 flex-1">
                                <div className="flex items-center gap-2">
                                    <span className="text-sm font-semibold text-[var(--vora-text-primary)] truncate">{device.nickname.trim() || device.deviceName}</span>
                                    {device.isBlocked && <HealthBadge tone="error" showDot={false}>Blocked</HealthBadge>}
                                </div>
                                <p className="text-xs text-[var(--vora-text-muted)] truncate">
                                    {[device.clientName, device.operatingSystem, device.location].filter(Boolean).join(' · ')}
                                </p>
                            </div>
                            <span className="text-xs text-[var(--vora-text-secondary)] whitespace-nowrap" title={new Date(device.lastConnectedAt).toLocaleString()}>
                                {lastActiveLabel(device.lastConnectedAt)}
                            </span>
                        </li>
                    ))}
                </ul>
            )}
            <p className="text-xs text-[var(--vora-text-muted)]">
                Devices are listed by the account that last used them. Block or rename one on{' '}
                <Link to={resolveAdminPath('/admin/devices', serverId)} className="font-semibold text-[var(--vora-accent-text)] hover:underline">Authorized Devices</Link>.
            </p>
        </div>
    );
}

function AccountTab({ user, serverId, isSelf, busy, onTurnOff, onTurnOn, onDelete }: Pick<AccountPanelProps, 'user' | 'serverId' | 'isSelf' | 'busy' | 'onTurnOff' | 'onTurnOn' | 'onDelete'>) {
    const [password, setPassword] = useState('');
    const [saving, setSaving] = useState(false);
    const [status, setStatus] = useState<string | null>(null);
    const [error, setError] = useState<string | null>(null);

    const setNewPassword = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (password.length < MIN_PASSWORD_LENGTH) return;
        setSaving(true);
        setStatus(null);
        setError(null);
        try {
            await userService.setPassword(user.id, password, serverId);
            setPassword('');
            setStatus(`Password changed. ${user.displayName} is signed out everywhere and signs in with the new one.`);
        } catch (err) {
            setError(resolveReason(err) ?? 'Could not change the password.');
        } finally {
            setSaving(false);
        }
    };

    const sendReset = async () => {
        setSaving(true);
        setStatus(null);
        setError(null);
        try {
            await userService.sendPasswordReset(user.id, serverId);
            setStatus(`A reset link is on its way to ${user.email}.`);
        } catch (err) {
            setError(resolveReason(err) ?? 'Could not send the reset link.');
        } finally {
            setSaving(false);
        }
    };

    const sectionTitle = 'text-sm font-semibold text-[var(--vora-text-primary)]';
    const sectionText = 'text-xs text-[var(--vora-text-muted)] mt-0.5';

    return (
        <div className="space-y-6">
            <p className="text-xs text-[var(--vora-text-muted)]" data-testid="panel-sign-in-methods">{signInMethodsLine(user)}</p>

            <form onSubmit={setNewPassword} className="space-y-2">
                <div>
                    <h3 className={sectionTitle}>Set a new password</h3>
                    <p className={sectionText}>For when they've forgotten theirs. Every device signed in to the account is signed out.</p>
                </div>
                <div className="flex flex-wrap gap-2">
                    <input
                        type="text"
                        autoComplete="new-password"
                        aria-label="New password"
                        value={password}
                        onChange={e => setPassword(e.target.value)}
                        placeholder={`At least ${MIN_PASSWORD_LENGTH} characters`}
                        className="vora-input flex-1 min-w-[12rem]"
                    />
                    <button type="submit" disabled={saving || password.length < MIN_PASSWORD_LENGTH} className="vora-button-secondary disabled:opacity-50">Set password</button>
                </div>
            </form>

            <div className="space-y-2">
                <div>
                    <h3 className={sectionTitle}>Email a reset link</h3>
                    <p className={sectionText}>They choose a new password themselves. Needs email set up on this server.</p>
                </div>
                <button type="button" onClick={sendReset} disabled={saving} className="vora-button-secondary disabled:opacity-50">Send reset link</button>
            </div>

            {status && <p role="status" className="text-sm text-[var(--vora-success-text)]">{status}</p>}
            {error && <p role="alert" className="text-sm text-[var(--vora-danger-text)]">{error}</p>}

            {isSelf ? (
                <p className="text-xs text-[var(--vora-text-muted)] border-t border-[var(--vora-border-subtle)] pt-4">This is your own account, so it can't be turned off or deleted here.</p>
            ) : (
                <div className="space-y-4 border-t border-[var(--vora-border-subtle)] pt-4">
                    <div className="space-y-2">
                        <div>
                            <h3 className={sectionTitle}>{user.isDisabled ? 'Turn the account back on' : 'Turn off the account'}</h3>
                            <p className={sectionText}>
                                {user.isDisabled
                                    ? `Turned off${user.disabledAt ? ` on ${new Date(user.disabledAt).toLocaleDateString()}` : ''}. Turning it on lets them sign in again, with everything as they left it.`
                                    : 'They can no longer sign in, and every device signed in is signed out. Profiles, history and settings are kept.'}
                            </p>
                        </div>
                        <button
                            type="button"
                            disabled={busy}
                            onClick={() => { void (user.isDisabled ? onTurnOn() : onTurnOff()); }}
                            className="vora-button-secondary disabled:opacity-50"
                        >
                            {user.isDisabled ? 'Turn on' : 'Turn off'}
                        </button>
                    </div>
                    <div className="space-y-2">
                        <div>
                            <h3 className="text-sm font-semibold text-[var(--vora-danger-text)]">Delete the account</h3>
                            <p className={sectionText}>Removes the account and its profiles, watch history, ratings, playlists and devices. This can't be undone.</p>
                        </div>
                        <button type="button" disabled={busy} onClick={() => { void onDelete(); }} className="px-4 py-2 rounded-[var(--vora-radius-md)] text-sm font-semibold transition-colors cursor-pointer bg-[var(--vora-danger-soft)] text-[var(--vora-danger-text)] hover:bg-[var(--vora-danger-500)] hover:text-[var(--vora-bg-canvas)] focus-visible:bg-[var(--vora-danger-500)] focus-visible:text-[var(--vora-bg-canvas)] focus-visible:outline-none disabled:opacity-50 disabled:cursor-not-allowed">Delete account</button>
                    </div>
                </div>
            )}
        </div>
    );
}

// One account, opened from the accounts table: what it can reach, its profiles, the devices
// it signs in on, and what an admin can do to the account itself. A panel at the side keeps
// the table in view, so the next account is a click away.
export default function AccountPanel(props: AccountPanelProps) {
    const { user, isSelf, escapeCloses, onClose } = props;
    const [tab, setTab] = useState<AccountPanelTab>('access');

    useEffect(() => {
        if (!escapeCloses) return;
        const onKeyDown = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
        window.addEventListener('keydown', onKeyDown);
        return () => window.removeEventListener('keydown', onKeyDown);
    }, [escapeCloses, onClose]);

    return (
        <div className="fixed inset-0 z-[200] flex justify-end">
            <button type="button" aria-label="Close" tabIndex={-1} onClick={onClose} className="absolute inset-0 bg-[var(--vora-bg-overlay)] cursor-default" />
            <aside
                role="dialog"
                aria-modal="true"
                aria-label={user.displayName}
                className="relative h-full w-full max-w-[34rem] bg-[var(--vora-bg-surface)] border-l border-[var(--vora-border-subtle)] shadow-[var(--vora-shadow-overlay)] flex flex-col"
            >
                <header className="px-6 max-md:px-4 pt-5 pb-3 flex items-start gap-3">
                    <div className="w-11 h-11 rounded-full bg-[var(--vora-bg-sunken)] text-[var(--vora-text-secondary)] flex items-center justify-center font-bold shrink-0" aria-hidden="true">
                        {user.displayName.charAt(0).toUpperCase()}
                    </div>
                    <div className="min-w-0 flex-1">
                        <div className="flex items-center gap-2 flex-wrap">
                            <h2 className="text-lg font-semibold text-[var(--vora-text-primary)] truncate">{user.displayName}</h2>
                            {user.isAdmin && <HealthBadge tone="warn" showDot={false}>Admin</HealthBadge>}
                            {user.isDisabled && <HealthBadge tone="error" showDot={false}>Off</HealthBadge>}
                            {isSelf && <HealthBadge tone="neutral" showDot={false}>You</HealthBadge>}
                        </div>
                        <p className="text-sm text-[var(--vora-text-muted)] truncate">{user.email}</p>
                        <p className="text-xs text-[var(--vora-text-muted)]">Last active: {lastActiveLabel(user.lastActiveAt).toLowerCase()}</p>
                    </div>
                    <button type="button" onClick={onClose} aria-label="Close panel" className="p-1.5 rounded text-[var(--vora-text-muted)] hover:text-[var(--vora-text-primary)] cursor-pointer">
                        <svg className="w-5 h-5" fill="none" stroke="currentColor" strokeWidth={2} viewBox="0 0 24 24" aria-hidden="true"><path strokeLinecap="round" strokeLinejoin="round" d="M6 18L18 6M6 6l12 12" /></svg>
                    </button>
                </header>
                <FeatureTabs tabs={TABS} activeKey={tab} onChange={key => { const next = TABS.find(t => t.key === key); if (next) setTab(next.key); }} className="px-6 max-md:px-4" />
                <div className="flex-1 overflow-y-auto px-6 max-md:px-4 pb-5">
                    {tab === 'access' && <AccessTab {...props} />}
                    {tab === 'profiles' && <ProfilesTab {...props} />}
                    {tab === 'devices' && <DevicesTab {...props} />}
                    {tab === 'account' && <AccountTab {...props} />}
                </div>
            </aside>
        </div>
    );
}
