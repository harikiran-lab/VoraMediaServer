import type { MediaCardImageFit } from '../components/Client/Primitives/MediaCard';

export interface ContinueWatchingArtItem {
    type: string;
    posterUrl?: string | null;
    backgroundUrl?: string | null;
    stillUrl?: string | null;
}

export interface ContinueWatchingArt {
    imageUrl: string | null;
    imageFit: MediaCardImageFit;
}

export function continueWatchingArt(item: ContinueWatchingArtItem): ContinueWatchingArt {
    const wide = item.type === 'Episode' ? (item.stillUrl || item.backgroundUrl) : item.backgroundUrl;
    if (wide) return { imageUrl: wide, imageFit: 'cover' };
    return { imageUrl: item.posterUrl || null, imageFit: 'contain' };
}
