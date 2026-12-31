import type { Season } from '../../../api/Media/mediaService';
import { PREVIEW_TITLES } from './previewArt';

export type PreviewTitle = typeof PREVIEW_TITLES[number];

export const nothing = () => undefined;

export const HOME_TABS = [
    { key: 'home', label: 'Home' },
    { key: 'forYou', label: 'For You' },
    { key: 'collections', label: 'Collections' },
    { key: 'watchlist', label: 'Watchlist' },
    { key: 'playlists', label: 'Playlists' },
];

export const LIBRARY_TABS = [
    { key: 'library', label: 'Library' },
    { key: 'collections', label: 'Collections' },
    { key: 'recommendations', label: 'For You' },
];

export const SAMPLE_PICTURES = PREVIEW_TITLES.slice(0, 6).map(({ backdropUrl }) => backdropUrl);

export const MOVIE = PREVIEW_TITLES[0];
export const SHOW = PREVIEW_TITLES[3];
export const OTHER_MOVIES = PREVIEW_TITLES.filter(title => title !== MOVIE && title !== SHOW);
export const MOVIE_OVERVIEW = 'The keeper of a small lighthouse finds a letter that was posted forty years ago, and sets out to deliver it.';
export const SHOW_OVERVIEW = 'The last boat of the day is never empty, and its captain keeps a list of everyone who does not get off.';
export const GENRES = 'Drama, Mystery';

export const SEASONS: Season[] = [1, 2, 3, 4].map(seasonNumber => ({ id: String(seasonNumber), seasonNumber, title: `Season ${seasonNumber}` }));

export const CAST = [
    ['Mara Ellison', 'Director'],
    ['Jonah Reyes', 'Actor', 'The Keeper'],
    ['Lena Okafor', 'Actor', 'Ada Finch'],
    ['Tomas Vale', 'Actor', 'The Postmaster'],
    ['Priya Lind', 'Actor', 'Captain Roe'],
    ['Owen Castell', 'Actor', 'Young Keeper'],
    ['Ines Marlow', 'Actor', 'The Archivist'],
    ['Caleb Stroud', 'Writer'],
].map(([name, role, characterName], index) => ({ id: name, name, role, characterName, order: index }));

export const EXTRAS = [['Official Trailer', 'Trailer'], ['Building the Lighthouse', 'Behind the Scenes'], ['A Word with the Cast', 'Interview'], ['The Other Letter', 'Deleted Scene']]
    .map(([title, label], index) => ({ title, label, imageUrl: PREVIEW_TITLES[index].backdropUrl }));

/** What Continue Watching holds: an episode first, then movies. */
export const CONTINUE_WATCHING = [SHOW, ...OTHER_MOVIES.slice(0, 5)].map((title, index) => ({ ...title, progress: 70 - index * 11 }));

export const LIBRARY_TITLES = [...PREVIEW_TITLES, ...PREVIEW_TITLES]
    .map((title, index) => index < PREVIEW_TITLES.length ? title : { ...title, title: `${title.title} II` });
