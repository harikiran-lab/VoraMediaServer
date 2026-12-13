import type { MusicSource } from '../../api/Music/musicService';
import { usePlayer } from '../../contexts/usePlayer';
import type { MusicResumePoint } from '../../hooks/useMusicResumePoint';
import { useNowPlaying } from '../../hooks/useNowPlaying';
import { listPlayState, resumeButtonText } from '../../utils/musicResume';

interface ListPlayButtonProps {
    source: MusicSource | undefined;
    resume?: MusicResumePoint | null;
    onPlay: () => void;
    onResume?: () => void;
    playLabel?: string;
    playTitle?: string;
    disabled?: boolean;
    className: string;
}

// The one main button at the top of a playlist, smart playlist, artist or mood
// page. Pause while the player plays from this list, Resume while it is paused
// on it or when the profile left the list part way, otherwise Play.
export default function ListPlayButton({ source, resume, onPlay, onResume, playLabel = 'Play', playTitle, disabled, className }: ListPlayButtonProps) {
    const { togglePlayPause } = usePlayer();
    const { fromSource, isPlaying } = useNowPlaying(source);
    const state = listPlayState(fromSource, isPlaying, !!resume && !!onResume);

    const onClick = () => {
        if (state === 'pause' || state === 'unpause') togglePlayPause();
        else if (state === 'resume' && onResume) onResume();
        else onPlay();
    };

    const label = state === 'pause' ? 'Pause' : state === 'play' ? playLabel : 'Resume';
    const title = state === 'resume' && resume ? resumeButtonText(resume) : state === 'play' ? playTitle : undefined;

    return (
        <button type="button" onClick={onClick} disabled={disabled} title={title} className={className}>
            {state === 'pause'
                ? <svg className="h-4 w-4 shrink-0" fill="currentColor" viewBox="0 0 24 24" aria-hidden="true"><path d="M6 5h4v14H6zM14 5h4v14h-4z" /></svg>
                : <svg className="h-4 w-4 shrink-0" fill="currentColor" viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5v14l11-7z" /></svg>}
            {label}
        </button>
    );
}
