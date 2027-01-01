export const MINIMUM_AVAILABILITY_HINT =
    'When Radarr starts looking for a requested movie. Announced: as soon as it is listed. In cinemas: once it is showing. Released: once it is out digitally or on disc, which avoids poor-quality cinema recordings.';

export const SEARCH_ON_ADD_HINT = (name: string) =>
    `On: ${name} starts looking for it straight away. Off: the request is added to ${name} but nothing is downloaded until you search for it there, so you can review requests first.`;

export const RELEASE_CALENDAR_HINT = (name: string, what: string) =>
    `Shows the ${what} ${name} is tracking on the Release Calendar, with their upcoming release dates.`;

const MYLAR = 'mylar_requester';
const LAZY_LIBRARIAN = 'lazylibrarian_requester';

export const offersSearchOnAdd = (providerId: string) => providerId !== MYLAR;

export const keepsOwnFolders = (providerId: string) => providerId === MYLAR || providerId === LAZY_LIBRARIAN;

const LATER_SEARCH_HINT = 'On: LazyLibrarian starts looking for it straight away. Off: LazyLibrarian looks for it at its next scheduled search.';

export const searchHintFor = (providerId: string, name: string) => (providerId === LAZY_LIBRARIAN ? LATER_SEARCH_HINT : SEARCH_ON_ADD_HINT(name));

export const READING_SERVER_TEXT = {
    serversChoice: 'The server’s own default',
    rootFolder: 'Where the files go once they are downloaded. Pick a folder one of your Vora libraries also covers, so the title shows up and its request is marked as done.',
    qualityProfile: 'Which kinds of file to look for. These are the profiles set up on that server for this format.',
    ownFolders: 'LazyLibrarian decides where files go and which kinds to look for. Make sure one of your Vora libraries covers its folder, so a book shows up and its request is marked as done.',
    ownSearch: 'Mylar3 decides where files go and when to look for them. A single issue is looked for straight away, a whole series at its next scheduled search. Make sure one of your Vora libraries covers its folder, so the request is marked as done.',
    addsOther: 'Saves asking twice when you usually want both.',
    letPersonChoose: 'Anyone asking for a book can pick just this format or both, and only what they pick is asked for. Off: the choices above decide.',
    monitorNewBooks: 'Off: only the requested book is downloaded. On: every later book by that author is downloaded too.',
    monitorNewIssues: 'On: issues that come out after the request are downloaded as well.',
} as const;

export const REQUEST_SERVER_INFO = {
    name: 'What you call this server in Vora. It helps when you have more than one, such as one for 1080p and one for 4K.',
    provider: 'The app that runs on this server. Each one handles the kinds of media named beside it, so add a server for every kind people can ask for.',
    mediaType: 'Which of the kinds of media this app handles are sent to this server. Add it once for each kind you want.',
    protocol: 'HTTP for most home setups. Pick HTTPS only if you open the app with https:// in the browser.',
    hostname: 'The address this Vora server uses to reach the app, without http:// or a port. In Docker, localhost means the Vora container itself, so use the machine’s IP address or the other container’s name.',
    port: 'The port you see in the address when you open the app in a browser. Vora starts with the usual one for the app you picked.',
    apiKey: 'Lets Vora talk to the server. You find the key in the app itself, usually under Settings, General.',
    urlBase: 'Only needed when the app is set up under a path, such as /radarr behind a reverse proxy. Leave it empty otherwise.',
    enabled: 'Lets Vora send requests to this server. Turn it off to stop sending requests without losing the settings.',
    isDefault: 'When you have several servers of the same kind, requests go to the one marked default.',
    is4K: 'Adds a 4K label to this server in the list so you can tell it apart. It doesn’t change which requests are sent here.',
    qualityProfile: 'Which quality the app should look for. These are the profiles set up on that server.',
    rootFolder: 'Where the app puts the files it downloads. Pick a folder one of your Vora libraries also covers, so the title shows up when it arrives.',
} as const;
