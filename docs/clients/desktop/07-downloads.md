# Downloads in the Windows and Linux app

A profile that may save titles can keep books, audiobooks, comics, songs, podcast episodes,
films, shows, home videos and recordings on this computer and use them without the server. The
pages are Vora.Web's, as everywhere in the desktop app; the shell keeps the files and hands them back.
A plain browser shows none of it: every entry asks `downloadsBridge()` first, which is null there.

What the server answers (`/api/downloads/check`, `prepare`, `file/{token}`, `progress`) is the
same for every app.

## Who does what

| Shell (`Vora.Desktop/src/main/downloads/`) | Web (`src/Vora.Web/src/offline/`, `components/Downloads/`) |
| --- | --- |
| Fetches files one title at a time, resumes with a range, keeps 2 GB of the disk free and the person's limit | Asks the server what may be saved and what the files are, and gives the shell the list |
| Keeps a record, the files and small JSON texts per profile and title | Decides what the texts hold: the title's details, the place, bookmarks, the progress to send |
| Serves files at `/vora-saved/…` and the saved web app while offline | Answers the API calls of the pages that work offline from those texts |
| Keeps a salted hash of a profile's PIN and makes wrong tries wait | Draws the profile choice, the Downloads page, the dialogs and the notices |

The shell never learns what a book is, and the web never learns where a file is on disk.

## The bridge (`desktopBridge.ts`, version 7)

`window.voraDesktop.downloads` is optional, so an older shell shows no downloads and an older
server's pages ignore them. The shell checks every value it is given: a profile is a GUID, a
title's key and every file name match a fixed pattern, and a file's address is `/api/…` on
the open server or https somewhere else. Everything is kept apart by the server's origin.

- `save(profileId, key, info, files)` puts a title in the queue. `info` is a text only the web reads (`DownloadInfo`).
- `readText` / `writeText` keep the web's JSON: per title, per profile (`key` null) or per device (both null).
- `saveApp(files)` keeps the web app itself, so it can open without the server. `offline-files.json`, written by the build (`offlineFiles()` in `vite.config.ts`), lists its files. Half a version is never used: the new one replaces the old once all of it is here.
- `goOffline()` / `goOnline()` reload the window on the same address, answered by the shell or by the server. A page that has to be loaded while the server doesn't answer opens offline when something is saved: at the start, on a reload, or when a part of the app isn't loaded yet. A page already open stays, and `ConnectionBar` offers the other way, also once the server is back.
- `isOffline` is fixed for the life of a page, so `isOffline()` can be read anywhere.

Files are under `%LOCALAPPDATA%\Vora\downloads` on Windows and `~/.local/share/Vora/downloads`
on Linux, not in the roaming profile.

## Saving a title

`startDownload` (`downloadManager.ts`) turns the server's answer into a record: the details,
the place and the bookmarks as texts, then the files in order (`part-1.mp3`, `part-2.mp3`, or
one `package.zip`). A file the server still has to make is asked for again after the time it
names. The first download of a profile sets 20 GB aside, and a choice in Download settings
replaces it.

**Video comes in a size the person picks.** `askChoices` (`downloadChoices.ts`) sends
`onlyChoices`, which shows the sizes and starts nothing. `prepareIn` then asks with the picked
quality, because asking orders the copy. For several titles one row sums them, each at its nearest
size that isn't better than the picked one. A copy can take hours: the title stays in `queue.json`
as *Waiting for the server* until the server reports a progress, and is asked for again when
`DownloadReady` comes, which also comes for a copy that failed. `savedPart` (`videoDownload.ts`)
keeps one version in the saved details, with the tracks the saved file really has.

A book, audiobook or comic never gets a progress while the server prepares it. It is shown as
*Preparing on your server…* without a percentage, never as *Waiting for the server*.

**Keep the next 3 episodes** (`kept-shows.json`, `nextEpisodes.ts`): after an episode is
finished online and after each check, `keepNextEpisodes` saves the next unwatched ones from where
the show's Play button would start, and removes the watched ones it saved itself (`keptFor`), five
minutes after the last place at the earliest. One the person downloaded stays, and one the person
removed doesn't come back (`leftOut`).

E-books, comics and PDFs come as one zip the shell reads from without unpacking:
`/vora-saved/<profile>/<key>/package.zip/content/…`. An audiobook in several files plays as
one book: `BookParts` moves one audio element from file to file, and `ElementTimeline` in the
player gives the seek bar and the saved place the whole book's time.

## Without the server

`api/client.ts` hands every request to `answerOffline` instead of the network. It answers the
calls those pages make for titles that are saved and not locked, and
refuses the rest, so a page shows what it has and leaves out what needs the server.

- **Where it is**: Downloads is in the profile menu (first, with the number still on its way), not in the sidebar, where it would take room from the libraries. Only without the server, when the sidebar has nothing else, is it there too. The phone and tablet apps do the same with their account sheet.
- **Profile**: `ProfileSelectionPage` shows the profiles that have downloads here. The choice is kept in `sessionStorage` (`offline_profile`). A PIN is known here only once it was entered while the server answered.
- **Places**: `readingRules.ts` has the server's own rules for finished, started again and unfinished. A change is written to the title and to `progress.json`, one place per title and every other action in order.
  A place that finishes a title or starts a finished one again is always kept and sent, so a later place never hides the
  finish. Start over needs the server, so the menus leave it out offline.
- **A page that closes** can't wait for the shell, so `sendWhileLeaving` first writes the place to `localStorage` (`offline/leftPlaces.ts`), online and offline. It is removed once the place is safe, else picked up at the next opening.
- **A save that fails while online** is kept the same way (`unsentPlaces.ts`), with the time it was sent. One that hangs fails long afterwards, and must not count as newer than the places after it.
- **Video** plays in mpv from the file on disk: the shell swaps its own `/vora-saved/…` address for the path, and refuses any other. `videoAnswers.ts` answers the player's calls with the saved tracks, markers and the choice of sound and subtitles made while online. The next episode starts by itself when it is saved too. Songs, podcasts and recordings have no page offline and play from the Downloads page.
- **Allowed hours**: the check lists when the profile is open (`openTimes`, UTC), and `closedMessage` only looks the moment up in that list. Outside it, or once it has run out, the screen is the one shown online. A 403 with the code `outside_allowed_hours` (`isOutsideHours`) is neither a blocked device nor a lost permission.
- **Bookmarks and notes** made offline have a `local-…` id, and only those can be changed or taken back before they are sent.

## When the server is back

`syncDownloads` sends the progress first, oldest first and with how long ago each was, so a
wrong clock here changes nothing. Then it asks the check:

| The server says | What happens |
| --- | --- |
| a title is not allowed | That download is removed |
| the profile may not save titles | Its downloads are removed and the entries hidden |
| remove everything | Everything on this device is removed, then the new device key is kept |
| 401, or 403 for a blocked device | Every profile's downloads are locked until its next check succeeds |
| nothing, or a server error | Nothing changes |
| 403 with the code `profile_required` or `outside_allowed_hours` | Nothing changes |
| a newer file | The row says so and offers it. The old one keeps working |

Check, prepare and progress only ever go out with the sign-in of the profile whose downloads
they are about (`requireProfile` in `downloadService.ts`). To an account's own sign-in a server
before PR 761 answers that nothing may be kept.

Downloads are also locked once the days the server allows without a check have passed, or when
the clock is earlier than the last check.

The other apps remove the downloads when a sign-in is refused, because they can renew one. This
app can't: its sign-in is the 7-day profile token, so a 401 mostly means a week offline.
Signing in again unlocks them, and signing in with another account removes the first one's
(`removeOtherAccounts`).

Signing out removes the downloads of that account's profiles, and says so before it does.

## Trying it

Start the shell from its folder with `VORA_DESKTOP_DEV_URL` set to a test server, its own
`--user-data-dir`, and `LOCALAPPDATA` set to an empty folder so real downloads are not touched.
Stop the server to go offline. Tests use `src/test/fakeDownloads.ts`, a stand-in for the shell.
