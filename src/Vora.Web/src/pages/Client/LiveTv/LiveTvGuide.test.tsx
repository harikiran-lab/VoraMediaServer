import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import LiveTvGuide from './LiveTvGuide';
import type { IptvChannelVM } from '../../../api/Iptv/iptvAdminService';
import type { IptvProgramDto } from '../../../api/Iptv/iptvClientService';
import type { UseGuideDataResult } from './hooks/useGuideData';
import type { TaggedLiveTvSearchResult } from '../../../api/Discovery/searchService';
import { serverVault } from '../../../utils/serverVault';
import { StorageKeys } from '../../../utils/storageKeys';

const START = new Date('2026-09-24T20:00:00Z').getTime();

const channel = (id: string, name: string): IptvChannelVM => ({
    id, playlistId: 'p1', externalChannelId: id, name, streamUrl: `http://x/${id}`, isHiddenByAdmin: false, kind: 'Live',
} as IptvChannelVM);

const program = (channelId: string, startMs: number, endMs: number): IptvProgramDto => ({
    id: `${channelId}-${startMs}`, channelId, title: `${channelId} show`, contentRating: '',
    startTime: new Date(startMs).toISOString(), endTime: new Date(endMs).toISOString(),
});

// Module-level so every render sees the same references, as the real hook's
// state would — a fresh array per render would count as new guide data.
const channels = [channel('alpha', 'Alpha News'), channel('bravo', 'Bravo'), channel('charlie', 'Charlie')];
const guideData: Record<string, IptvProgramDto[]> = {
    alpha: [program('alpha', START - 30 * 60_000, START + 30_000)],
    bravo: [program('bravo', START - 30 * 60_000, START + 2 * 3600_000)],
    charlie: [program('charlie', START - 30 * 60_000, START + 2 * 3600_000), { ...program('charlie', START + 2 * 3600_000, START + 3 * 3600_000), title: 'charlie later' }],
};
const guide: UseGuideDataResult = {
    channels,
    guideData,
    recordingSessions: [],
    isLoading: false,
    prefs: { enabledProviders: [], hiddenChannels: [], favoriteChannels: [], regions: [], resolutions: [], hideEmpty: false },
    setPrefs: () => {},
    updatePrefs: () => {},
};

vi.mock('./hooks/useGuideData', () => ({ useGuideData: () => guide }));
const reminderMocks = vi.hoisted(() => {
    const add = vi.fn(() => Promise.resolve({}));
    const remove = vi.fn(() => Promise.resolve());
    return { add, remove, reminders: { reminderFor: () => undefined, add, remove } };
});
vi.mock('../../../hooks/useProgramReminders', () => ({ useProgramReminders: () => reminderMocks.reminders }));
vi.mock('../../../api/Users/userService', () => ({ userService: { getMyLiveTvPermissions: () => new Promise(() => { }), getUserAccount: () => new Promise(() => { }) } }));
vi.mock('../../../contexts/usePlayer', () => ({ usePlayer: () => ({ playMedia: vi.fn() }) }));
const searchMocks = vi.hoisted(() => ({ searchLiveTv: vi.fn<(query: string) => Promise<TaggedLiveTvSearchResult[]>>(() => Promise.resolve([])) }));
vi.mock('../../../api/Discovery/searchService', () => ({ searchService: { searchLiveTv: searchMocks.searchLiveTv } }));
vi.mock('../../../components/Search/useLiveTvSearchActions', () => ({
    useLiveTvSearchActions: () => ({
        play: vi.fn(), open: vi.fn(), canRecord: () => false, isScheduled: () => false,
        canRemind: () => true, hasReminder: () => false, toggleReminder: vi.fn(), modal: null,
    }),
}));
vi.mock('../../../dialogs', () => ({
    useDialog: () => ({ alert: () => Promise.resolve(), confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));

class NoopResizeObserver {
    observe() {}
    unobserve() {}
    disconnect() {}
}

const channelOrder = () => {
    const names = new Set(channels.map(c => c.name));
    return screen.getAllByRole('heading', { level: 3 }).map(h => h.textContent ?? '').filter(n => names.has(n));
};

describe('LiveTvGuide channel order', () => {
    beforeEach(() => {
        vi.useFakeTimers();
        vi.setSystemTime(START);
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);
    });

    afterEach(() => {
        vi.useRealTimers();
        vi.unstubAllGlobals();
    });

    // Alpha's programme ends 30 s in. Browsing must not see it drop down the
    // list on the next minute tick; it moves when the list is next rebuilt.
    it('does not reorder on the minute tick, only when the list is rebuilt', () => {
        render(<MemoryRouter><LiveTvGuide /></MemoryRouter>);
        expect(channelOrder()).toEqual(['Alpha News', 'Bravo', 'Charlie']);

        act(() => { vi.advanceTimersByTime(60_000); });
        expect(channelOrder()).toEqual(['Alpha News', 'Bravo', 'Charlie']);

        fireEvent.change(screen.getByPlaceholderText('Search channels and programmes...'), { target: { value: 'a' } });
        expect(channelOrder()).toEqual(['Bravo', 'Charlie', 'Alpha News']);
    });
});

describe('LiveTvGuide search', () => {
    beforeEach(() => {
        vi.useFakeTimers();
        vi.setSystemTime(START);
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);
        searchMocks.searchLiveTv.mockReset();
    });

    afterEach(() => {
        vi.useRealTimers();
        vi.unstubAllGlobals();
    });

    const typeInSearch = async (value: string) => {
        fireEvent.change(screen.getByPlaceholderText('Search channels and programmes...'), { target: { value } });
        await act(async () => { vi.advanceTimersByTime(300); });
        await act(async () => {});
    };

    it('lists guide programmes that match and keeps the channels that carry them', async () => {
        const arsenal = { ...program('charlie', START + 26 * 3600_000, START + 28 * 3600_000), title: 'Live Premier League', description: 'Arsenal v Chelsea' };
        searchMocks.searchLiveTv.mockResolvedValue([
            { channel: channels[2], program: arsenal, isLive: false, match: 'Program', recordingScheduled: false, serverId: 's1', serverName: 'Home' },
            { channel: channels[1], program: null, isLive: true, match: 'Channel', recordingScheduled: false, serverId: 's1', serverName: 'Home' },
        ]);
        render(<MemoryRouter><LiveTvGuide /></MemoryRouter>);

        await typeInSearch('  arsenal ');

        expect(searchMocks.searchLiveTv).toHaveBeenCalledTimes(1);
        expect(searchMocks.searchLiveTv.mock.calls[0][0]).toBe('arsenal');
        expect(screen.getByRole('heading', { name: 'Programmes' })).toBeTruthy();
        expect(screen.getByText('Live Premier League')).toBeTruthy();
        expect(channelOrder()).toEqual(['Charlie']);
    });

    it('filters channel names alone below three characters, without asking the server', async () => {
        render(<MemoryRouter><LiveTvGuide /></MemoryRouter>);

        await typeInSearch('br');

        expect(searchMocks.searchLiveTv).not.toHaveBeenCalled();
        expect(screen.queryByRole('heading', { name: 'Programmes' })).toBeNull();
        expect(channelOrder()).toEqual(['Bravo']);
    });
});

describe('LiveTvGuide recording on a second server', () => {
    const tokenFor = (claims: Record<string, string>) => `header.${btoa(JSON.stringify(claims))}.signature`;

    beforeEach(() => {
        vi.useFakeTimers();
        vi.setSystemTime(START);
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);
        localStorage.clear();
        localStorage.setItem(StorageKeys.profileToken, tokenFor({ sub: 'profile-1', canRecordLiveTv: 'False' }));
        serverVault.addOrUpdateServer({ id: 'second', name: 'Second', url: 'http://second', token: tokenFor({ sub: 'profile-2', canRecordLiveTv: 'True' }), profileId: 'profile-2', isAdmin: false });
    });

    afterEach(() => {
        vi.useRealTimers();
        vi.unstubAllGlobals();
        localStorage.clear();
    });

    const openProgram = (path: string) => {
        render(
            <MemoryRouter initialEntries={[path]}>
                <Routes>
                    <Route path="/livetv" element={<LiveTvGuide />} />
                    <Route path="/server/:serverId/livetv" element={<LiveTvGuide />} />
                </Routes>
            </MemoryRouter>,
        );
        fireEvent.contextMenu(screen.getByText('bravo show'));
    };

    it("offers recording when that server's profile may record", () => {
        openProgram('/server/second/livetv');

        expect(screen.getByRole('button', { name: /Record this episode/ })).toBeInTheDocument();
    });

    it('offers a reminder for a programme that starts later and none for one on now', () => {
        openProgram('/livetv');
        expect(screen.queryByRole('button', { name: /Remind me/ })).toBeNull();
        fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));

        fireEvent.contextMenu(screen.getByText('charlie later'));
        fireEvent.click(screen.getByRole('button', { name: /Remind me/ }));

        expect(reminderMocks.add).toHaveBeenCalledWith('charlie', `charlie-${START + 2 * 3600_000}`);
    });

    it('keeps the primary profile rights on the primary server', () => {
        openProgram('/livetv');

        expect(screen.getByRole('button', { name: /Play channel/ })).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: /Record this episode/ })).toBeNull();
    });
});
