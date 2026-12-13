import { afterEach, describe, expect, it, vi } from 'vitest';
import { sendWhileLeaving } from './client';
import { StorageKeys } from '../utils/storageKeys';

describe('a request sent as the page goes', () => {
    afterEach(() => {
        vi.unstubAllGlobals();
        localStorage.clear();
    });

    it('is a keepalive fetch carrying the token and the body', () => {
        const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 204 }));
        vi.stubGlobal('fetch', fetchMock);
        localStorage.setItem(StorageKeys.profileToken, 'tok');

        sendWhileLeaving('PUT', '/music/resume', { index: 2 });

        expect(fetchMock).toHaveBeenCalledTimes(1);
        const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
        expect(url).toMatch(/\/api\/music\/resume$/);
        expect(init.method).toBe('PUT');
        expect(init.keepalive).toBe(true);
        expect(init.body).toBe('{"index":2}');
        expect((init.headers as Record<string, string>).Authorization).toBe('Bearer tok');
    });
});
