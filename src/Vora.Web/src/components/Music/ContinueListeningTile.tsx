import type { ReactNode } from 'react';
import type { SmartListEntry } from '../../api/Collections/smartListService';
import type { ContinueListeningBook } from '../../api/Books/bookService';
import { usePlayer } from '../../contexts/usePlayer';
import { useHideMusicResume } from '../../hooks/useHideMusicResume';
import { useResumeMusic } from '../../hooks/useResumeMusic';
import { resumeListOf, type ResumeList } from '../../utils/musicResume';
import { timeLeftLabel } from '../../utils/bookProgress';
import { podcastPlayable } from '../../utils/playables';
import { episodeProgressPercent } from '../../utils/podcastProgress';
import { useBookActions } from '../Books/useBookActions';
import { useBookMenu } from '../Books/useBookMenu';
import MediaCard from '../Client/Primitives/MediaCard';
import { menuAction } from '../Client/Primitives/menuEntries';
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
    const hideEntry = () => { void hide(entry).then(hidden => { if (hidden) onChanged(); }); };
    const removeButton = (
        <PosterRemoveButton
            onClick={hideEntry}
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

    if (entry.kind === 'Audiobook' && entry.audiobook) {
        return <ContinueBookTile book={entry.audiobook} serverId={serverId} onHide={hideEntry} onChanged={onChanged} removeButton={removeButton} />;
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

interface ContinueBookTileProps {
    book: ContinueListeningBook;
    serverId?: string;
    removeButton: ReactNode;
    onHide: () => void;
    onChanged: () => void;
}

function ContinueBookTile({ book, serverId, removeButton, onHide, onChanged }: ContinueBookTileProps) {
    const actions = useBookActions(serverId, onChanged);
    const { openMenu, menu } = useBookMenu(actions);
    return (
        <>
            <MediaCard
                title={book.title}
                captionLines={[book.authors, timeLeftLabel(book.secondsLeft)].filter((line): line is string => !!line)}
                imageUrl={book.coverUrl}
                shape="square"
                size="xs"
                progressPercent={Math.max(1, book.progress * 100)}
                navId={book.id}
                playBadge
                onClick={() => actions.listen(book)}
                onMenu={at => openMenu({ ...book, isFinished: false }, at, [menuAction('hide', 'Remove from Continue Listening', onHide)])}
                hoverBadge={removeButton}
            />
            {menu}
        </>
    );
}
