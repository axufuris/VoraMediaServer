import type { MusicSource } from '../../api/Music/musicService';
import { PauseIcon, PlayIcon } from '../Client/Primitives/ActionIcons';
import { usePlayer } from '../../contexts/usePlayer';
import type { MusicResumePoint } from '../../hooks/useMusicResumePoint';
import { useNowPlaying } from '../../hooks/useNowPlaying';
import { listPlayState, resumeButtonText } from '../../utils/musicResume';
import Button from '../Client/Primitives/Button';

interface ListPlayButtonProps {
    source: MusicSource | undefined;
    resume?: MusicResumePoint | null;
    onPlay: () => void;
    onResume?: () => void;
    playLabel?: string;
    playTitle?: string;
    disabled?: boolean;
    compact?: boolean;
}

// The one main button at the top of a playlist, smart playlist, artist or mood
// page. Pause while the player plays from this list, Resume while it is paused
// on it or when the profile left the list part way, otherwise Play.
export default function ListPlayButton({ source, resume, onPlay, onResume, playLabel = 'Play', playTitle, disabled, compact = false }: ListPlayButtonProps) {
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
        <Button type="button" variant="primary" size={compact ? 'xs' : 'sm'} onClick={onClick} disabled={disabled} title={title}>
            {state === 'pause' ? <PauseIcon size={16} /> : <PlayIcon size={16} />}
            {label}
        </Button>
    );
}
