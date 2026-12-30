export const MINIMUM_AVAILABILITY_HINT =
    'When Radarr starts looking for a requested movie. Announced: as soon as it is listed. In cinemas: once it is showing. Released: once it is out digitally or on disc, which avoids poor-quality cinema recordings.';

export const SEARCH_ON_ADD_HINT = (name: string) =>
    `On: ${name} starts looking for it straight away. Off: the request is added to ${name} but nothing is downloaded until you search for it there, so you can review requests first.`;

export const RELEASE_CALENDAR_HINT = (name: string, what: string) =>
    `Shows the ${what} ${name} is tracking on the Release Calendar, with their upcoming release dates.`;

export const REQUEST_SERVER_INFO = {
    name: 'What you call this server in Vora. It helps when you have more than one, such as one for 1080p and one for 4K.',
    provider: 'Radarr handles movie requests and Sonarr handles TV show requests. Add one of each to cover both.',
    protocol: 'HTTP for most home setups. Pick HTTPS only if you open Radarr or Sonarr with https:// in the browser.',
    hostname: 'The address this Vora server uses to reach Radarr or Sonarr, without http:// or a port. In Docker, localhost means the Vora container itself, so use the machine’s IP address or the other container’s name.',
    port: 'The port you see in the address when you open the app in a browser. Radarr normally uses 7878 and Sonarr 8989.',
    apiKey: 'Lets Vora talk to the server. In Radarr or Sonarr, open Settings, General and copy the API Key.',
    urlBase: 'Only needed when Radarr or Sonarr is set up under a path, such as /radarr behind a reverse proxy. Leave it empty otherwise.',
    enabled: 'Lets Vora send requests to this server. Turn it off to stop sending requests without losing the settings.',
    isDefault: 'When you have several servers of the same kind, requests go to the one marked default.',
    is4K: 'Adds a 4K label to this server in the list so you can tell it apart. It doesn’t change which requests are sent here.',
    qualityProfile: 'Which quality Radarr or Sonarr should look for. These are the profiles set up on that server.',
    rootFolder: 'Where Radarr or Sonarr puts the files it downloads. Pick a folder one of your Vora libraries also covers, so the title shows up when it arrives.',
} as const;
