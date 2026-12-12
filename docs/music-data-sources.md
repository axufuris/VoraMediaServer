# Music data sources: ListenBrainz, MusicBrainz, Last.fm

Where an artist's listeners and plays, its songs' and albums' popularity, its genres and biography, its similar artists and each profile's scrobbles come from. The music domain itself is in [`music-and-audio.md`](music-and-audio.md).

## Why not Last.fm

Last.fm now gives API keys to paid Pro subscribers only. A key without Pro answers `auth.getToken`, `auth.getSession`, `track.scrobble`, `track.updateNowPlaying` and `track.removeNowPlaying`; everything else (`artist.getInfo`, `artist.getTopTracks`, `artist.getSimilar`, …) is error 33. So the defaults are two open services that need no key, and Last.fm is an optional extra (issue #403).

## The plugins

| Plugin id | Class | Gives | Needs |
| --- | --- | --- | --- |
| `listenbrainz_listening` | `ListenBrainzListeningDataProvider` | listeners and plays per artist, song and album popularity, similar artists, scrobbling and Now Playing | nothing; a user token adds the artist's top lists (see below) |
| `musicbrainz_metadata` | `MusicBrainzMetadataProvider` | the artist's MusicBrainz id, genres and tags, a Wikipedia biography | nothing |
| `lastfm_listening` | `LastFmListeningDataProvider` | Last.fm scrobbling; Last.fm figures, tags, biography and similar artists where ListenBrainz has none (Pro keys only) | `api_key`, `api_secret` |

All three are system plugins, on by default. ListenBrainz and MusicBrainz work with no settings; Last.fm counts as usable only once it has a key (`IsConfiguredAsync`), so a new server never calls it and a server that already had a key keeps scrobbling to it.

**Interfaces** (`Vora.Plugins/Interfaces`): `IListeningDataProvider` (`IsConfiguredAsync`) is the base. A plugin adds what it can do: `IScrobblingProvider` (scrobble and Now Playing with a per-profile credential), `IWebAuthScrobblingProvider` (Last.fm's token/session sign-in), `IUserTokenScrobblingProvider` (ListenBrainz's pasted token, checked with `ValidateTokenAsync`), `IArtistPopularityProvider` and `ISimilarArtistProvider` (both take an `ArtistQuery(Name, MusicBrainzId)`; for popularity it also carries the library's `RecordingMusicBrainzIds` and `ReleaseGroupMusicBrainzIds` for the artist). `IArtistInfoProvider` (tags and biography) and `IMusicBrainzArtistSearch` (name → candidates with scores) are MusicBrainz's.

**Choosing a provider.** `MusicDataSources` (`IMusicDataSources`, Application) lists the enabled, configured plugins for each job in a fixed order: ListenBrainz, MusicBrainz, Last.fm, then anything else. The popularity refresh takes the artist's totals from the first that has the artist, and each top list (songs, albums) from the first that has one: ListenBrainz sends lists for songs and albums with MusicBrainz ids even without a token; when the library has none, it sends no lists and a Last.fm Pro key behind it fills them. Similar artists use the first that answers.

## Finding an artist's MusicBrainz id

ListenBrainz knows artists by MusicBrainz id. `ArtistMusicBrainzIds.ResolveAsync` uses the artist's stored id (from tags or an earlier lookup); otherwise it searches MusicBrainz (`artist:"<name>"`) and takes a candidate only when its normalised name (`MusicNameKey`) equals the artist's and its score is at least 90. Two equally scored namesakes are no match. A miss is remembered for 7 days in memory so the same name is not searched again; a search MusicBrainz did not answer is not remembered. The popularity refresh stores a found id on the artist unless that field is locked; the artist page and the Discover Mix store it through `IMusicBrainzIdCache`.

## Popularity refresh

`MusicPopularityRefresher` (nightly for artists not refreshed in 30 days, at most 500 a run; **Refresh popularity** on a music library's Manage page for all of them) does, per artist:

1. Resolve the MusicBrainz id. MusicBrainz often answers "busy" (503) for a moment, so a lookup it did not answer is asked again after 10 s, 30 s and 60 s (`BusyRetryWaits`); when it is still not answering, MusicBrainz is left out for the rest of the run (as a provider out of API calls is) and the run goes on: an artist with a stored id still goes to ListenBrainz, and one without is asked of the other sources (Last.fm) by name. Such an artist keeps its old stamp so the next run resolves its id, and when no source knows it by name its figures are left as they are (not cleared). Its artist lookup in step 3 gets the same waits before the run goes on without it.
2. Popularity from the first provider that knows the artist: its listeners, plays, tags and biography. When its top songs or top albums are empty, the next providers are asked only for the empty list (`AskPopularityAsync`), and each song and album records the provider its figure came from; one that does not answer then is left out for the rest of the run without stopping it. ListenBrainz: `POST /1/popularity/artist` for the totals (`total_user_count` → listeners, `total_listen_count` → plays); `POST /1/popularity/recording` (`recording_mbids`) and `POST /1/popularity/release-group` (`release_group_mbids`) for every song and album of the artist that has a MusicBrainz id, at most 1000 ids a request, no token needed and no top-list cut-off (an id ListenBrainz has no listens for answers nulls and gets no figure); then, with a token, `top-recordings-for-artist` (up to 100) and `top-release-groups-for-artist` (up to 50), which also match songs and albums without ids by name. A provider that fails is left out for the rest of the run (logged at Debug); when every one has failed the run stops with one warning.
3. Tags and, only when the artist has no biography and it isn't locked, a biography from MusicBrainz (`?inc=genres+tags+url-rels`). Tags are genres by votes, then folksonomy tags with at least 2 votes, at most 10, staged with source `musicbrainz`. The biography follows the artist's Wikidata link to the Wikipedia article in the server's metadata language, English when there is none, and keeps the summary's extract (`type: standard` only).
4. Apply: songs match a top recording by MusicBrainz recording id (from the file's `MusicBrainz Track Id` tag, `Track.MusicBrainzRecordingId`), then by normalised title; albums match a release group by `Album.MusicBrainzId`, then by title. Each artist, album and song row records where its figures came from (`PopularitySource`: `ListenBrainz` / `LastFm`); a refresh that finds nothing clears them. `Artist.BiographySource` is `Wikipedia` or `LastFm`, and is cleared when an admin edits the biography.

**ListenBrainz's top lists need a token.** Since late 2026 `top-recordings-for-artist` and `top-release-groups-for-artist` answer 401 to anonymous callers. The plugin sends the optional `read_token` setting, or else the token of any profile that linked ListenBrainz (`IListeningTokenSource`). Without either it does not ask for the top lists: artists keep their totals, songs and albums with MusicBrainz ids still get theirs from the per-id lookups, and songs and albums without ids get none. The token can be set in Plugins → ListenBrainz, on the Setup Guide's Music info step, or from Docker as `Vora__PluginSettings__listenbrainz_listening__read_token` (the Unraid template's **ListenBrainz: read_token**; seeded only while the setting is empty, `ListenBrainzEnvSeedingTests`).

The web shows the source's mark beside every figure (`PopularityCount`, `PopularitySourceMark`; `--vora-listenbrainz-orange` / `-purple` beside `--vora-lastfm-red`) and credits the biography's source under **About**. A figure with no source (an older server) is shown as Last.fm's.

## Similar artists

`MusicRecommendationManager.GetSimilarArtistsAsync` (artist page, cached 30 days in `ArtistSimilarities` with `SimilarArtistMusicBrainzId` and the source) and the weekly Discover Mix ask ListenBrainz's labs endpoint (`labs.api.listenbrainz.org/similar-artists/json`, algorithm `ListenBrainzListeningDataProvider.SimilarArtistsAlgorithm`). Scores are scaled so the closest is 1, and the artist itself is dropped. Results map to library artists by MusicBrainz id first, then by name.

## Scrobbling

Each profile links its own accounts under **Account → Connections**: ListenBrainz by pasting the user token from https://listenbrainz.org/settings/, Last.fm by its sign-in flow (shown only when the Last.fm plugin has a key, or the profile is already connected).

- `PUT /api/music/listenbrainz/link` `{ token }` checks the token with `GET /1/validate-token` and stores it with the user name it belongs to (`UserProfile.ListenBrainzToken` / `ListenBrainzUsername`). 400 when ListenBrainz refuses it or the plugin is off, 502 when ListenBrainz did not answer. `DELETE` forgets both.
- `GET /api/music/scrobbling` returns, per service, whether it is available on this server, whether the profile is linked, and the user name. The token is never returned; `UserProfileVM` carries the user name only.
- A play that counts (the rules in **Recording a play**, `music-and-audio.md`) goes to every service the profile linked; Now Playing likewise. ListenBrainz gets `listen_type` `single` / `playing_now` with the artist, title, album, duration and the recording, release group and artist MusicBrainz ids where known, `submission_client` `Vora`.
- Profiles are backed up whole (`users.profiles`), so the link survives a restore.

## Last.fm without Pro

Error 33 closes `LastFmProGate` (a singleton) for 24 hours: no Last.fm read calls go out, the refresh moves on to the next provider, and one Information line says why. Scrobbling is not affected. A rejected key (error 10) or a rate limit leaves Last.fm out for the rest of that run.

## Pacing

`HostRequestPacer` (singleton) keeps one request in flight per host and leaves at least 1 s between them (1.1 s for musicbrainz.org), measured from the end of one to the start of the next, shared by every client and caller in the process. `HostPacingHandler` is added to the MusicBrainz, ListenBrainz and Wikimedia `HttpClient`s inside the standard resilience handler, so a retry waits its turn too. They send `Vora/<version> ( https://github.com/axufuris/VoraMediaServer )` as the User-Agent, which MusicBrainz requires.
