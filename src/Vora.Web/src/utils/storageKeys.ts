export const StorageKeys = {
    deviceId: 'device_id',
    profileToken: 'profile_token',
    accountToken: 'account_token',
    userId: 'user_id',
    profileName: 'profile_name',
    isServerAdmin: 'is_server_admin',
    isProfileAdmin: 'is_profile_admin',
    autoLoginProfileId: 'auto_login_profile_id',
    iptvPrefs: (profileId: string, deviceId: string) => `iptv_prefs_${profileId}_${deviceId}`,
    playbackPrefs: (profileId: string, deviceId: string) => `playback_prefs_${profileId}_${deviceId}`,
    calendarViewMode: 'calendar_view_mode_v2',
    sidebarCollapsed: 'sidebar_collapsed',
    sidebarPinned: 'sidebar_pinned',
    trailerMuted: 'trailer_muted',
    desktopMpvNoticeDismissed: 'desktop_mpv_notice_dismissed',
    musicSubTab: 'music_sub_tab',
    playerVolume: 'player_volume',
    playerShuffle: 'player_shuffle',
    playerRepeat: 'player_repeat',
    nowPlayingLyrics: 'now_playing_lyrics',
    nowPlayingSynth: 'now_playing_synth',
    nowPlayingSynthStyle: 'now_playing_synth_style',
    nowPlayingSynthColors: 'now_playing_synth_colors',
} as const;

export const SessionKeys = {
    pendingServerUrl: 'pending_server_url',
    pendingUserToken: 'pending_user_token',
    musicNavState: 'music_nav_state',
    musicNavProfile: 'music_nav_profile',
    freshServerSetup: 'fresh_server_setup',
    setupGuidePrompted: (serverKey: string) => `setup_guide_prompted_${serverKey}`,
    newBuildReloadAt: 'new_build_reload_at',
    postSignInRedirect: 'post_sign_in_redirect',
} as const;

export interface JwtPayload {
    sub?: string;
    [key: string]: unknown;
}

export function decodeJwtPayload(token: string | null | undefined): JwtPayload | null {
    if (!token) return null;
    try {
        const parts = token.split('.');
        if (parts.length !== 3) return null;
        const padded = parts[1].replace(/-/g, '+').replace(/_/g, '/');
        const payload = JSON.parse(atob(padded));
        return payload as JwtPayload;
    } catch {
        return null;
    }
}

export function getProfileIdFromToken(token: string | null | undefined): string | null {
    const payload = decodeJwtPayload(token);
    return typeof payload?.sub === 'string' ? payload.sub : null;
}

export function isServerAdminToken(token: string | null | undefined): boolean {
    const claim = decodeJwtPayload(token)?.isAdmin;
    return claim === true || (typeof claim === 'string' && claim.toLowerCase() === 'true');
}

export function getAccountIdFromToken(token: string | null | undefined): string | null {
    const payload = decodeJwtPayload(token);
    return typeof payload?.accountId === 'string' && payload.accountId.length > 0 ? payload.accountId : null;
}
