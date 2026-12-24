import { useEffect, useState } from 'react';
import { userService } from '../../api/Users/userService';
import { tokenClaimsForServer, userIdForServer } from '../../api/client';
import { serverVault } from '../../utils/serverVault';
import { StorageKeys } from '../../utils/storageKeys';

export interface LivePermissions {
    canTimeshift: boolean;
    canRecord: boolean;
}

const truthy = (value: unknown) => value === true || value === 'True' || value === 'true' || value === '1' || value === 1;

const activeServerId = (): string | undefined => serverVault.getActiveServerId() || undefined;

export function readLivePermissions(serverId?: string): LivePermissions {
    const claims = tokenClaimsForServer(serverId ?? activeServerId());
    const isServerAdmin = claims && 'isAdmin' in claims
        ? truthy(claims.isAdmin)
        : localStorage.getItem(StorageKeys.isServerAdmin) === 'true';
    if (!claims) return { canTimeshift: isServerAdmin, canRecord: isServerAdmin };
    return {
        canTimeshift: isServerAdmin || truthy(claims.canTimeshiftIptv),
        canRecord: 'canRecordLiveTv' in claims ? truthy(claims.canRecordLiveTv) : isServerAdmin,
    };
}

async function fromAccount(serverId: string | undefined): Promise<LivePermissions> {
    const userId = userIdForServer(serverId);
    if (!userId) return readLivePermissions(serverId);
    const account = await userService.getUserAccount(userId, serverId);
    return {
        canTimeshift: !!account.canTimeshiftIptv || !!account.isAdmin,
        canRecord: !!account.canRecordLiveTv || !!account.isAdmin,
    };
}

export async function fetchLivePermissions(serverId?: string): Promise<LivePermissions> {
    const server = serverId ?? activeServerId();
    try {
        const permissions = await userService.getMyLiveTvPermissions(server);
        return { canTimeshift: !!permissions.canTimeshift, canRecord: !!permissions.canRecord };
    } catch {
        return fromAccount(server);
    }
}

export function useLivePermissions(refresh = true, serverId?: string): LivePermissions {
    const [permissions, setPermissions] = useState<LivePermissions>(() => readLivePermissions(serverId));

    useEffect(() => {
        if (!refresh) return;
        let cancelled = false;
        fetchLivePermissions(serverId)
            .then(p => { if (!cancelled) setPermissions(p); })
            .catch(err => console.warn('Failed to refresh live TV permissions', err));
        return () => { cancelled = true; };
    }, [refresh, serverId]);

    return permissions;
}
