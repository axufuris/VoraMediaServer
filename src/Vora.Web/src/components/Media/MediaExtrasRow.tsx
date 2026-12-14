import { useState } from 'react';
import type { MediaVideo, MediaExtra } from '../../api/Media/mediaService';
import { usePlayLocalExtra } from '../../hooks/usePlayLocalExtra';
import MediaRow, { MediaRowItem } from '../Client/Primitives/MediaRow';
import VideoCard from '../Client/Primitives/VideoCard';
import TrailerOverlay from '../Client/Primitives/TrailerOverlay';

interface Props {
    videos: MediaVideo[];
    extras?: MediaExtra[];
    serverId?: string;
}

function formatExtraType(type: string): string {
    return type.replace(/([a-z])([A-Z])/g, '$1 $2');
}

const FROM_THE_SHOW = 'From the show';

export default function MediaExtrasRow({ videos, extras = [], serverId }: Props) {
    const playLocalExtra = usePlayLocalExtra(serverId);
    const [playingVideo, setPlayingVideo] = useState<MediaVideo | null>(null);

    const hasContent = (videos && videos.length > 0) || (extras && extras.length > 0);
    if (!hasContent) return null;

    const extraTile = (extra: MediaExtra) => (
        <MediaRowItem key={extra.id}>
            <VideoCard
                title={extra.title}
                label={formatExtraType(extra.extraType)}
                caption={extra.fromShow ? FROM_THE_SHOW : null}
                imageUrl={extra.thumbnailUrl}
                onClick={() => playLocalExtra(extra)}
            />
        </MediaRowItem>
    );
    const videoTile = (video: MediaVideo) => (
        <MediaRowItem key={video.videoKey}>
            <VideoCard
                title={video.name ?? 'Video'}
                label={video.type}
                caption={video.fromShow ? FROM_THE_SHOW : null}
                imageUrl={video.site === 'YouTube' ? `https://img.youtube.com/vi/${video.videoKey}/hqdefault.jpg` : undefined}
                youTube={video.site === 'YouTube'}
                onClick={() => setPlayingVideo(video)}
            />
        </MediaRowItem>
    );

    // A season page's own files and links come first, then its show's.
    return (
        <>
            <MediaRow title="Extras" variant="section">
                {extras.filter(extra => !extra.fromShow).map(extraTile)}
                {videos.filter(video => !video.fromShow).map(videoTile)}
                {extras.filter(extra => extra.fromShow).map(extraTile)}
                {videos.filter(video => video.fromShow).map(videoTile)}
            </MediaRow>

            <TrailerOverlay
                trailer={playingVideo ? { name: playingVideo.name ?? 'Video', videoKey: playingVideo.videoKey, site: playingVideo.site } : null}
                onClose={() => setPlayingVideo(null)}
            />
        </>
    );
}
