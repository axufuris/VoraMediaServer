import type { MediaExtra, MediaItem, MediaVideo } from '../api/Media/mediaService';

export type TrailerChoice =
    | { kind: 'file'; extra: MediaExtra }
    | { kind: 'link'; video: MediaVideo };

// The trailer file played behind a page's hero, if any. The server picks it
// by how far the viewer has got into the show (a season not yet reached keeps
// its own trailer back); an older server picks nothing, so the page's own
// first trailer file plays, as it always did.
export function backdropTrailerId(media: MediaItem | null | undefined): string | undefined {
    if (!media) return undefined;
    if (media.trailerPick) return media.trailerPick.backdropExtraId ?? undefined;
    return media.extras?.find(extra => extra.extraType === 'Trailer')?.id;
}

// What Play trailer plays: the first of the server's options this page has,
// or for an older server its own first trailer file, else its first trailer
// link, else its first video.
export function buttonTrailer(media: MediaItem | null | undefined): TrailerChoice | null {
    if (!media) return null;
    const extras = media.extras ?? [];
    const videos = media.videos ?? [];
    if (media.trailerPick) {
        for (const option of media.trailerPick.button) {
            const extra = option.extraId ? extras.find(candidate => candidate.id === option.extraId) : undefined;
            if (extra) return { kind: 'file', extra };
            const video = option.videoKey ? videos.find(candidate => candidate.videoKey === option.videoKey) : undefined;
            if (video) return { kind: 'link', video };
        }
        return null;
    }
    const file = extras.find(extra => extra.extraType === 'Trailer');
    if (file) return { kind: 'file', extra: file };
    const video = videos.find(candidate => candidate.type === 'Trailer') ?? videos[0];
    return video ? { kind: 'link', video } : null;
}
