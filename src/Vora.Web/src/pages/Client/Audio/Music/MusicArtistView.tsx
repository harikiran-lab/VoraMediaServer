import { type ArtistVM, type AlbumVM, type ArtistTrackVM, type MusicSource, type RadioSeed } from '../../../../api/Music/musicService';
import PopularitySourceMark from '../../../../components/Media/PopularitySourceMark';
import { popularitySourceName } from '../../../../components/Media/popularitySource';
import MusicTrackRow from './MusicTrackRow';
import { formatCompactCount } from '../../../../utils/compactCount';
import StarRating from '../../../../components/Client/Primitives/StarRating';
import { VoraRatingBadge } from '../../../../components/Client/Primitives/RatingBadge';
import RatedBadge from '../../../../components/Client/Primitives/RatedBadge';
import { type MusicNavState } from './musicNavState';
import { albumCover } from '../../../../utils/albumCover';
import { ShuffleIcon } from '../../../../components/Client/Primitives/ActionIcons';
import MediaGrid from '../../../../components/Client/Primitives/MediaGrid';
import MediaCard from '../../../../components/Client/Primitives/MediaCard';
import PopularityCount from '../../../../components/Media/PopularityCount';
import { albumCaption } from './musicCaptions';
import ArtistBiography from './ArtistBiography';
import ListPlayButton from '../../../../components/Music/ListPlayButton';
import type { MusicResumePoint } from '../../../../hooks/useMusicResumePoint';
import { useNowPlaying, useScrollToPlaying } from '../../../../hooks/useNowPlaying';

interface MusicArtistViewProps {
    isLoading: boolean;
    currentArtist: ArtistVM | null;
    albums: AlbumVM[];
    tags: string[];
    topTracks: ArtistTrackVM[];
    playArtistTrackList: (tracks: ArtistTrackVM[], startIndex: number, source?: MusicSource) => void;
    formatDuration: (seconds?: number) => string;
    similarArtists: ArtistVM[];
    coPlayedArtists: ArtistVM[];
    isServerAdmin: boolean;
    playArtist: (shuffle: boolean) => Promise<void>;
    startRadioFromSeed: (seed: RadioSeed) => Promise<void>;
    handleSetArtistRating: (artistId: string, next: number | null) => Promise<void>;
    onEditArtist: (artist: ArtistVM) => void;
    onEditAlbum: (album: AlbumVM) => void;
    updateNav: (next: MusicNavState) => void;
    currentArtistId: string | undefined;
    resume?: MusicResumePoint | null;
    onResume?: () => void;
}

export default function MusicArtistView({
    isLoading,
    currentArtist,
    albums,
    tags,
    topTracks,
    playArtistTrackList,
    formatDuration,
    similarArtists,
    coPlayedArtists,
    isServerAdmin,
    playArtist,
    startRadioFromSeed,
    handleSetArtistRating,
    onEditArtist,
    onEditAlbum,
    updateNav,
    currentArtistId,
    resume,
    onResume,
}: MusicArtistViewProps) {
    const source: MusicSource | undefined = currentArtist ? { type: 'Artist', id: currentArtist.id } : undefined;
    const nowPlaying = useNowPlaying(source);
    const scrollToPlaying = useScrollToPlaying(nowPlaying);
    return (
        <div data-music-list="">
            {currentArtist && (() => {
                // The header is a ~12:1 strip and no artwork is drawn that shape,
                // so nothing can fill it edge to edge without being wrecked.
                // object-cover scales an image to cover the WIDTH: a 1000x185
                // banner becomes 1820x337 inside a 208px-tall box, which crops
                // away two fifths of it and magnifies what is left by nearly
                // double. That is the giant faces.
                //
                // So the strip is built from two layers instead of one image
                // stretched across it.
                //
                //   ambient  - blurred and dimmed, fills the width. Cropping and
                //              magnifying are fine here because no detail is
                //              meant to survive; it is colour, not a picture.
                //   feature  - the banner at its natural aspect, height-fitted
                //              and anchored right, so it is never cropped and
                //              never enlarged past the height of the strip. It
                //              fades out to the left, where the content sits.
                const banner = currentArtist.bannerUrl;
                const ambient = currentArtist.backgroundUrl || currentArtist.bannerUrl;
                const titleImage = currentArtist.clearLogoUrl;
                const hasArtwork = !!currentArtist.artworkUrl;
                return (
                    <div data-music-list-header="" className="relative w-full rounded-lg overflow-hidden mb-6 border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] md:sticky md:top-0 md:z-20" style={{ minHeight: '13rem' }}>
                        {ambient ? (
                            <img src={ambient} alt="" aria-hidden="true" className="absolute inset-0 w-full h-full object-cover scale-110 blur-2xl opacity-40" />
                        ) : (
                            <div className="absolute inset-0 bg-gradient-to-br from-[var(--vora-bg-surface)] via-[var(--vora-bg-surface)] to-[var(--vora-bg-raised)]" />
                        )}
                        {banner && (
                            <img
                                src={banner}
                                alt=""
                                aria-hidden="true"
                                className="absolute inset-y-0 right-0 h-full w-auto max-w-full object-contain object-right"
                                style={{
                                    maskImage: 'linear-gradient(to right, transparent, var(--vora-bg-canvas) 35%)',
                                    WebkitMaskImage: 'linear-gradient(to right, transparent, var(--vora-bg-canvas) 35%)',
                                }}
                            />
                        )}
                        <div className="absolute inset-0 bg-gradient-to-t from-[var(--vora-bg-canvas)] via-[color-mix(in_srgb,var(--vora-bg-canvas)_55%,transparent)] to-[color-mix(in_srgb,var(--vora-bg-canvas)_20%,transparent)]" />
                        <div className="absolute inset-0 bg-gradient-to-r from-[color-mix(in_srgb,var(--vora-bg-canvas)_75%,transparent)] via-[color-mix(in_srgb,var(--vora-bg-canvas)_25%,transparent)] to-transparent" />

                        <div className="relative flex flex-col sm:flex-row items-stretch sm:items-end gap-4 p-5 sm:p-6 min-h-[13rem]">
                            {hasArtwork && (
                                <div className="w-28 h-28 sm:w-36 sm:h-36 rounded-full bg-[var(--vora-bg-canvas)] border border-[var(--vora-border-subtle)]/80 overflow-hidden shrink-0 shadow-[var(--vora-shadow-lg)] self-start sm:self-end">
                                    <img src={currentArtist.artworkUrl} alt={currentArtist.name} className="w-full h-full object-cover" />
                                </div>
                            )}
                            <div className="flex-1 min-w-0 flex flex-col justify-end gap-3">
                                <div>
                                    <div className="text-xs uppercase tracking-widest text-[var(--vora-text-secondary)] font-bold mb-1">Artist</div>
                                    {titleImage ? (
                                        // object-contain with a height cap, never
                                        // object-cover: a wordmark cropped to fill a
                                        // box loses the ends of the name, and the
                                        // name is the whole point of the image.
                                        <img
                                            src={titleImage}
                                            alt={currentArtist.name}
                                            className="max-h-16 sm:max-h-20 max-w-full w-auto object-contain object-left drop-shadow-[0_2px_6px_color-mix(in_srgb,var(--vora-bg-canvas)_80%,transparent)]"
                                        />
                                    ) : (
                                        <h2 className="text-3xl sm:text-4xl font-bold text-[var(--vora-text-primary)] drop-shadow-[0_2px_6px_color-mix(in_srgb,var(--vora-bg-canvas)_80%,transparent)] truncate">{currentArtist.name}</h2>
                                    )}
                                </div>
                                <div className="flex flex-wrap items-center gap-x-4 gap-y-1">
                                    {/* The world's figure, not this server's — labelled with
                                        where it comes from so it is not read as how much
                                        this household plays them. Absent until the first
                                        popularity refresh has reached this artist. */}
                                    {formatCompactCount(currentArtist.globalListeners) && (
                                        <span
                                            className="inline-flex items-center gap-1.5 text-xs"
                                            title={`${(currentArtist.globalListeners ?? 0).toLocaleString()} listeners on ${popularitySourceName(currentArtist.popularitySource)}`}
                                        >
                                            <PopularitySourceMark source={currentArtist.popularitySource} />
                                            <span className="font-semibold text-[var(--vora-text-primary)]">{formatCompactCount(currentArtist.globalListeners)}</span>
                                            <span className="sr-only">listeners</span>
                                        </span>
                                    )}
                                    <div className="flex items-center gap-2">
                                        <span className="text-[10px] font-bold uppercase tracking-widest text-[var(--vora-text-secondary)]">Your rating</span>
                                        <StarRating
                                            value={currentArtist.myRating ?? null}
                                            onChange={(next) => handleSetArtistRating(currentArtist.id, next)}
                                            showNumeric
                                        />
                                    </div>
                                    {currentArtist.serverAdminRating != null && !isServerAdmin && (
                                        <div className="flex items-center gap-2">
                                            <span className="text-[10px] font-bold uppercase tracking-widest text-[var(--vora-text-secondary)]">Server admin</span>
                                            <VoraRatingBadge value={currentArtist.serverAdminRating} label="Server admin's rating" />
                                        </div>
                                    )}
                                </div>
                                {tags.length > 0 && (
                                    <ul className="flex flex-wrap gap-1.5" aria-label="Tags">
                                        {tags.slice(0, 6).map(tag => (
                                            <li
                                                key={tag}
                                                className="rounded-full border border-[var(--vora-border-subtle)] px-2.5 py-0.5 text-xs capitalize text-[var(--vora-text-secondary)]"
                                            >
                                                {tag}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                                <div className="flex flex-wrap items-center gap-2">
                                    {albums.length > 0 && (
                                        <>
                                            <ListPlayButton
                                                source={source}
                                                resume={resume}
                                                onPlay={() => { void playArtist(false); }}
                                                onResume={onResume}
                                                playLabel="Play Artist"
                                                playTitle="Play every track from every album"
                                                className="text-sm px-4 py-2 bg-[var(--vora-accent-500)] hover:bg-[var(--vora-accent-hover)] text-[var(--vora-accent-contrast)] font-bold rounded transition-colors cursor-pointer flex items-center gap-2"
                                            />
                                            <button
                                                type="button"
                                                onClick={() => playArtist(true)}
                                                className="text-sm px-4 py-2 bg-[var(--vora-bg-sunken)] hover:bg-[var(--vora-bg-surface)] text-[var(--vora-text-primary)] hover:text-[var(--vora-text-primary)] rounded transition-colors cursor-pointer flex items-center gap-2 backdrop-blur-sm border border-[var(--vora-border-subtle)]/60"
                                                title="Shuffle every track from every album"
                                            >
                                                <ShuffleIcon size={16} />
                                                Shuffle Artist
                                            </button>
                                            <button
                                                type="button"
                                                onClick={() => startRadioFromSeed({ seedKind: 'Artist', seedArtistId: currentArtist.id })}
                                                className="text-sm px-4 py-2 bg-[var(--vora-bg-sunken)] hover:bg-[var(--vora-bg-surface)] text-[var(--vora-text-primary)] hover:text-[var(--vora-text-primary)] rounded transition-colors cursor-pointer flex items-center gap-2 backdrop-blur-sm border border-[var(--vora-border-subtle)]/60"
                                                title="Start an endless radio station seeded by this artist"
                                            >
                                                <svg className="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M9.348 14.652a3.75 3.75 0 010-5.304m5.304 0a3.75 3.75 0 010 5.304m-7.425 2.121a6.75 6.75 0 010-9.546m9.546 0a6.75 6.75 0 010 9.546M5.106 18.894c-3.808-3.807-3.808-9.98 0-13.788m13.788 0c3.808 3.807 3.808 9.98 0 13.788M12 12h.01" /></svg>
                                                Start Radio
                                            </button>
                                        </>
                                    )}
                                    {isServerAdmin && (
                                        <button
                                            type="button"
                                            onClick={() => onEditArtist(currentArtist)}
                                            className="text-xs px-3 py-1.5 bg-[var(--vora-bg-sunken)] hover:bg-[var(--vora-bg-surface)] text-[var(--vora-text-primary)] hover:text-[var(--vora-text-primary)] rounded transition-colors cursor-pointer flex items-center gap-1 backdrop-blur-sm border border-[var(--vora-border-subtle)]/60"
                                        >
                                            <svg className="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M15.232 5.232l3.536 3.536m-2.036-5.036a2.5 2.5 0 113.536 3.536L6.5 21.036H3v-3.572L16.732 3.732z" /></svg>
                                            Edit Artist
                                        </button>
                                    )}
                                </div>
                            </div>
                        </div>
                    </div>
                );
            })()}

            {/* A flat, immediately playable list is the most useful thing on an
                artist page, and every music app puts one here. Hidden entirely
                when empty rather than showing a placeholder — an artist with no
                tracks the profile may see has nothing to say about them. */}
            {topTracks.length > 0 && (
                <div className="mb-8">
                    <h3 className="text-lg font-bold text-[var(--vora-text-primary)] mb-3">Popular</h3>
                    <div className="space-y-1">
                        {topTracks.map((t, idx) => (
                            <MusicTrackRow
                                key={t.id}
                                track={t}
                                position={idx + 1}
                                onPlay={() => playArtistTrackList(topTracks, idx, source)}
                                formatDuration={formatDuration}
                                playing={t.id === nowPlaying.trackId ? { isPlaying: nowPlaying.isPlaying, rowRef: scrollToPlaying } : undefined}
                            />
                        ))}
                    </div>
                </div>
            )}

            {isLoading ? (
                <div className="text-[var(--vora-text-muted)] py-12 text-center">Loading albums...</div>
            ) : albums.length === 0 ? (
                <div className="text-[var(--vora-text-muted)] py-12 text-center">No albums for this artist.</div>
            ) : (
                <>
                    <MediaGrid size="xs">
                        {albums.map(album => {
                            const rating = album.myRating ?? album.serverAdminRating;
                            return (
                                <MediaCard
                                    key={album.id}
                                    item={albumCaption(album)}
                                    captionExtra={<PopularityCount value={album.globalPlays} source={album.popularitySource} unit="plays" />}
                                    imageUrl={albumCover(album)}
                                    shape="square"
                                    size="xs"
                                    fill
                                    onClick={() => updateNav({ view: 'album', artistId: currentArtistId, albumId: album.id })}
                                    bottomLeftBadge={rating != null ? (
                                        <RatedBadge
                                            value={rating}
                                            title={album.myRating != null ? `Your rating: ${Math.round(album.myRating)} of 10` : `Server admin rating: ${Math.round(rating)} of 10`}
                                        />
                                    ) : undefined}
                                    hoverBadge={isServerAdmin ? (
                                        <button
                                            type="button"
                                            onClick={(e) => { e.stopPropagation(); onEditAlbum(album); }}
                                            className="vora-icon-button cursor-pointer rounded p-1.5"
                                            style={{ background: 'var(--vora-bg-overlay)', color: 'var(--vora-text-secondary)' }}
                                            title="Edit album"
                                            aria-label={`Edit ${album.title}`}
                                        >
                                            <svg className="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24" aria-hidden="true"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M15.232 5.232l3.536 3.536m-2.036-5.036a2.5 2.5 0 113.536 3.536L6.5 21.036H3v-3.572L16.732 3.732z" /></svg>
                                        </button>
                                    ) : undefined}
                                />
                            );
                        })}
                    </MediaGrid>
                    {currentArtist?.biography && <ArtistBiography text={currentArtist.biography} source={currentArtist.biographySource} />}
                    {similarArtists.length > 0 && (
                        <div className="mt-10">
                            <h3 className="text-lg font-bold text-[var(--vora-text-primary)] mb-3">Fans Also Listen To</h3>
                            <div className="flex gap-4 overflow-x-auto pb-2 -mx-2 px-2">
                                {similarArtists.map(a => (
                                    <button
                                        key={a.id}
                                        type="button"
                                        onClick={() => updateNav({ view: 'artist', artistId: a.id })}
                                        className="w-28 sm:w-32 shrink-0 group text-left cursor-pointer"
                                        title={a.name}
                                    >
                                        <div className="w-full aspect-square rounded-full bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] group-hover:border-[var(--vora-accent-500)] transition-all overflow-hidden mb-2">
                                            {a.artworkUrl
                                                ? <img src={a.artworkUrl} alt="" className="w-full h-full object-cover" />
                                                : <div className="w-full h-full flex items-center justify-center text-[var(--vora-text-disabled)]"><svg className="w-10 h-10" fill="currentColor" viewBox="0 0 24 24"><path d="M12 12c2.21 0 4-1.79 4-4s-1.79-4-4-4-4 1.79-4 4 1.79 4 4 4zm0 2c-2.67 0-8 1.34-8 4v2h16v-2c0-2.66-5.33-4-8-4z" /></svg></div>}
                                        </div>
                                        <div className="text-sm font-bold text-[var(--vora-text-primary)] truncate text-center" title={a.name}>{a.name}</div>
                                    </button>
                                ))}
                            </div>
                        </div>
                    )}
                    {coPlayedArtists.length > 0 && (
                        <div className="mt-10">
                            <h3 className="text-lg font-bold text-[var(--vora-text-primary)] mb-1">Also Played Here</h3>
                            <p className="text-xs text-[var(--vora-text-muted)] mb-3">Played by the same listeners, across every profile on this server</p>
                            <div className="flex gap-4 overflow-x-auto pb-2 -mx-2 px-2">
                                {coPlayedArtists.map(a => (
                                    <button
                                        key={a.id}
                                        type="button"
                                        onClick={() => updateNav({ view: 'artist', artistId: a.id })}
                                        className="w-28 sm:w-32 shrink-0 group text-left cursor-pointer"
                                        title={a.name}
                                    >
                                        <div className="w-full aspect-square rounded-full bg-[var(--vora-bg-sunken)] border border-[var(--vora-border-subtle)] group-hover:border-[var(--vora-accent-500)] transition-all overflow-hidden mb-2">
                                            {a.artworkUrl
                                                ? <img src={a.artworkUrl} alt="" className="w-full h-full object-cover" />
                                                : <div className="w-full h-full flex items-center justify-center text-[var(--vora-text-disabled)]"><svg className="w-10 h-10" fill="currentColor" viewBox="0 0 24 24"><path d="M12 12c2.21 0 4-1.79 4-4s-1.79-4-4-4-4 1.79-4 4 1.79 4 4 4zm0 2c-2.67 0-8 1.34-8 4v2h16v-2c0-2.66-5.33-4-8-4z" /></svg></div>}
                                        </div>
                                        <div className="text-sm font-bold text-[var(--vora-text-primary)] truncate text-center" title={a.name}>{a.name}</div>
                                    </button>
                                ))}
                            </div>
                        </div>
                    )}
                </>
            )}
        </div>
    );
}
