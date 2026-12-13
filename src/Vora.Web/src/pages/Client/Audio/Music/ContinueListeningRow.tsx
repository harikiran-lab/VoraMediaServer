import type { MusicResumeItemVM } from '../../../../api/Music/musicService';
import MediaCard from '../../../../components/Client/Primitives/MediaCard';
import MediaRow, { MediaRowItem } from '../../../../components/Client/Primitives/MediaRow';
import PosterRemoveButton from '../../../../components/Client/Primitives/PosterRemoveButton';
import { resumeListOf, type ResumeList } from '../../../../utils/musicResume';

interface ContinueListeningRowProps {
    items: MusicResumeItemVM[];
    onResume: (item: MusicResumeItemVM) => void;
    onOpenList: (kind: ResumeList, id: string) => void;
    onHide: (item: MusicResumeItemVM) => void;
}

// Where each music queue the profile left off stopped. A playlist or smart
// playlist opens on the song it stopped on, with a play button that continues
// it straight away; any other tile continues its queue at the song and place it
// stopped. The close button takes a tile off the row.
export default function ContinueListeningRow({ items, onResume, onOpenList, onHide }: ContinueListeningRowProps) {
    if (items.length === 0) return null;

    return (
        <MediaRow title="Continue Listening">
            {items.map(item => {
                const list = resumeListOf(item);
                return (
                    <MediaRowItem key={`${item.source}-${item.sourceId ?? item.id}`}>
                        <MediaCard
                            title={item.title}
                            captionLines={item.subtitle ? [item.subtitle] : []}
                            imageUrl={item.artworkUrl ?? undefined}
                            mosaicUrls={item.artworkUrls}
                            shape="square"
                            size="xs"
                            onClick={() => { if (list) onOpenList(list.kind, list.id); else onResume(item); }}
                            onPlay={list ? () => onResume(item) : undefined}
                            playLabel={list ? `Continue ${item.title}` : undefined}
                            hoverBadge={<PosterRemoveButton onClick={() => onHide(item)} title="Hide from Continue Listening" />}
                        />
                    </MediaRowItem>
                );
            })}
        </MediaRow>
    );
}
