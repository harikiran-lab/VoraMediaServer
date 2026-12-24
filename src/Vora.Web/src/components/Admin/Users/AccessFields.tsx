import { useState, type ReactNode } from 'react';
import type { AccessGrant } from '../../../api/Users/accessTemplateService';
import type { IptvPlaylistVM } from '../../../api/Iptv/iptvAdminService';
import type { LibrarySummary } from '../../../api/Media/libraryService';
import ProviderAccessList from '../../Common/ProviderAccessList';
import type { AccountRequestApproval, RequestApprovalMode } from '../../../api/Discovery/requestApprovalService';
import { ACCOUNT_APPROVAL_ORDER, ACCOUNT_APPROVAL_TEXT } from '../Requests/approvalText';

type AccessTab = 'libraries' | 'liveTv' | 'podcasts' | 'discover' | 'requests';

const TABS: { id: AccessTab; label: string }[] = [
    { id: 'libraries', label: 'Libraries' },
    { id: 'liveTv', label: 'Live TV' },
    { id: 'podcasts', label: 'Podcasts' },
    { id: 'discover', label: 'Discover' },
    { id: 'requests', label: 'Requests & AI' },
];

const GB = 1024 ** 3;

interface AccessFieldsProps {
    value: AccessGrant;
    onChange: (value: AccessGrant) => void;
    libraries: LibrarySummary[];
    iptvPlaylists: IptvPlaylistVM[];
    isAdmin?: boolean;
    requestRules?: ReactNode;
    // The server's approval mode, when known: Disabled stops this account's requests too.
    serverApprovalMode?: RequestApprovalMode;
}

function Checkbox({ checked, onChange, label, hint, disabled }: { checked: boolean; onChange: (v: boolean) => void; label: string; hint?: string; disabled?: boolean }) {
    return (
        <label className={`flex items-start gap-3 ${disabled ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'} select-none`}>
            <input
                type="checkbox"
                checked={checked}
                onChange={e => onChange(e.target.checked)}
                disabled={disabled}
                className="w-4 h-4 accent-[var(--vora-accent-500)] mt-0.5"
            />
            <span className="flex flex-col">
                <span className="text-sm font-medium text-[var(--vora-text-primary)]">{label}</span>
                {hint && <span className="text-xs text-[var(--vora-text-muted)] mt-0.5">{hint}</span>}
            </span>
        </label>
    );
}

const APPROVAL_HINTS: Record<AccountRequestApproval, string> = {
    ServerDefault: 'Follows the approval mode set under Request Queue → Approval rules.',
    Conditional: 'Requests that pass the approval rules are sent at once; the rest wait for you.',
    Manual: 'Every request from this account waits for you.',
    Automatic: 'Every request from this account is sent at once.',
};

const toggled = (list: string[], id: string) => list.includes(id) ? list.filter(x => x !== id) : [...list, id];

// What an account can reach, edited in five tabs. The same fields edit one account
// (UserAccessModal) and a template (AccessTemplateModal). An admin always has every
// library and channel list, timeshift, recording, their own podcast feeds, Discover
// and the release calendar.
export default function AccessFields({ value, onChange, libraries, iptvPlaylists, isAdmin = false, requestRules, serverApprovalMode }: AccessFieldsProps) {
    const [activeTab, setActiveTab] = useState<AccessTab>('libraries');
    const [quotaGb, setQuotaGb] = useState(() => value.dvrStorageQuotaBytes / GB || 0);
    const set = (change: Partial<AccessGrant>) => onChange({ ...value, ...change });

    return (
        <div>
            <div className="flex gap-2 mb-6 flex-wrap" role="tablist" aria-label="Access">
                {TABS.map(tab => {
                    const isActive = activeTab === tab.id;
                    return (
                        <button
                            key={tab.id}
                            type="button"
                            role="tab"
                            aria-selected={isActive}
                            onClick={() => setActiveTab(tab.id)}
                            className={`px-4 py-2 text-sm font-semibold rounded-[var(--vora-radius-md)] transition-colors cursor-pointer ${isActive ? 'bg-[var(--vora-accent-soft)] text-[var(--vora-accent-text)]' : 'bg-[var(--vora-bg-sunken)] text-[var(--vora-text-secondary)] hover:bg-[var(--vora-bg-raised)] hover:text-[var(--vora-text-primary)]'}`}
                            style={isActive ? { border: '1px solid var(--vora-accent-500)' } : { border: '1px solid var(--vora-border-subtle)' }}
                        >
                            {tab.label}
                        </button>
                    );
                })}
            </div>

            <div className="min-h-[280px]">
                {activeTab === 'libraries' && (
                    <>
                        <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">Libraries they can see</p>
                        <div className="flex gap-6 mb-4">
                            <label className={`flex items-center gap-2 ${isAdmin ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'}`}>
                                <input type="radio" checked={isAdmin || value.hasAllLibraryAccess} onChange={() => set({ hasAllLibraryAccess: true })} disabled={isAdmin} className="accent-[var(--vora-accent-500)]" />
                                <span className="text-sm text-[var(--vora-text-primary)]">All Libraries</span>
                            </label>
                            <label className={`flex items-center gap-2 ${isAdmin ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'}`}>
                                <input type="radio" checked={!isAdmin && !value.hasAllLibraryAccess} onChange={() => set({ hasAllLibraryAccess: false })} disabled={isAdmin} className="accent-[var(--vora-accent-500)]" />
                                <span className="text-sm text-[var(--vora-text-primary)]">Selected Libraries</span>
                            </label>
                        </div>

                        {!isAdmin && !value.hasAllLibraryAccess && (
                            <div className="bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-[var(--vora-radius-md)] p-3 space-y-2.5">
                                {libraries.length === 0 && <p className="text-sm text-[var(--vora-text-muted)]">No libraries yet.</p>}
                                {libraries.map(lib => (
                                    <label key={lib.id} className="flex items-center gap-3 cursor-pointer select-none">
                                        <input type="checkbox" checked={value.allowedLibraryIds.includes(lib.id)} onChange={() => set({ allowedLibraryIds: toggled(value.allowedLibraryIds, lib.id) })} className="w-4 h-4 accent-[var(--vora-accent-500)]" />
                                        <span className="text-sm font-medium text-[var(--vora-text-primary)]">{lib.name}</span>
                                    </label>
                                ))}
                            </div>
                        )}
                    </>
                )}

                {activeTab === 'liveTv' && (
                    <>
                        <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">Live TV & Radio providers they can see</p>
                        <div className="flex gap-6 mb-4">
                            <label className={`flex items-center gap-2 ${isAdmin ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'}`}>
                                <input type="radio" checked={isAdmin || value.hasAllIptvAccess} onChange={() => set({ hasAllIptvAccess: true })} disabled={isAdmin} className="accent-[var(--vora-accent-500)]" />
                                <span className="text-sm text-[var(--vora-text-primary)]">All Providers</span>
                            </label>
                            <label className={`flex items-center gap-2 ${isAdmin ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'}`}>
                                <input type="radio" checked={!isAdmin && !value.hasAllIptvAccess} onChange={() => set({ hasAllIptvAccess: false })} disabled={isAdmin} className="accent-[var(--vora-accent-500)]" />
                                <span className="text-sm text-[var(--vora-text-primary)]">Selected Providers</span>
                            </label>
                        </div>

                        {!isAdmin && !value.hasAllIptvAccess && (
                            <div className="bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] rounded-[var(--vora-radius-md)] p-3 mb-4">
                                <ProviderAccessList
                                    providers={iptvPlaylists}
                                    selectedIds={value.allowedIptvPlaylistIds}
                                    onToggle={id => set({ allowedIptvPlaylistIds: toggled(value.allowedIptvPlaylistIds, id) })}
                                />
                            </div>
                        )}

                        <div className="pt-5 border-t border-[var(--vora-border-subtle)]">
                            <Checkbox
                                checked={isAdmin || value.canTimeshiftIptv}
                                onChange={v => set({ canTimeshiftIptv: v })}
                                label={`Allow timeshift on IPTV streams${isAdmin ? ' (admins always have this)' : ''}`}
                                hint="When on, streams are buffered server-side so they can pause and seek backwards. When off, the channel plays live with no rewind — the server proxies the stream but doesn't transcode or buffer, which uses far less CPU and disk per active viewer."
                                disabled={isAdmin}
                            />
                        </div>

                        <div className="mt-5 pt-5 border-t border-[var(--vora-border-subtle)]">
                            <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">DVR</p>
                            <div className="space-y-4">
                                <Checkbox
                                    checked={isAdmin || value.canRecordLiveTv}
                                    onChange={v => set({ canRecordLiveTv: v })}
                                    label="Allow recording Live TV"
                                    disabled={isAdmin}
                                />
                                <div className="ml-7 flex items-center gap-4">
                                    <label htmlFor="access-dvr-quota" className="flex flex-col">
                                        <span className="text-sm font-semibold text-[var(--vora-text-primary)]">Storage quota (GB)</span>
                                        <span className="text-xs text-[var(--vora-text-muted)]">0 = unlimited</span>
                                    </label>
                                    <input
                                        id="access-dvr-quota"
                                        type="number"
                                        min={0}
                                        value={quotaGb}
                                        onChange={e => {
                                            const gb = Math.max(0, parseFloat(e.target.value) || 0);
                                            setQuotaGb(gb);
                                            set({ dvrStorageQuotaBytes: Math.round(gb * GB) });
                                        }}
                                        className="vora-input w-24 text-center font-semibold"
                                    />
                                </div>
                            </div>
                        </div>
                    </>
                )}

                {activeTab === 'podcasts' && (
                    <Checkbox
                        checked={isAdmin || value.canAddCustomPodcastFeeds}
                        onChange={v => set({ canAddCustomPodcastFeeds: v })}
                        label="Allow adding their own podcast feeds"
                        hint="When on, they can paste any RSS URL and use iTunes search to subscribe to podcasts. When off, they can only subscribe to shows in the server's curated catalog. An account's main profile can also restrict its other profiles from Account Settings."
                        disabled={isAdmin}
                    />
                )}

                {activeTab === 'discover' && (
                    <div className="space-y-4">
                        <Checkbox
                            checked={isAdmin || value.canUseDiscover}
                            onChange={v => set({ canUseDiscover: v })}
                            label="Show Discover"
                            hint="Trending, popular and upcoming titles from the discovery providers, including ones that aren't on this server. When off, every app hides Discover for this account."
                            disabled={isAdmin}
                        />
                        <Checkbox
                            checked={isAdmin || value.canUseReleaseCalendar}
                            onChange={v => set({ canUseReleaseCalendar: v })}
                            label="Show the release calendar"
                            hint="Upcoming movie and episode release dates. When off, every app hides the calendar for this account."
                            disabled={isAdmin}
                        />
                    </div>
                )}

                {activeTab === 'requests' && (
                    <>
                        <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">Request permissions</p>
                        <div className="space-y-4 mb-6">
                            <Checkbox
                                checked={value.canRequestMedia}
                                onChange={v => set({ canRequestMedia: v })}
                                label="Allow requesting media"
                            />
                            <div className={!value.canRequestMedia ? 'opacity-50' : ''}>
                                <label htmlFor="access-request-approval" className="block text-sm font-medium text-[var(--vora-text-primary)] mb-1.5">Approving their requests</label>
                                <select
                                    id="access-request-approval"
                                    value={value.requestApproval}
                                    onChange={e => set({ requestApproval: e.target.value as AccountRequestApproval })}
                                    disabled={!value.canRequestMedia}
                                    className="vora-input w-full max-w-xs"
                                >
                                    {ACCOUNT_APPROVAL_ORDER.map(option => (
                                        <option key={option} value={option}>{ACCOUNT_APPROVAL_TEXT[option]}</option>
                                    ))}
                                </select>
                                <p className="text-xs text-[var(--vora-text-muted)] mt-1.5">{APPROVAL_HINTS[value.requestApproval]}</p>
                                {serverApprovalMode === 'Disabled' && (
                                    <p role="note" className="text-xs text-[var(--vora-text-secondary)] mt-1.5">
                                        Requests are off for the whole server (Request Queue → Approval rules), so this account sends none until they are turned back on.
                                    </p>
                                )}
                            </div>
                            {value.canRequestMedia && requestRules}
                        </div>

                        <div className="pt-5 border-t border-[var(--vora-border-subtle)]">
                            <p className="text-xs font-bold uppercase tracking-widest text-[var(--vora-text-muted)] mb-3">AI Features</p>
                            <Checkbox
                                checked={value.enableAiRecommendations}
                                onChange={v => set({ enableAiRecommendations: v })}
                                label="Enable AI recommendations"
                            />
                        </div>
                    </>
                )}
            </div>
        </div>
    );
}
