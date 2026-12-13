// The small equalizer beside the song the player holds: moving while it plays,
// still while it is paused.
export default function PlayingBars({ playing }: { playing: boolean }) {
    return (
        <span
            className="vora-playing-bars"
            data-playing={playing ? 'true' : 'false'}
            role="img"
            aria-label={playing ? 'Playing' : 'Paused'}
        >
            <span />
            <span />
            <span />
        </span>
    );
}
