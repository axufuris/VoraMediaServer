import { useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { mediaService, type MediaItem } from '../../../api/Media/mediaService';
import { CheckIcon, PlayIcon, RestartIcon } from '../../../components/Client/Primitives/ActionIcons';
import Button from '../../../components/Client/Primitives/Button';
import DetailHero, { HeroChip, HeroCredits, HeroIconButton, HeroMoreButton, HeroProgress } from '../../../components/Client/Primitives/DetailHero';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import { videoTarget } from '../../../components/Downloads/downloadTargets';
import { useDownloadActions } from '../../../components/Downloads/useDownloadActions';
import { useDownloads } from '../../../components/Downloads/useDownloads';
import { usePlayer } from '../../../contexts/usePlayer';
import { useDialog } from '../../../dialogs';
import { renderNavIcon } from '../../../layouts/parts/navIcons';
import { isEpisodeState } from '../../../offline/downloadInfo';
import { timeLeftLabel } from '../../../utils/bookProgress';
import { formatRuntime } from '../../../utils/formatRuntime';
import { heroFactsLine, resolutionChipLabel } from '../../../utils/heroQualityChips';
import { savedVideoPlayable } from '../../../utils/playables';
import { seasonEpisodeLabel } from '../../../utils/seasonLabel';
import { yearOf } from '../../../utils/serverTime';

export default function SavedTitlePage() {
    const { serverId, id } = useParams<{ serverId?: string; id: string }>();
    const [media, setMedia] = useState<MediaItem | null>(null);
    const [failedId, setFailedId] = useState<string | null>(null);
    const [isStarting, setIsStarting] = useState(false);
    const { titles } = useDownloads();
    const { menuFor } = useDownloadActions(serverId);
    const { playMedia } = usePlayer();
    const dialog = useDialog();
    const saved = titles.find(({ info }) => info.id === id);

    useEffect(() => {
        if (!id) return;
        let current = true;
        mediaService.getMediaItem(id, serverId)
            .then(found => { if (current) setMedia(found); })
            .catch(error => {
                console.error('Failed to open a downloaded title', error);
                if (current) setFailedId(id);
            });
        return () => { current = false; };
    }, [id, serverId]);

    if (!saved || failedId === id) {
        return (
            <EmptyState
                icon={renderNavIcon('downloads', 'h-12 w-12')}
                title="This title isn't on this device"
                description="Connect to your server to open it, or choose one of your downloads."
            />
        );
    }
    if (!media || media.id !== id) return <div className="vora-skeleton m-8 h-96 max-md:m-4" />;

    const state = saved.state && isEpisodeState(saved.state) ? saved.state : null;
    const isWatched = state?.isFinished ?? false;
    const at = state && !isWatched ? state.positionSeconds : 0;
    const { lengthSeconds } = saved.info;
    const isEpisode = media.type === 'Episode' && Boolean(media.tvShowTitle);
    const facts = heroFactsLine({ year: yearOf(media.releaseDate), runtime: formatRuntime(media.durationMinutes), genres: media.genres });
    const resolution = resolutionChipLabel(media.mediaParts?.[0]?.resolution);
    const target = videoTarget(media);

    const play = async (startSeconds: number) => {
        setIsStarting(true);
        try {
            playMedia(await savedVideoPlayable(media, startSeconds, serverId));
        } catch (error) {
            console.error('Failed to play a downloaded video', error);
            await dialog.alert({ title: 'Could not play this video', message: 'Please try again.', tone: 'danger' });
        } finally {
            setIsStarting(false);
        }
    };

    const toggleWatched = async () => {
        try {
            await mediaService.markAsPlayed(media.id, !isWatched, serverId);
        } catch {
            await dialog.alert('Failed to update play state.');
        }
    };

    return (
        <div className="relative min-h-full pb-20">
            <DetailHero
                backdropSrc={media.backgroundUrl || media.posterUrl}
                transitionKey={media.id}
                posterSrc={media.posterUrl}
                posterShape={isEpisode || media.isHomeVideo ? 'still' : 'poster'}
                title={isEpisode ? media.tvShowTitle ?? media.title : media.title}
                titleSuffix={isEpisode && media.seasonNumber != null && media.episodeNumber != null
                    ? seasonEpisodeLabel(media.seasonNumber, media.episodeNumber, { endEpisodeNumber: media.endEpisodeNumber })
                    : undefined}
                subtitle={isEpisode ? media.title : undefined}
                chips={facts || media.contentRating || resolution ? (
                    <>
                        {facts && <span className="text-sm text-[var(--vora-text-secondary)]">{facts}</span>}
                        {media.contentRating && <HeroChip>{media.contentRating}</HeroChip>}
                        {resolution && <HeroChip tone="accent">{resolution}</HeroChip>}
                    </>
                ) : undefined}
                credits={<HeroCredits directors={media.directors} studios={media.studios} />}
                notice={at > 0 && lengthSeconds > 0
                    ? <HeroProgress percent={(at / lengthSeconds) * 100}>{timeLeftLabel(lengthSeconds - at)}</HeroProgress>
                    : undefined}
                overview={media.overview}
                actions={
                    <>
                        <Button type="button" variant="primary" size="lg" disabled={isStarting} onClick={() => { void play(at); }}>
                            <PlayIcon />
                            {at > 0 ? 'Resume' : 'Play'}
                        </Button>
                        {at > 0 && <HeroIconButton label="Start over" onClick={() => { void play(0); }}><RestartIcon /></HeroIconButton>}
                        <HeroIconButton label={isWatched ? 'Mark as unwatched' : 'Mark as watched'} active={isWatched} onClick={() => { void toggleWatched(); }}>
                            <CheckIcon bold={isWatched} />
                        </HeroIconButton>
                        {target && <HeroMoreButton title={media.title} entries={menuFor(target)} />}
                    </>
                }
            />
        </div>
    );
}
