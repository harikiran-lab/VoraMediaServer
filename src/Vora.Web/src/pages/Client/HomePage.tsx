import { useEffect, useState, useCallback, useMemo } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { smartListService, type SmartListClientDto } from '../../api/Collections/smartListService';
import { syncService, type ContinueWatchingItem } from '../../api/Media/syncService';
import { useSignalREvent } from '../../hooks/useSignalREvent';
import { useFeatureFlags } from '../../hooks/useFeatureFlags';
import ClientHomeCustomizeModal, { type HomeLayoutItem } from '../../components/Home/HomeCustomizeModal';
import SmartListRow from '../../components/Home/SmartListRow';
import { profileDeviceSettingsService } from '../../api/Users/profileDeviceSettingsService';
import { StorageKeys } from '../../utils/storageKeys';
import { profileIdForServer } from '../../api/client';
import Tabs from '../../components/Client/Primitives/Tabs';
import EmptyState from '../../components/Client/Primitives/EmptyState';
import PlaylistsPage from './Playlists/PlaylistsPage';
import CollectionsPage from './Collections/CollectionsPage';
import WatchlistPage from './WatchlistPage';
import RecommendationsPage from './RecommendationsPage';
import MediaRow, { MediaRowItem } from '../../components/Client/Primitives/MediaRow';
import MediaCard from '../../components/Client/Primitives/MediaCard';
import PosterRemoveButton from '../../components/Client/Primitives/PosterRemoveButton';
import { mediaPath } from '../../utils/mediaPath';
import { useDialog } from '../../dialogs';
import { mediaMenuTarget } from '../../components/Media/ItemMenu/mediaItemMenu';
import { useUnpinnedLibraryIds } from '../../layouts/sidebarItems';
import { continueWatchingArt } from '../../utils/continueWatchingArt';

type HomeTab = 'overview' | 'forYou' | 'watchlist' | 'collections' | 'playlists';

const HOME_TAB_STORAGE_KEY = 'home_active_tab';

const readSavedHomeTab = (): HomeTab => {
    const saved = sessionStorage.getItem(HOME_TAB_STORAGE_KEY);
    return saved === 'forYou' || saved === 'watchlist' || saved === 'collections' || saved === 'playlists' ? saved : 'overview';
};

function ContinueWatchingRow({ profileId, serverId }: { profileId: string, serverId?: string }) {
    const navigate = useNavigate();
    const dialog = useDialog();
    const [items, setItems] = useState<ContinueWatchingItem[]>([]);
    const [loading, setLoading] = useState(true);

    const fetchItems = useCallback(async (silent = false) => {
        try {
            const data = await syncService.getContinueWatching(profileId, serverId);
            setItems(data);
        } catch (error) {
            console.error('Failed to fetch continue watching items', error);
        } finally {
            if (!silent) setLoading(false);
        }
    }, [profileId, serverId]);

    useEffect(() => {
        fetchItems();
    }, [fetchItems]);

    useSignalREvent('UserMediaStateUpdated', useCallback(() => {
        fetchItems(true);
    }, [fetchItems]));

    const handleHide = async (item: ContinueWatchingItem) => {
        const isEpisode = item.type === 'Episode';
        const displayName = isEpisode ? (item.tvShowTitle ?? item.title) : item.title;
        const ok = await dialog.confirm({
            title: 'Remove from Continue Watching?',
            message: isEpisode
                ? `"${displayName}" will be removed from this list. You can still find it in your library.`
                : `"${displayName}" will be removed from this list. You can still resume it from its detail page.`,
            confirmText: 'Remove',
            cancelText: 'Cancel',
        });
        if (!ok) return;
        const hideId = isEpisode && item.tvShowId ? item.tvShowId : item.id;
        try {
            await syncService.hideFromContinueWatching(profileId, hideId, serverId);
            setItems(prev => prev.filter(i => i.id !== item.id));
        } catch (error) {
            console.error('Failed to hide item', error);
            await dialog.alert({ title: 'Could not remove', message: 'Please try again.', tone: 'danger' });
        }
    };

    if (loading) return <div className="vora-skeleton mx-8 mb-8 h-48" />;
    if (items.length === 0) return null;

    return (
        <MediaRow title="Continue Watching">
            {items.map(item => {
                const percent = item.resumePositionSeconds && item.durationSeconds
                    ? Math.min(100, Math.max(0, (item.resumePositionSeconds / item.durationSeconds) * 100))
                    : 0;
                const art = continueWatchingArt(item);
                return (
                    <MediaRowItem key={item.id}>
                        <MediaCard
                            item={{ ...item, wideTile: true }}
                            imageUrl={art.imageUrl}
                            imageFit={art.imageFit}
                            shape="still"
                            size="lg"
                            progressPercent={percent}
                            onClick={() => navigate(mediaPath(item, serverId))}
                            menu={mediaMenuTarget(item, serverId, { onChanged: () => fetchItems(true) })}
                            hoverBadge={<PosterRemoveButton onClick={() => handleHide(item)} title="Hide from Continue Watching" />}
                        />
                    </MediaRowItem>
                );
            })}
        </MediaRow>
    );
}

export default function HomePage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const flags = useFeatureFlags();
    const [lists, setLists] = useState<SmartListClientDto[]>([]);
    const [clientLayout, setClientLayout] = useState<HomeLayoutItem[]>([]);
    const [loading, setLoading] = useState(true);
    const [isCustomizeOpen, setIsCustomizeOpen] = useState(false);
    const [activeTab, setActiveTab] = useState<HomeTab>(readSavedHomeTab);
    const excludeLibraryIds = useUnpinnedLibraryIds(serverId);

    const handleTabChange = (tab: HomeTab) => {
        setActiveTab(tab);
        sessionStorage.setItem(HOME_TAB_STORAGE_KEY, tab);
    };

    const activeProfileId = profileIdForServer(serverId) ?? '';
    const deviceId = localStorage.getItem(StorageKeys.deviceId) || 'unknown';

    useSignalREvent('SmartListsUpdated', useCallback(() => {
        smartListService.getActiveLists(serverId).then(setLists).catch(console.error);
    }, [serverId]));

    useEffect(() => {
        const fetchData = async () => {
            try {
                const activeLists = await smartListService.getActiveLists(serverId);
                setLists(activeLists);

                let savedLayoutJson: string | null = null;
                if (activeProfileId && deviceId !== 'unknown') {
                    savedLayoutJson = await profileDeviceSettingsService.getHomeLayout(activeProfileId, deviceId, serverId);
                }

                if (!savedLayoutJson) {
                    const layoutKey = `client_home_layout_${activeProfileId}_${deviceId}`;
                    savedLayoutJson = localStorage.getItem(layoutKey);
                }

                if (savedLayoutJson) {
                    setClientLayout(JSON.parse(savedLayoutJson));
                }
            } catch (error) {
                console.error(error);
            } finally {
                setLoading(false);
            }
        };
        fetchData();
    }, [serverId, activeProfileId, deviceId]);

    const handleSaveLayout = async (newLayout: HomeLayoutItem[]) => {
        const layoutJson = JSON.stringify(newLayout);
        setClientLayout(newLayout);
        setIsCustomizeOpen(false);
        localStorage.setItem(`client_home_layout_${activeProfileId}_${deviceId}`, layoutJson);

        try {
            if (activeProfileId && deviceId !== 'unknown') {
                await profileDeviceSettingsService.saveHomeLayout(activeProfileId, deviceId, layoutJson, serverId);
            }
        } catch (error) {
            console.error('Failed to sync home layout to server', error);
        }
    };

    const displayLists = useMemo(() => {
        const base = [...lists].sort((a, b) => a.displayOrder - b.displayOrder);

        if (clientLayout.length === 0) {
            return base;
        }

        const prefById = new Map(clientLayout.map(p => [p.listId, p]));
        const withPref = base
            .filter(l => prefById.has(l.id))
            .sort((a, b) => {
                const pa = prefById.get(a.id);
                const pb = prefById.get(b.id);
                return (pa ? pa.orderIndex : 0) - (pb ? pb.orderIndex : 0);
            });
        const withoutPref = base.filter(l => !prefById.has(l.id));

        return [...withPref, ...withoutPref]
            .filter(l => {
                const pref = prefById.get(l.id);
                return pref ? pref.isEnabled : true;
            });
    }, [lists, clientLayout]);

    const customizeAction = (
        <button
            type="button"
            onClick={() => setIsCustomizeOpen(true)}
            className="vora-button-secondary cursor-pointer inline-flex items-center gap-2"
            aria-label="Customize"
        >
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75">
                <line x1="4" y1="21" x2="4" y2="14" />
                <line x1="4" y1="10" x2="4" y2="3" />
                <line x1="12" y1="21" x2="12" y2="12" />
                <line x1="12" y1="8" x2="12" y2="3" />
                <line x1="20" y1="21" x2="20" y2="16" />
                <line x1="20" y1="12" x2="20" y2="3" />
                <line x1="1" y1="14" x2="7" y2="14" />
                <line x1="9" y1="8" x2="15" y2="8" />
                <line x1="17" y1="16" x2="23" y2="16" />
            </svg>
            <span className="max-md:hidden">Customize</span>
        </button>
    );

    // Recommendations sit behind the For You feature, and /api/recommendations
    // is gated on it, so the tab has to disappear with the feature rather than
    // render a page that 403s.
    const tabDefinitions: { key: HomeTab; label: string }[] = [
        { key: 'overview', label: 'Home' },
        ...(flags.forYou ? [{ key: 'forYou' as HomeTab, label: 'For You' }] : []),
        { key: 'collections', label: 'Collections' },
        { key: 'watchlist', label: 'Watchlist' },
        { key: 'playlists', label: 'Playlists' },
    ];

    // A saved tab can name something no longer visible (the feature was turned
    // off since the last visit), so fall back rather than showing nothing.
    const effectiveTab: HomeTab = tabDefinitions.some(t => t.key === activeTab) ? activeTab : 'overview';

    const tabBar = (
        <div className="px-8 max-md:px-4 pt-4">
            <Tabs<HomeTab>
                tabs={tabDefinitions}
                active={effectiveTab}
                onChange={handleTabChange}
                actions={effectiveTab === 'overview' ? customizeAction : undefined}
            />
        </div>
    );

    if (effectiveTab !== 'overview') {
        return (
            <div className="min-h-full pb-20">
                {tabBar}
                {effectiveTab === 'forYou' && <RecommendationsPage />}
                {effectiveTab === 'collections' && <CollectionsPage />}
                {effectiveTab === 'watchlist' && <WatchlistPage embedded />}
                {effectiveTab === 'playlists' && <PlaylistsPage embedded />}
            </div>
        );
    }

    if (loading) {
        return (
            <div className="min-h-full pb-20">
                {tabBar}
                <div className="p-8 max-md:p-4">
                    <div className="vora-skeleton mb-8 h-24" />
                    <div className="vora-skeleton mb-8 h-48" />
                    <div className="vora-skeleton mb-8 h-48" />
                </div>
            </div>
        );
    }

    return (
        <>
            <ClientHomeCustomizeModal
                isOpen={isCustomizeOpen}
                onClose={() => setIsCustomizeOpen(false)}
                activeLists={lists}
                savedLayout={clientLayout}
                onSave={handleSaveLayout}
            />

            <div className="min-h-full pb-20">
                {tabBar}

                {lists.length === 0 ? (
                    <EmptyState
                        title="Your home screen is empty"
                        description="Create Smart Lists in Server Settings to populate rows on this page."
                        icon={(
                            <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5">
                                <rect x="3" y="3" width="18" height="18" rx="2" />
                                <path d="M3 9h18M9 21V9" />
                            </svg>
                        )}
                    />
                ) : (
                    <div className="space-y-10 pt-2">
                        {activeProfileId && <ContinueWatchingRow profileId={activeProfileId} serverId={serverId} />}
                        {displayLists.map(list => <SmartListRow key={list.id} list={list} serverId={serverId} excludeLibraryIds={excludeLibraryIds} />)}
                    </div>
                )}
            </div>
        </>
    );
}
