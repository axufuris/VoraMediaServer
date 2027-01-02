# Offline downloads

Saving titles inside Vora's phone, tablet and Windows apps (`Vora.Application/Downloads`, `/api/downloads`, `OfflineEndpoints`). A browser, a TV and a Roku save nothing. This is not [`reader-apps.md`](reader-apps.md): there a book's own file leaves Vora, here it stays inside the app, which removes it when the account loses the permission.

The server keeps no list of what a device has saved. The app sends its list and the server answers what may stay.

## Who may save

`Users.CanSaveOffline` (**off** by default, always on for an admin) and `Users.BestOfflineQuality` (`Original`, `P1080`, `P720`; video only), copied by access templates. They reach the server's checks through the profile token's `canSaveOffline` and `bestOfflineQuality` claims. `ServerSetting.OfflineDays` (Settings → Playback, 30, 0 to 365) is how long downloads open without reaching the server; 0 means no limit and is sent as no `validForSeconds`.

## The check

`POST /api/downloads/check`, up to 1,000 titles:

- `allowed` is false when the account may not save: the app removes everything. It is an answer and not a 403, so an app never has to guess from an error.
- `deviceKey` is made once per device and stored on `ClientDevice.OfflineKey`. A device that an admin removed comes back with a new row and so a new key; the app's old key no longer matches and `removeAll` tells it to start over. An app that sends no key is new and is only given one.
- Each title is `Ok`, `NotAllowed`, `Gone` (left the server; the app keeps it) or `Newer` (another `version`). `OfflineVersions` makes the version from each file's id and size.

## Preparing

`POST /api/downloads/prepare`, up to 50 titles, answers the files to save, or `Preparing`, `NotPossible` with a sentence, or `NotFound` for a title the profile can't open.

| Title | Files |
| --- | --- |
| Film, episode, home video, recording | The original file of one version, the best that is allowed, and each subtitle beside it. A version over the account's best quality is left out; when every version is, the answer is `NotPossible` |
| Audiobook, song | Each file as it is when the app named its ending in `audioFormats`, else an MP3 made by the server. Apple Lossless shares its endings with AAC, so it is only sent as it is when the app also names `alac` |
| Podcast episode | The feed's own address; the server never fetches it |
| E-book, comic | One ZIP made by the server |

Covers and backdrops are the title's artwork address, which can be on another site. Their size isn't known.

**Packages** (`OfflinePackages`, `OfflineBookPackages`) live in `offline/` under the transcode folder, named after the title and its version, made one at a time and removed after two days. A request waits up to eight seconds for one and then answers `Preparing`; the `DownloadReady` event tells the profile when it is done. An e-book's package is what `read-url` serves, cleaned the same way: `manifest.json` without the narration, `positions.json` and `content/…` under decoded names. A comic's is `pages.json` with package paths, `panels.json` and `pages/`. A book with no file to read but a PDF gets `pages.zip`: the answer of `/api/books/{id}/pages` as `pages.json`, and `pages/`.

## The file address

`GET /api/downloads/file/{token}` is anonymous, because a download can outlive the sign-in token it was asked with. The token is sealed for 24 hours in the `offline` scope and names one file of one title, never a path. It answers ranges and an `ETag`, so `Range` with `If-Range` continues a broken download, and a changed file starts over.

## Only for a profile

An account that has signed in but not chosen a profile gets a 403 with the code `profile_required` from the check, preparing and progress. Answered as usual, the check would say that nothing may be kept and progress that nothing was found, and an app would throw away its downloads and the places it still had to send.

## Allowed hours

Outside a profile's allowed hours the check and the progress still answer (`OpenOutsideHours`), so an app never takes the hours for a lost permission and removes its downloads. `openTimes` in the check lists when the profile is open in the coming days, in UTC (as long as downloads open without the server, 90 days at most; `null` for a profile without hours), so an app can hold to the hours while it has no connection. Preparing is refused, and the file addresses stop a minute after the hours end like every signed address.

## Progress

`POST /api/downloads/progress`, up to 500 entries, taken even from an account that may no longer save, because the reading and watching happened. Times are *seconds ago*, since a device's clock can be wrong.

- Each entry has a `key` the app makes up. `OfflineEntries` (profile + key) remembers it for 180 days, so sending the same list twice counts once.
- Entries run oldest first. A place older than the server's is answered `Older` and changes nothing. `Finished` holds even when another device has a later place.
- An entry that fails stops the run. Entries after it have no result, and the app sends those again.
- `Played` writes the history of a film, episode or song at the time it happened. Books and comics make their history from places, and podcasts and recordings keep none, so `Played` for them is accepted and ignored.

## Not built

Smaller copies of video, and the narration inside an e-book's package.

## Tests

`Downloads/OfflineManagerTests`, `Downloads/OfflinePackagesTests`, `PostgresOfflineTests`, `OfflineEndpointTests`.
