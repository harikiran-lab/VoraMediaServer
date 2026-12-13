import { useState } from 'react';
import type { MediaVideo, MediaExtra } from '../../api/Media/mediaService';
import { usePlayLocalExtra } from '../../hooks/usePlayLocalExtra';
import MediaRow, { MediaRowItem } from '../Client/Primitives/MediaRow';
import VideoCard from '../Client/Primitives/VideoCard';
import TrailerOverlay from '../Client/Primitives/TrailerOverlay';

interface Props {
    videos: MediaVideo[];
    extras?: MediaExtra[];
    serverId?: string;
}

function formatExtraType(type: string): string {
    return type.replace(/([a-z])([A-Z])/g, '$1 $2');
}

export default function MediaExtrasRow({ videos, extras = [], serverId }: Props) {
    const playLocalExtra = usePlayLocalExtra(serverId);
    const [playingVideo, setPlayingVideo] = useState<MediaVideo | null>(null);

    const hasContent = (videos && videos.length > 0) || (extras && extras.length > 0);
    if (!hasContent) return null;

    return (
        <>
            <MediaRow title="Extras" variant="section">
                {extras.map(extra => (
                    <MediaRowItem key={extra.id}>
                        <VideoCard
                            title={extra.title}
                            label={formatExtraType(extra.extraType)}
                            imageUrl={extra.thumbnailUrl}
                            onClick={() => { void playLocalExtra(extra); }}
                        />
                    </MediaRowItem>
                ))}

                {videos.map(video => (
                    <MediaRowItem key={video.videoKey}>
                        <VideoCard
                            title={video.name ?? 'Video'}
                            label={video.type}
                            imageUrl={video.site === 'YouTube' ? `https://img.youtube.com/vi/${video.videoKey}/hqdefault.jpg` : undefined}
                            onClick={() => setPlayingVideo(video)}
                        />
                    </MediaRowItem>
                ))}
            </MediaRow>

            <TrailerOverlay
                trailer={playingVideo ? { name: playingVideo.name ?? 'Video', videoKey: playingVideo.videoKey, site: playingVideo.site } : null}
                onClose={() => setPlayingVideo(null)}
            />
        </>
    );
}
