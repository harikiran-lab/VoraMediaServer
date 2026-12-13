import type { MusicResumeItemVM } from '../../../../api/Music/musicService';
import MediaCard from '../../../../components/Client/Primitives/MediaCard';
import MediaRow, { MediaRowItem } from '../../../../components/Client/Primitives/MediaRow';
import PosterRemoveButton from '../../../../components/Client/Primitives/PosterRemoveButton';
import { resumeListOf, resumeTileArt, resumeTileKey, type ResumeList } from '../../../../utils/musicResume';

interface ContinueListeningRowProps {
    items: MusicResumeItemVM[];
    onResume: (item: MusicResumeItemVM) => void;
    onOpenList: (kind: ResumeList, id: string) => void;
    onHide: (item: MusicResumeItemVM) => void;
}

// Where each music queue the profile left off stopped, and each podcast
// episode left part way, which plays on from its place. A playlist or smart
// playlist opens on the song it stopped on, with a play button that continues
// it straight away; any other tile continues its queue at the song and place it
// stopped. The close button takes a tile off the row.
export default function ContinueListeningRow({ items, onResume, onOpenList, onHide }: ContinueListeningRowProps) {
    if (items.length === 0) return null;

    return (
        <MediaRow title="Continue Listening">
            {items.map(item => {
                const list = resumeListOf(item);
                const art = resumeTileArt(item);
                return (
                    <MediaRowItem key={resumeTileKey(item)}>
                        <MediaCard
                            title={item.title}
                            captionLines={item.subtitle ? [item.subtitle] : []}
                            imageUrl={art.imageUrl}
                            uncachedImage={art.uncachedImage}
                            progressPercent={art.progressPercent}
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
