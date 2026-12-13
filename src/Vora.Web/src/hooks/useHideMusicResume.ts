import { useCallback } from 'react';
import { musicService, type MusicResumeItemVM } from '../api/Music/musicService';
import { useDialog } from '../dialogs';

// The close button on a Continue Listening tile: asks first, as Continue
// Watching does, then takes that queue's point off. True once it is gone.
export function useHideMusicResume(serverId?: string) {
    const dialog = useDialog();

    return useCallback(async (item: MusicResumeItemVM): Promise<boolean> => {
        const ok = await dialog.confirm({
            title: 'Remove from Continue Listening?',
            message: `"${item.title}" will be removed from this list. You can still play it from your library.`,
            confirmText: 'Remove',
            cancelText: 'Cancel',
        });
        if (!ok) return false;
        try {
            await musicService.hideResume(item.source, item.sourceId, serverId);
            return true;
        } catch (error) {
            console.error('Failed to hide from Continue Listening', error);
            await dialog.alert({ title: 'Could not remove', message: 'Please try again.', tone: 'danger' });
            return false;
        }
    }, [dialog, serverId]);
}
