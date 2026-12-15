import PlayingBars from './PlayingBars';
import type { TrackMark } from '../../utils/trackMark';

export default function TrackNumber({ position, mark }: { position: number; mark: TrackMark | undefined }) {
    return mark ? <PlayingBars playing={mark === 'playing'} /> : <>{position}</>;
}
