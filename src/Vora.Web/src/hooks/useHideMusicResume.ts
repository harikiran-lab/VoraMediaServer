import { useCallback } from 'react';
import { musicService, type MusicResumeItemVM } from '../api/Music/musicService';
import { podcastService } from '../api/Podcasts/podcastService';
import { useDialog } from '../dialogs';

// The close button on a Continue Listening tile: asks first, as Continue
// Watching does, then takes that queue's point off. True once it is gone.
export function useHideMusicResume(serverId?: string) {
    const dialog = useDialog();

    return useCallback(async (item: MusicResumeItemVM): Promise<boolean> => {
        const ok = await dialog.confirm({
            title: 'Remove from Continue Listening?',
            message: item.podcastEpisode
                ? `"${item.title}" will be removed from this list until you play it again. You can still find it under Podcasts.`
                : `"${item.title}" will be removed from this list. You can still play it from your library.`,
            confirmText: 'Remove',
            cancelText: 'Cancel',
        });
        if (!ok) return false;
        try {
            if (item.podcastEpisode) await podcastService.hideFromContinueListening(item.podcastEpisode.id, serverId);
            else await musicService.hideResume(item.source, item.sourceId, serverId);
            return true;
        } catch (error) {
            console.error('Failed to hide from Continue Listening', error);
            await dialog.alert({ title: 'Could not remove', message: 'Please try again.', tone: 'danger' });
            return false;
        }
    }, [dialog, serverId]);
}
