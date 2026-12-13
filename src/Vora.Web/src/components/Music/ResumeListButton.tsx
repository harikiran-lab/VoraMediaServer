import type { MusicResumePoint } from '../../hooks/useMusicResumePoint';
import { resumeButtonText } from '../../utils/musicResume';

// The header button on a playlist, smart playlist, artist or mood page that
// continues the queue the profile left there, at the song and place it stopped.
export default function ResumeListButton({ point, onResume }: { point: MusicResumePoint; onResume: () => void }) {
    return (
        <button
            type="button"
            onClick={onResume}
            title={`Resume ${point.trackTitle}`}
            className="vora-button-primary flex max-w-xs cursor-pointer items-center gap-2 rounded px-5 py-2 text-sm font-bold"
        >
            <svg className="h-4 w-4 shrink-0" fill="currentColor" viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5v14l11-7z" /></svg>
            <span className="truncate">{resumeButtonText(point)}</span>
        </button>
    );
}
