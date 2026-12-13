import { resumeHereText } from '../../utils/musicResume';

// The line under the song a playlist stopped on: where picking it continues.
export default function ResumeHereLabel({ positionSeconds }: { positionSeconds: number }) {
    return (
        <span className="inline-flex shrink-0 items-center gap-1 text-xs font-semibold text-[var(--vora-accent-text)]">
            <svg className="h-3 w-3" fill="currentColor" viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5v14l11-7z" /></svg>
            {resumeHereText(positionSeconds)}
        </span>
    );
}
