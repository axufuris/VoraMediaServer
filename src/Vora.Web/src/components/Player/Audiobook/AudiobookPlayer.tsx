import { usePlayer, type PlayableMedia } from '../../../contexts/usePlayer';
import { usePlayerKeySteps } from '../../../hooks/usePlayerKeySteps';
import { thumbUrl } from '../../../utils/thumbnails';
import { CloseButton, MaximizeButton, PlayPauseButton, SkipButton, VolumeControl } from '../Controls/PlayerButtons';
import Button from '../../Client/Primitives/Button';
import PlayerBarArtwork from '../Controls/PlayerBarArtwork';
import { SleepTimerBadge } from '../NowPlaying/SleepTimerChip';
import { useReadingAlong } from '../../Reader/readingAlong';
import AudiobookNowPlaying from './AudiobookNowPlaying';
import { bookIcon } from './bookIcon';
import { useNextBook } from './useNextBook';
import { useAudiobookPlayback } from './useAudiobookPlayback';

export default function AudiobookPlayer() {
    const { currentMedia } = usePlayer();
    if (!currentMedia) return null;
    return <BookPlayer key={`${currentMedia.serverId ?? ''}|${currentMedia.id}`} media={currentMedia} />;
}

function BookPlayer({ media }: { media: PlayableMedia }) {
    const { isPlaying, isMinimized, volume, setVolume, togglePlayPause, setMinimized, closePlayer, videoRef } = usePlayer();
    const playback = useAudiobookPlayback(media);
    const nextBook = useNextBook({ bookId: media.id, serverId: media.serverId, hasEnded: playback.hasEnded && !playback.error, stopsHere: playback.stoppedByTimer });
    const skips = usePlayerKeySteps(media.serverId);
    const posterUrl = thumbUrl(media.posterUrl, 780);
    const { position, seekTo, chapter, chapters, error } = playback;
    const isReadAlong = useReadingAlong() === media.id && !error;
    const line = [chapters.length > 1 ? chapter?.title : null, media.subtitle].filter(Boolean).join(' · ');

    return (
        <div
            data-vora-player=""
            hidden={isReadAlong}
            className={`transition-all duration-300 ease-in-out ${isReadAlong ? 'hidden' : isMinimized ? 'fixed bottom-0 left-0 right-0 z-[99999] flex h-24 flex-col vora-glass' : 'fixed inset-0 z-[99999]'}`}
            style={isMinimized ? { borderTop: '1px solid var(--vora-border-subtle)' } : { background: 'var(--vora-bg-canvas)' }}
        >
            <video ref={videoRef} playsInline crossOrigin="anonymous" className="hidden" />

            {isMinimized ? (
                <div className="flex h-full w-full items-center justify-between px-6 max-md:gap-2 max-md:px-3">
                    <div className="flex min-w-0 flex-1 items-center gap-4 max-md:gap-3">
                        <PlayerBarArtwork posterUrl={posterUrl} onExpand={() => setMinimized(false)} fallbackIcon={bookIcon(32)} />
                        <div className="flex flex-col overflow-hidden">
                            <span className="cursor-pointer truncate font-semibold hover:underline" onClick={() => setMinimized(false)} style={{ color: 'var(--vora-text-primary)' }}>
                                {media.title}
                            </span>
                            <span className="truncate text-sm" style={{ color: 'var(--vora-text-muted)' }} role={error ? 'alert' : undefined} title={error ?? undefined}>
                                {error ?? (nextBook.secondsLeft === null ? line : `${nextBook.upNext?.book?.title ?? 'The next book'} starts in ${nextBook.secondsLeft}s`)}
                            </span>
                        </div>
                    </div>

                    <div className="mx-8 flex items-center gap-4 max-md:mx-0 max-md:gap-3">
                        {nextBook.secondsLeft !== null && <Button type="button" size="sm" onClick={nextBook.cancel}>Cancel</Button>}
                        <SleepTimerBadge unit="chapter" />
                        <div className="contents max-md:hidden"><SkipButton seconds={skips.backSeconds} direction="back" size="sm" onClick={() => seekTo(position - skips.backSeconds)} /></div>
                        <PlayPauseButton isPlaying={isPlaying} onClick={togglePlayPause} size="sm" />
                        <div className="contents max-md:hidden"><SkipButton seconds={skips.forwardSeconds} direction="forward" size="sm" onClick={() => seekTo(position + skips.forwardSeconds)} /></div>
                    </div>

                    <div className="flex items-center gap-3 max-md:gap-1">
                        <div className="contents max-md:hidden">
                            <VolumeControl value={volume} onChange={setVolume} />
                        </div>
                        <div className="contents max-md:hidden">
                            <MaximizeButton onClick={() => setMinimized(false)} />
                        </div>
                        <CloseButton onClick={closePlayer} />
                    </div>
                </div>
            ) : (
                <AudiobookNowPlaying
                    media={media}
                    posterUrl={posterUrl}
                    playback={playback}
                    nextBook={nextBook}
                    isPlaying={isPlaying}
                    volume={volume}
                    onVolumeChange={setVolume}
                    onTogglePlay={togglePlayPause}
                    onMinimize={() => setMinimized(true)}
                    onClose={closePlayer}
                />
            )}
        </div>
    );
}
