export const LIBRARY_INFO = {
    name: 'What this library is called in the sidebar and on Home. You can change it at any time.',
    mediaType: 'What kind of files the folders hold. It decides how file names are read and where details are looked up, so pick the one that matches the folders. It can’t be changed after the library is created.',
    metadataProvider: 'Where titles, descriptions, cast and genres are looked up. Changing it affects titles from their next metadata refresh.',
    rating1: 'The first score shown beside a title, on its page and in the ratings badge on posters. It needs the matching plugin turned on, and some need a key.',
    rating2: 'A second score shown next to the first. Pick a different source, or None to show only one.',
    artworkProvider: 'Where posters, backdrops and logos are looked up. It can be a different source from the one used for titles and descriptions.',
    folderPaths: 'The folders Vora scans for this library, as the server sees them. In Docker that is the path inside the container, not the one on the host.',
    readAlong: 'When a book is here as an e-book and as an audiobook, the server works out when each sentence is spoken, so people can follow the words while they listen. It only runs when Read-Along is turned on for the server, and both libraries have to allow it.',
    readAlongBesideBooks: 'Also keeps each book’s timings in a small file next to the e-book, so they survive a new server. Vora needs permission to write in the folders. Turned off, they are kept in Vora’s own data folder only.',
    comicTextAhead: 'Reads the words on every page in the background, so Read aloud starts at once. It takes about one to three seconds a page, which can be days for a big library, and it waits while someone is watching or another task runs. Turned off, a page is read the first time someone has it read aloud.',
    hideProtectedBooks: 'Books locked with copy protection can be listed but not opened in Vora. Turned on, everyone who isn’t a server admin no longer sees them.',
    leftOutFolders: 'Folders inside this library’s folders that are skipped. Their titles leave this library, and the files stay where they are. Use it when another library looks after that folder.',
    watching: 'Vora notices new, changed and removed files in these folders by itself, usually within a minute or so. Turned off, they are picked up by the nightly scan, a manual scan or a webhook from Radarr or Sonarr.',
    findExtras: 'Adds links to trailers, clips and featurettes that the metadata provider lists for each title. They play from YouTube and are never downloaded. Extras stored beside your files are found either way.',
    onlyTrailers: 'Keeps only the trailers from Find extras and leaves out clips, featurettes and behind-the-scenes videos.',
    previewThumbnails: 'Makes the small pictures shown while you drag along the seek bar. They take time to make and some disk space. When they are made is set under Scanning & Analysis, Previews & Subtitles.',
    introDetection: 'Finds where intros start and end so players can offer Skip Intro. The marker source below decides whether they are looked up online or worked out from the file.',
    creditsDetection: 'Finds where the end credits start so players can offer to skip them or go to the next episode.',
    previewDetection: 'Finds the “next time on” preview at the end of an episode so players can skip it. Turned off, players don’t offer that skip.',
    useSeasonTitles: 'Names a season by its own title, such as “Book One: Water”, when it has one. Turned off, seasons read Season 1, Season 2 and so on.',
    episodeSorting: 'The order episodes are listed in on a show or season page. Play and the next episode always go in the order they are meant to be watched.',
    seasons: 'Show offers a button for each season and a Seasons row on the show’s page. Hide for single-season series leaves those out when a show has only one. Hide leaves them out everywhere, and a show’s page lists every episode together, with specials last.',
} as const;

interface LibraryTexts {
    watching: string;
    defaultAgeRating: string;
    nameExample: string;
    folderExample: string;
}

const ageRatingFor = (item: string) => `The age rating given to every ${item} in this library that has none of its own. Profiles limited by age see those ${item}s only when this rating is allowed for them. Pick None to leave them unrated.`;
const WATCHING = 'Vora notices new, changed and removed files in these folders by itself, usually within a minute or so. Turned off, they are picked up by';

const BOOK_TEXTS: Record<string, LibraryTexts> = {
    ebook: {
        watching: `${WATCHING} the nightly scan, a manual scan or a webhook from Chaptarr.`,
        defaultAgeRating: ageRatingFor('book'),
        nameExample: 'e.g. Books, Kids Books',
        folderExample: '/media/books',
    },
    audiobook: {
        watching: `${WATCHING} the nightly scan, a manual scan or a webhook from Chaptarr.`,
        defaultAgeRating: ageRatingFor('audiobook'),
        nameExample: 'e.g. Audiobooks, Kids Audiobooks',
        folderExample: '/media/audiobooks',
    },
    comic: {
        watching: `${WATCHING} the nightly scan or a manual scan.`,
        defaultAgeRating: ageRatingFor('comic'),
        nameExample: 'e.g. Comics, Manga',
        folderExample: '/media/comics',
    },
};

export const bookLibraryTexts = (typeName: string | undefined): LibraryTexts | undefined => BOOK_TEXTS[typeName?.toLowerCase() ?? ''];
