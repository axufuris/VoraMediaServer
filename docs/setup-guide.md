# Setup guide

A first-run walkthrough for server admins at `/admin/setup` (and `/admin/server/:serverId/setup`). It asks a short set of questions, shows what the server has now for each, and saves as it goes. It is a page inside the admin shell, not a modal, because the plugin steps hold real forms.

## State

Three columns on `ServerSetting` (added by `ChangesSinceInitial`, which absorbed the original `AddSetupGuide`):

| Field | Meaning |
| --- | --- |
| `SetupGuideStatus` | `NotStarted`, `InProgress`, `Skipped`, `Completed` (`Vora.Domain/Enums/SetupGuideStatus.cs`) |
| `SetupGuideStep` | The step the admin was last on (≤ 64 chars), so the guide reopens there |
| `SetupGuideContent` | `[Flags]` answer to "What will you put on this server?": `MoviesAndShows`, `Music`, `LiveTv`, `InternetRadio`, `Podcasts`, `HomeVideos`, `Ebooks`, `Audiobooks`, `Comics`. Defaults to movies/shows + music |

`GET` / `PUT /api/settings/setup-guide` (admin only) read and write all three as `SetupGuideVM` (`status`, `step`, and one boolean per content kind). The PUT validates the status, trims the step and cuts it to 64 characters. It lives on its own endpoint because the big `PUT /api/settings/server` overwrites every field it carries.

When it adds the columns, the migration marks the guide `Skipped` on servers that already have an admin user (`WHERE EXISTS (SELECT 1 FROM "Users" WHERE "IsAdmin")`), so running servers such as QA are not nagged. A brand-new database has no admin yet and keeps `NotStarted`. `PostgresSetupGuideMigrationTests` covers both.

## When it opens

- **First sign-in.** `ProfileSelectionPage` sends a freshly claimed server's admin to `/admin/setup` (it used to send them to Settings). Opening the guide moves `NotStarted` to `InProgress`.
- **Pop-up.** `SetupGuidePrompt`, mounted in `AdminShell`, asks once per browser session per server when the status is `NotStarted` or `InProgress`: **Start setup / Continue setup**, **Not now** (until the next session), **Skip setup** (for good). Opening the guide counts as being asked, so leaving the guide midway does not bring the pop-up straight back. The key is the sessionStorage `setup_guide_prompted_<serverId|local>` (`components/Admin/SetupGuide/setupGuideSession.ts`).
- **Dashboard.** `SetupGuideBanner` shows "Set up your server" / "Finish setting up Vora" while the guide is unfinished, and nothing after.
- **Settings.** A **Setup guide** card at the bottom of General, with **Run setup guide**, always. It replaced a small page-header button that was easy to miss. There is deliberately no sidebar entry.

Re-running a finished or skipped guide keeps its status: every step is open from the rail, and the header button reads **Close guide** instead of **Skip setup**.

## Steps

`pages/Admin/SetupGuide/setupSteps.ts` builds the list from the content answers, whether Discover has rows, and whether email is needed (`SetupStepOptions`):

| Group | Steps | Saves to |
| --- | --- | --- |
| Basics | Welcome, Your server, Playback, What you'll add, New files (when something that lives in folders is picked), Look of the apps | `PUT /settings/server` (name, `metadataLanguage`, `scheduleTimeZone`, `streamingProfile`, hardware acceleration + encoding, device, `enableNightlyScan`, `nightlyScanTime`); `PUT /admin/templates/default`; content answers go to the guide and switch Live TV / radio / podcasts on or off in `PUT /settings/features` |
| Access | Remote access, Sign-ups, Sign-in, Email | `PUT /remote-access` (`isEnabled`, `externalUrl`, manual port) and `internetUploadSpeedMbps` / `maxRemoteStreamBitrateMbps` in `PUT /settings/server`; `PUT /settings/registration-mode`; `PUT /email/settings` |
| Movies & TV | Metadata, Artwork, Ratings, Skip intro & credits, Preview thumbnails, Requests, Subtitles, Discover | plugin settings; `runDetections`, `detectionScheduleTime`, `analyzeUseHardwareDecode`, `videoThumbnail*`, `preExtractSubtitlesOnScan`; request servers; `PUT /requests/approval` (the mode only; the rules are sent back as loaded); `PUT /discovery/config` + the Discover flag |
| Other videos | Preview thumbnails, only when movies and shows are not picked (otherwise the step sits under Movies & TV) | `videoThumbnail*` |
| Live TV & radio | Live TV, Internet radio | feature flags, `POST /iptv/admin/playlists` (kind Tv / Radio; M3U, Xtream Codes, or an HDHomeRun tuner for Tv, through the shared `IptvSourceFields`), `POST /iptv/admin/epg-sources`, the DVR flag |
| Podcasts | Podcasts | feature flag, `GET /podcasts/search`, `POST /podcasts/admin/catalog` |
| Music | Music info (ListenBrainz and MusicBrainz, no key; the optional ListenBrainz `read_token`, which adds song and album popularity for files without MusicBrainz ids; Last.fm optional, needs Pro; the Fanart.tv key when movies and shows are not picked, since the Artwork step is not there to ask for it), Lyrics | plugin settings |
| Books & comics | Book info (e-books or audiobooks), Comic info (comics), Read-along (e-books and audiobooks), Reading apps (e-books or comics) | the Audnexus `region`; the Metron and Comic Vine keys; `PUT /read-along` (the switch, the model is sent back as loaded); `readerApps` in `PUT /settings/features` |
| AI | AI features | the AI connection (`SetupAiCard`: provider, address, key, models, monthly limit), `enableAiMusicPlaylists` |
| Backups | Backups, then Done | `PUT /admin/backups/settings` (`autoBackupEnabled`, cadence, time, how many to keep) |

- **New files** explains folder watching, offers the nightly scan (off on a new server) and links to webhooks for Radarr, Sonarr and Lidarr.
- **Look of the apps** picks the server's default client template from the built-in ones, the ones shared with everyone and the current default. A template shared with only some people is left out, because everyone else would get Vora Cinema.
- The **internet speed** card on Remote access shows only when the server is used away from home. The bitrate choices (`REMOTE_BITRATES`, `utils/serverSettingOptions.ts`) are shared with Settings → Remote Access.
- **Welcome** and **Done** link to Backup & Restore for an admin who brings a backup. Done also points at the Plex import, which is per person, at the bottom of account settings.
- **Remote access** offers Only at home, Reverse proxy or tunnel, and Open a port. A proxy or tunnel address is normalized by `publicUrl.ts` (trimmed, `https://` assumed, a dotted host required) and saved as `externalUrl`, which makes the server check that address and skip UPnP. **Save and check** saves it straight away and reports whether the server could reach it. The server tests the address from inside its own container (`ReachabilityProbe`), which often fails for addresses that work outside: a router that does not loop traffic back, or a Tailscale address that the host resolves to 100.x. A failed test comes back with `reachabilityProblem` (what the server saw, also logged as a warning when settings are applied), and the web's `remoteAccessSummary.ts` words it: a `*.ts.net` address is shown as information with how to check it from a phone, never as a warning. Settings → Remote Access uses the same wording, shows the route through the proxy or tunnel instead of the router path, and hides the port settings while a public address is set.
- **Sign-ups** saves through `PUT /settings/registration-mode`, because the full settings PUT leaves `RegistrationMode` alone. Picking **Email invitation** (mode 3, `EMAIL_INVITATION_MODE`) adds the Email step. Below the modes it says what a new account can use (`newAccountsLine`) and links to the access templates; any other mode offers **Set up email too**, which starts on when email is already enabled.
- **Sign-in** lists the sign-in providers that are turned on (`GET /api/admin/auth-providers`) and opens **Sign-in Providers** in a new tab, so the guide keeps its place. It saves nothing and is skippable; `docs/sso.md`.
- **Email** reuses Settings' `EmailProviderGuide` and `SmtpConnectionFields` (see `docs/email.md`). It turns email on by default when no server is saved, says which address links in emails open, and refuses to continue while email is on without an SMTP server or From address. **Save and send test** saves before sending.
- **Music info** shows ListenBrainz and MusicBrainz as built in, and a card for the ListenBrainz plugin's `read_token`: since late 2026 ListenBrainz answers an artist's top songs and albums only to a signed-in user, so without that token, or a profile that linked ListenBrainz, artists keep their listener counts but songs and albums get no figures (`docs/music-data-sources.md`). Last.fm is the last card, to be left empty without a Pro key.
- **Book info** shows Open Library and Audnexus as built in, because neither needs a key. The only question is which Audible store audiobooks are looked up in. **Comic info** recommends Metron, the one with age ratings.
- **Read-along** and **Reading apps** are off on a new server and the guide leaves them off: picking books or comics switches nothing on. The words say what each costs, and the speech model, the voices and **Allow book downloads** stay on their own pages.
- **Live TV** says a tuner or an Xtream account brings its own guide (Silicondust's, the provider's), so the XMLTV guide card is optional for them.
- **Done** has one row for each step the admin was shown, and points at **New Profile Defaults** for what new profiles and devices start with. What a row says comes from `stepOutcome` (`setupSummary.ts`), which also decides the ticks in the step list, so the two can't disagree. It reads what the server has, not whether the step was visited: Ratings counts OMDb, MDbList or TMDB; Lyrics counts LRCLIB or a Genius token; Remote access needs a public address, a hand-forwarded port or a router that answers, because the switch alone is on for a new server; Live TV, Internet radio and Podcasts need a playlist or a show as well as the switch. `useSetupStatus` asks the server for the parts the guide doesn't hold (remote access, email, sign-in providers, request servers, playlists, podcasts, AI, backups): all of them on opening and on the last step, and one when its step is left.
- **Step list.** A visited step has a green tick when it is set up and a dash when it isn't. Skipping a step changes neither: a step the server always has an answer for, such as Sign-ups, is ticked either way.
- **Backups** exists because scheduled backups are off by default. It shows where backups are written so the admin can check that folder is on a mounted volume.
- **Discover** appears only when `GET /discovery/config` returns rows, i.e. once a Discover provider has a key: TMDB (`tmdb_discovery`, using the TMDB key) or MyAnimeList (`mal_discovery`, using the `mal_artwork` client id, offered on the Artwork step). Rows are re-read after any plugin save.
- Intro detection and thumbnails sit under Movies & TV because they only apply to video. Both steps say the first run on a large library takes a while.
- The OMDb card and the plugin's own description both explain that the free key's 1,000 daily lookups mean a large library takes a few days to get every score; ratings are picked up again on later library scans.
- The Ratings step has an OMDb card (IMDb, and Metacritic for movies) and an MDbList card (`mdblist_collection_sync`, the key the collection sync already uses) for Rotten Tomatoes critic and audience scores. OMDb stopped returning Rotten Tomatoes scores in November 2026 and never had Metacritic or Rotten Tomatoes for TV series, so neither is offered from OMDb.

## Saving

Each step saves when the admin presses **Save and continue**, **Back** or a rail step, never only at the end:

- The page tracks dirty server settings, feature flags and Discover rows and sends them whole (`ServerSettings` and `FeatureFlagsVM` are always loaded first, because those PUTs replace every field).
- Cards register a saver through `SetupSaverContext` / `useStepSaver` (`setupSaver.ts`). On navigation the page runs every registered saver first, so a key typed but not saved, or a Radarr connection tested but not saved, is not lost.
- **Skip this step** moves on without saving. Basics steps cannot be skipped.
- A saver can throw `StepValidationError` (`setupSaver.ts`); the page shows its message in the footer instead of the generic save error and stays on the step.
- The step id is written to the guide on every move.

## Building blocks

- `SetupPluginCard`: loads the plugin's own field definitions and help text (`GET /settings/plugins/{id}`), shows only the listed `fieldKeys` (module constants in `setupContext.ts`, `PLUGIN_FIELDS`; never inline arrays, they are an effect dependency), saves with `is_enabled: 'true'`, and runs the plugin's connection test when it has one. Plugin saves are per-key upserts, so showing a subset is safe. Other options stay on the Plugins page, linked from each card.
- `SetupRequestServerCard`: Radarr / Sonarr with address, port, API key, URL base, HTTPS, **Use for the Release Calendar** (on by default), then after **Test connection** the quality profile, root folder, minimum availability (Radarr only) and **Search automatically when a request comes in**. The explanations live in `components/Admin/Settings/requestServerText.ts`, shared with Requests → Request Servers. An existing server of that kind is shown read-only with a link to that tab (`/admin/requests/servers`, kept on the server by `resolveAdminPath`), and the Requests step's note names it too.
- `SetupLiveCards`: playlist (presets from `utils/iptvPresets.ts`, shared with the Live TV / Radio pages), TV guide and podcast catalog cards.

## Fixed alongside

- **Save defaults.** `ServerSettingsVM`'s property defaults disagreed with `ServerSetting`'s for 18 fields (hardware acceleration and encoding, streaming profile, tone mapping, HEVC, GPU transcode limit, thumbnail size, …), so a settings PUT that left a field out reset it. They now match, and `SetupGuideSettingsTests` fails if a default VM ever differs from the projection of a default entity.
- **OpenAI connection test.** `OpenAiRecommendationProvider` implements `IPluginConnectionTest` (`GET https://api.openai.com/v1/models`): 401/403 rejected, 429 accepted but no billing or credit. It now tests whichever server the form points at; see `docs/ai-connection.md`.
- **The AI step is the AI page's form.** `SetupAiCard` reuses `AiConnectionFields`, so a model the admin runs themselves can be set up here too. It saves on Save & test and with the step. An untouched step is passed over; one that was started and is incomplete (no key for OpenAI, no address or model for another server) stays put with a `StepValidationError` saying what is missing, and "Skip this step" leaves it. The Done step reads `GET /api/settings/ai/status` instead of looking for a key.
- **New libraries follow the setup.** `CreateLibrary` replaces any default provider that has no key with one that does (`utils/libraryProviderDefaults.ts`: TV metadata falls back from TVDB to TMDB, IMDb ratings from OMDb to TMDB, the second rating Rotten Tomatoes from MDbList, else Metacritic from OMDb for movies, a second rating never repeats the first), and pre-ticks preview thumbnails when they are on server-wide. Its Marker source starts on Online first, then this server, with intro and credits ticked whatever detection is set to server-wide, so a new library gets markers from TheIntroDB out of the box (`docs/online-markers.md`), and the Skip intro & credits step says so.
- The Settings "In-Memory Cache" card was removed: its `cacheSizeLimitMb` had no backend field and was dropped on every save.
- Time zones, metadata languages and IPTV presets are shared modules (`utils/serverSettingOptions.ts`, `utils/iptvPresets.ts`) instead of copies.
