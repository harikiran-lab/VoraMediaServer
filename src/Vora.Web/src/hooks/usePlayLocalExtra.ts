import { useCallback } from 'react';
import type { MediaExtra } from '../api/Media/mediaService';
import { streamingService } from '../api/Streaming/streamingService';
import { usePlayer } from '../contexts/usePlayer';

export function usePlayLocalExtra(serverId?: string): (extra: MediaExtra) => Promise<void> {
    const { playMedia } = usePlayer();

    return useCallback(async (extra: MediaExtra) => {
        try {
            const session = await streamingService.startExtraSession(extra.id, 0, serverId);
            playMedia({
                id: extra.id,
                title: extra.title,
                streamUrl: session.streamUrl,
                sessionId: session.sessionId,
                serverId,
                strategy: session.strategy,
                videoStrategy: session.videoStrategy,
                audioStrategy: session.audioStrategy,
                videoCodec: session.videoCodec,
                audioCodec: session.audioCodec,
                container: session.container,
                bandwidthKbps: session.bandwidthKbps,
                outputResolution: session.outputResolution,
                outputHdrType: session.outputHdrType,
                reasons: session.reasons,
                videoTrackId: session.videoTrackId,
                audioTrackId: session.audioTrackId,
                audioTrackPosition: session.audioTrackPosition,
                subtitleTrackId: session.subtitleTrackId,
                subtitleTrackPosition: session.subtitleTrackPosition,
                isExtra: true,
            });
        } catch (err) {
            console.error('Failed to start extra playback', err);
        }
    }, [playMedia, serverId]);
}
