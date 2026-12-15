import type { SmartListEntry } from '../../api/Collections/smartListService';
import { usePlayer } from '../../contexts/usePlayer';
import { useHideMusicResume } from '../../hooks/useHideMusicResume';
import { useResumeMusic } from '../../hooks/useResumeMusic';
import { resumeListOf, type ResumeList } from '../../utils/musicResume';
import { podcastPlayable } from '../../utils/playables';
import { episodeProgressPercent } from '../../utils/podcastProgress';
import MediaCard from '../Client/Primitives/MediaCard';
import PosterRemoveButton from '../Client/Primitives/PosterRemoveButton';

interface ContinueListeningTileProps {
    entry: SmartListEntry;
    serverId?: string;
    onOpenList: (kind: ResumeList, id: string) => void;
    onChanged: () => void;
}

export default function ContinueListeningTile({ entry, serverId, onOpenList, onChanged }: ContinueListeningTileProps) {
    const { playMedia } = usePlayer();
    const resumeMusic = useResumeMusic(serverId);
    const hide = useHideMusicResume(serverId);
    const caption = entry.subtitle ? [entry.subtitle] : [];
    const removeButton = (
        <PosterRemoveButton
            onClick={() => { void hide(entry).then(hidden => { if (hidden) onChanged(); }); }}
            title="Hide from Continue Listening"
        />
    );

    if (entry.kind === 'PodcastEpisode' && entry.podcastEpisode) {
        const episode = entry.podcastEpisode;
        return (
            <MediaCard
                title={entry.title}
                captionLines={caption}
                imageUrl={entry.imageUrl}
                uncachedImage
                shape="square"
                size="xs"
                progressPercent={episodeProgressPercent(episode)}
                onClick={() => playMedia(podcastPlayable(episode, serverId))}
                hoverBadge={removeButton}
            />
        );
    }

    const item = entry.kind === 'MusicResume' ? entry.musicResume : null;
    if (!item) return null;
    const list = resumeListOf(item);
    const continueListening = () => {
        resumeMusic(item)
            .then(started => { if (!started) onChanged(); })
            .catch(error => {
                console.error('Failed to continue listening', error);
                onChanged();
            });
    };

    return (
        <MediaCard
            title={entry.title}
            captionLines={caption}
            imageUrl={entry.imageUrl}
            mosaicUrls={item.artworkUrls}
            shape="square"
            size="xs"
            onClick={() => { if (list) onOpenList(list.kind, list.id); else continueListening(); }}
            onPlay={list ? continueListening : undefined}
            playLabel={list ? `Continue ${entry.title}` : undefined}
            hoverBadge={removeButton}
        />
    );
}
