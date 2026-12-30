import type { Episode, MediaItem } from '../api/Media/mediaService';
import { isSpecialsSeason } from './seasonLabel';

// A page that lists episodes and follows the selected one: a season's, or the
// show's own when its library hides seasons.
export function listsEpisodes(media: MediaItem | null | undefined): boolean {
    return media?.type === 'Season' || (media?.type === 'TvShow' && media.episodesOnShow === true);
}

// The episodes in the order the page draws them. The server sends watching
// order; newest first turns that round and keeps a show's specials last.
export function episodesAsListed(episodes: Episode[], newestFirst: boolean | undefined): Episode[] {
    if (!newestFirst) return episodes;
    const reversed = [...episodes].reverse();
    return [
        ...reversed.filter(episode => !isSpecialsSeason(episode.seasonNumber)),
        ...reversed.filter(episode => isSpecialsSeason(episode.seasonNumber)),
    ];
}
