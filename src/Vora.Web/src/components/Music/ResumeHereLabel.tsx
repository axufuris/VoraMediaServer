import { resumeHereText } from '../../utils/musicResume';
import { PlayIcon } from '../Client/Primitives/ActionIcons';

// The line under the song a playlist stopped on: where picking it continues.
export default function ResumeHereLabel({ positionSeconds }: { positionSeconds: number }) {
    return (
        <span className="inline-flex shrink-0 items-center gap-1 text-xs font-semibold text-[var(--vora-accent-text)]">
            <PlayIcon size={12} />
            {resumeHereText(positionSeconds)}
        </span>
    );
}
