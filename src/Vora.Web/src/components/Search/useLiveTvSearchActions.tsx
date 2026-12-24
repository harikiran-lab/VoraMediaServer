import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import type { TaggedLiveTvSearchResult } from '../../api/Discovery/searchService';
import { listedReminderIds, liveTvResultKey, searchReminderId } from '../../utils/liveTvSearchLabels';
import { dvrService } from '../../api/Iptv/dvrService';
import { featureFlagsService } from '../../api/System/featureFlagsService';
import { profileIdForServer } from '../../api/client';
import { fetchLivePermissions, readLivePermissions } from '../Player/useLivePermissions';
import { usePlayer } from '../../contexts/usePlayer';
import { useDialog } from '../../dialogs';
import { channelPlayable } from '../../utils/playables';
import { serverVault } from '../../utils/serverVault';
import { formatTime } from '../../utils/serverTime';
import GuideProgramModal from '../Iptv/GuideProgramModal';
import { programReminderService } from '../../api/Iptv/programReminderService';
import { reminderErrorMessage } from '../../utils/programReminders';
import { useSignalREvent, VORA_EVENTS } from '../../hooks/useSignalREvent';

async function canRecordOn(serverId: string): Promise<boolean> {
    const [permissions, flags] = await Promise.allSettled([
        fetchLivePermissions(serverId),
        featureFlagsService.getFeatureFlags(serverId),
    ]);
    const mayRecord = permissions.status === 'fulfilled' ? permissions.value.canRecord : readLivePermissions(serverId).canRecord;
    const dvrOn = flags.status === 'fulfilled' ? flags.value.dvr : true;
    return mayRecord && dvrOn;
}

export interface LiveTvSearchActions {
    play: (result: TaggedLiveTvSearchResult) => void;
    open: (result: TaggedLiveTvSearchResult) => void;
    canRecord: (result: TaggedLiveTvSearchResult) => boolean;
    isScheduled: (result: TaggedLiveTvSearchResult) => boolean;
    canRemind: (result: TaggedLiveTvSearchResult) => boolean;
    hasReminder: (result: TaggedLiveTvSearchResult) => boolean;
    toggleReminder: (result: TaggedLiveTvSearchResult) => Promise<void>;
    modal: ReactNode;
}

export function useLiveTvSearchActions(results: TaggedLiveTvSearchResult[]): LiveTvSearchActions {
    const { playMedia } = usePlayer();
    const dialog = useDialog();
    const [recordAllowed, setRecordAllowed] = useState<Record<string, boolean>>({});
    const [scheduledKeys, setScheduledKeys] = useState<Set<string>>(() => new Set());
    const [opened, setOpened] = useState<TaggedLiveTvSearchResult | null>(null);
    const [reminderIds, setReminderIds] = useState<Record<string, string | null>>({});
    const [listedReminders, setListedReminders] = useState<Record<string, Record<string, string>>>({});

    const reminderIdOf = useCallback(
        (result: TaggedLiveTvSearchResult): string | null => searchReminderId(result, reminderIds, listedReminders),
        [reminderIds, listedReminders],
    );

    const canRemind = useCallback((result: TaggedLiveTvSearchResult) => !result.isLive && !!result.program && result.program.title !== 'Restricted Content', []);

    const toggleReminder = useCallback(async (result: TaggedLiveTvSearchResult) => {
        const program = result.program;
        if (!program) return;
        const key = liveTvResultKey(result);
        const existing = reminderIdOf(result);
        try {
            if (existing) {
                await programReminderService.remove(existing, result.serverId);
                setReminderIds(prev => ({ ...prev, [key]: null }));
            } else {
                const saved = await programReminderService.add(result.channel.id, program.id, result.serverId);
                setReminderIds(prev => ({ ...prev, [key]: saved.id }));
            }
        } catch (error) {
            const status = (error as { response?: { status?: number } }).response?.status;
            await dialog.alert({ title: 'Reminder not saved', message: reminderErrorMessage(status) });
        }
    }, [reminderIdOf, dialog]);

    const serverIds = useMemo(() => [...new Set(results.map(r => r.serverId))].sort().join(','), [results]);

    useSignalREvent(VORA_EVENTS.ProgramRemindersUpdated, useCallback(() => {
        if (!serverIds) return;
        for (const id of serverIds.split(',')) {
            programReminderService.list(id)
                .then(list => {
                    setListedReminders(prev => ({ ...prev, [id]: listedReminderIds(id, list) }));
                    setReminderIds(prev => Object.fromEntries(Object.entries(prev).filter(([key]) => !key.startsWith(`${id}-`))));
                })
                .catch(error => console.warn('Could not load programme reminders', error));
        }
    }, [serverIds]));

    useEffect(() => {
        if (!serverIds) return;
        let cancelled = false;
        for (const id of serverIds.split(',')) {
            canRecordOn(id)
                .then(allowed => { if (!cancelled) setRecordAllowed(prev => (prev[id] === allowed ? prev : { ...prev, [id]: allowed })); })
                .catch(err => console.warn('Could not check recording permission', err));
        }
        return () => { cancelled = true; };
    }, [serverIds]);

    const play = useCallback((result: TaggedLiveTvSearchResult) => {
        const onNow = result.isLive ? result.program?.title : null;
        playMedia(channelPlayable(result.channel, onNow, result.serverId));
    }, [playMedia]);

    const open = useCallback((result: TaggedLiveTvSearchResult) => {
        if (!result.program) {
            play(result);
            return;
        }
        setOpened(result);
    }, [play]);

    const schedule = async (result: TaggedLiveTvSearchResult, isSeries: boolean, keepMaxEpisodes = 0) => {
        const program = result.program;
        if (!program) return;
        const profileId = profileIdForServer(result.serverId) ?? serverVault.getServer(result.serverId)?.profileId;
        if (!profileId) return;
        try {
            await dvrService.scheduleRecording(profileId, result.channel.id, program.title, program.id, isSeries, keepMaxEpisodes, result.serverId);
            setScheduledKeys(prev => new Set(prev).add(liveTvResultKey(result)));
            setOpened(null);
            await dialog.alert({ title: 'Recording scheduled', message: `${program.title} will be recorded.` });
        } catch (error) {
            const status = (error as { response?: { status?: number } }).response?.status;
            await dialog.alert(status === 403
                ? { title: 'Permission Denied', message: 'You do not have permission to record Live TV.' }
                : { title: 'Scheduling Failed', message: 'Failed to schedule recording. Tuner limits may be full or storage quota exceeded.' });
        }
    };

    const modal = opened?.program ? (
        <GuideProgramModal
            channel={opened.channel}
            program={opened.program}
            canRecord={recordAllowed[opened.serverId] ?? false}
            formatTimeRange={p => `${formatTime(p.startTime)} - ${formatTime(p.endTime)}`}
            onPlay={() => { play(opened); setOpened(null); }}
            onRecordEpisode={() => schedule(opened, false)}
            onRecordSeries={retention => schedule(opened, true, retention)}
            onCancel={() => setOpened(null)}
            reminderSet={!!reminderIdOf(opened)}
            onToggleReminder={canRemind(opened) ? () => { void toggleReminder(opened).then(() => setOpened(null)); } : undefined}
        />
    ) : null;

    return {
        play,
        open,
        canRecord: result => recordAllowed[result.serverId] ?? false,
        isScheduled: result => result.recordingScheduled || scheduledKeys.has(liveTvResultKey(result)),
        canRemind,
        hasReminder: result => !!reminderIdOf(result),
        toggleReminder,
        modal,
    };
}
