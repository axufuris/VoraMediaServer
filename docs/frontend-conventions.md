# Frontend conventions (`Vora.Web`)

React + TypeScript + Vite + Tailwind. The frontend is independent of the .NET projects and talks to `Vora.Api` over HTTP.

## Top-level file map

```
src/
  api/                  HTTP services (grouped by domain, see below)
    client.ts           axios wrapper + per-server token routing
  components/           Reusable React components (grouped by feature)
  contexts/             React contexts (PlayerContext, ...)
  dialogs/              Modal dialog system (alert/confirm/prompt via useDialog)
  hooks/                Custom hooks (useSignalREvent, ...)
  layouts/              MainLayout (client sidebar + topbar shell), AuthLayout
                        Admin shell lives in components/Admin/Shell/AdminShell
  pages/                Route components (grouped by user role / feature)
  styles/
    tokens.css          Design-token CSS variables + .vora-* utility classes
  theme/                Admin theme system (manifests, ThemeProvider, applyTheme)
  utils/                serverVault, hardwareScanner, ...
  App.tsx               Router + routes registration. Wraps everything in
                        DialogProvider → PlayerProvider → BrowserRouter → ThemeProvider
  main.tsx              ReactDOM entry
```

## `src/api/` — services grouped by domain

API services are grouped by the backend resource they wrap:

```
api/client.ts             axios wrapper - stays at root
api/Auth/                 authService, invitationsAdminService
api/Users/                userService, userImageService, profileService,
                          profileDeviceSettingsService, deviceService
api/Media/                mediaService, libraryService, libraryAdminService,
                          artworkService, actorService, historyService, syncService
api/Collections/          collectionService, collectionAdminService,
                          playlistService, smartListService
api/Streaming/            streamingService, streamingAdminService, overlayService
api/Iptv/                 iptvClientService, iptvAdminService,
                          iptvEpgAdminService, dvrService,
                          dvrPlaybackService, timeshiftService
api/Discovery/            discoveryService, recommendationService, searchService,
                          requestAdminService, calendarService
api/System/               systemSettingsAdminService, emailAdminService,
                          pluginAdminService, taskService, aiStatsService,
                          adminService (dedupe), remoteAccessService,
                          adminNotificationService, featureFlagsService, themeService
```

Frontend services align 1:1 with backend `Vora.Api/Endpoints/*Endpoints.cs` groupings. When adding/splitting a service, mirror the backend grouping.

All HTTP calls go through `apiClient.get/post/put/delete` from `api/client.ts`. **Never** call axios directly from pages. `createServerClient` handles per-server vault/token routing automatically; pass `{ serverId }` in the config when targeting a non-active server. The request interceptor reads the vault entry's token when the request is sent, so a profile switch takes effect without a reload.

**A request to a server names that server's identity, read from the token the request carries** (`api/client.ts`, through the interceptor's own `requestToken`: that server's vault entry, else the active server, else the pending, profile or account token). `profileIdForServer(serverId)` gives the profile id (`sub`, else the vault entry's `profileId`); `userIdForServer(serverId)` gives the account id for `/users/{userId}/…`, the IPTV playlists and the guide (`accountId`, which profile and account tokens both carry, else the stored `user_id`); `tokenClaimsForServer(serverId)` gives the permission claims (`canRecordLiveTv`, `canTimeshiftIptv`, `isAdmin`, `canAddCustomPodcastFeeds`, `accessSchedules`). `profile_token` and `user_id` are the primary server's: paired with another server's `serverId`, the request carries that server's token but names a profile or account it doesn't own, which `AccountOwnershipFilter` answers with 403 (Continue Watching vanished from a second server's Home), and an admin, who passes the filter, gets another account's data. Pass the page's `serverId`; `activeServer.id` where the request goes to the active server (the live TV player, SignalR refreshes, live permissions); and in the player the playing media's `serverId`, so the capabilities sent with a stream (`playbackCapabilities(serverId)`), `usePlaybackCapabilities(serverId)` and the seek and volume steps (`usePlayerKeyboard`'s `serverId`) read the `playback_prefs` of that server's profile. Local keys built from the profile id (`client_home_layout_<profileId>_<deviceId>`, `iptv_prefs_…`, `radio_prefs_…`, `playback_prefs_…`) use the same id, so two servers' copies don't collide. Only sign-in, profile selection, `App.tsx`'s legacy vault migration and local keys with no server behind them (the music nav, the library sort) read `profile_token` or `user_id` directly.

## `src/components/` — grouped by feature

```
components/Common/        Modal, ArtworkPicker, IconSelect, RuleTreeEditor.
                          Modal supports a `surface="light"` variant for admin
                          modals that should pick up the active theme.
components/Layout/        SearchBar, ServerManagerModal
components/Media/         EpisodeRail, EpisodeList, SeasonPills, MediaExtrasRow,
                          RecommendationRow, EditMetadataModal,
                          MusicMetadataEditModal
components/Collections/   AddToCollectionModal, CreateCollectionModal,
                          CloneCollectionDialog, EditCollectionModal,
                          ReorderCollectionModal, AddToPlaylistModal
components/Home/          HomeCustomizeModal, SmartListRow
components/Discovery/     DiscoveryCustomizeModal
components/Admin/         AdminNotificationBell, UserAccessModal,
                          IptvChannelsModal, IptvPlaylistEditModal,
                          IptvEpgSourceEditModal, IptvEpgDiagnosticsModal
components/Admin/Shell/   AdminShell (replaces the old AdminLayout),
                          TopAppBar, SidebarV2, Breadcrumb, ServerSwitcher,
                          GlobalSearchTrigger, ActivityPill, AccountMenu,
                          SearchPalette (Cmd-K),
                          adminNavData.tsx (single source of truth — both
                          SidebarV2 and SearchPalette consume this list)
components/Admin/Primitives/
                          PageHeader, Section, StatCard, EntityCard, ListCard,
                          HealthBadge, StatusDot, EmptyState, FieldLabel,
                          WithInfo, InfoTip (the "i" beside a field that
                          explains it). These are what
                          admin pages compose against; don't hand-roll new
                          card / header / badge styles.
components/Admin/Devices/ DeviceTable, DeviceNicknameEditor (the Authorized
                          Devices page), deviceList.ts (its search, last-user
                          filter and grouping)
components/Admin/Features/
                          FeatureToggle (per-feature on/off pill),
                          FeaturePluginList (groups plugins by type with
                          accent section headers), FeatureTabs (admin
                          page sub-tabs)
components/Admin/Settings/RemoteAccessTab, EmailTab, StorageTab (tabs
                          of Settings), RequestServersTab (mounted by
                          RequestServersPage), requestServerText
components/Admin/Settings/Server/
                          useServerSettingsForm and the pieces of the server
                          settings (General, Playback, Scanning, Markers,
                          Thumbnails, TrashRetention)
components/Admin/ExternalConnections/
                          WebhooksTab and its tiles, modal and deliveries
                          (the Incoming Webhooks tab of Webhooks & API Keys)
components/Admin/Integrations/
                          ApiKeysTab, OutgoingWebhooksTab and their modals
                          (the API Keys and Outgoing Webhooks tabs)
components/Player/        GlobalVideoPlayer, LiveTvPlayer
components/Player/Controls/ PlayerButtons (PlayPauseButton, SkipButton,
                          VolumeControl, FullscreenButton, MaximizeButton,
                          CloseButton), useAutoHideControls, useFullscreen
components/Player/Panels/ PlayerSettingsPanel, UpNextOverlay,
                          LiveTvInfoPanel, LiveTvRecordModal
components/Media/         MediaInfoDialog (Get info: shared by the player and the
                          media details page), FixMatchModal
components/Iptv/          GuideProgramModal
components/Dvr/           DvrSessionCard
```

All folder names are PascalCase. Files use PascalCase for components, camelCase for hooks/utilities.

## `src/pages/` — grouped by user role

Filename prefixes (`Admin*`, `Client*`) have been stripped — the folder already conveys the role. Names like `HomePage`, `SettingsPage`, `MediaDetailsPage` may appear in multiple folders (admin vs client) — they're disambiguated by the import path.

```
pages/Auth/               LoginPage, RegisterPage, SetupPage
pages/Profile/            AccountSettingsPage, ProfileSelectionPage
pages/Admin/              DashboardPage, AiStatsPage, HistoryPage,
                          MusicHistoryPage, PluginsPage, RequestsPage,
                          SettingsPage, UserManagementPage, DedupePage,
                          AuthorizedDevicesPage, ProfileClientSettingsPage,
                          AppearancePage,
                          MediaTrashPage, ExternalConnectionsPage
                          (Incoming Webhooks, Outgoing Webhooks and API
                          Keys tabs), ScanningPage, RequestServersPage
pages/Admin/Libraries/    CreateLibrary, ManageLibrary
pages/Admin/SmartLists/   SmartListsPage, SmartListEditorModal (+ smartListForm.ts)
pages/Admin/Discovery/    DiscoveryPage
pages/Admin/Features/     ForYouPage, ReleaseCalendarPage, DvrPage
pages/Admin/Iptv/         IptvPage (renders Live TV + Internet Radio via prop)
pages/Admin/Podcasts/     PodcastsAdminPage
pages/Admin/Tasks/        TaskDashboard
pages/Admin/Overlay/      OverlayEditor
pages/Client/             HomePage, LibraryPage, LibraryDashboard, SearchPage,
                          SettingsPage, WatchlistPage, RecommendationsPage,
                          CalendarPage, ProfileHistoryPage
pages/Client/Media/       MediaDetailsPage, ActorDetailsPage
pages/Client/Collections/ CollectionsPage (Home tab only), CollectionDetailsPage
pages/Client/Playlists/   PlaylistsPage, PlaylistDetailsPage
pages/Client/Discovery/   DiscoveryPage, DiscoveryActorPage,
                          DiscoveryDetailsPage, DiscoveryViewAllPage
pages/Client/LiveTv/      LiveTvPage, LiveTvGuide, DvrDashboard
```

Tab-host pages and the `embedded` prop — Home's tabs, Discover, For You, the watchlist — are in [`docs/frontend-client-ui.md`](frontend-client-ui.md).

## Dialog system — replaces all `alert/confirm/prompt`

Use `useDialog()` from `src/dialogs/`. The provider is mounted globally in `App.tsx`.

```tsx
import { useDialog } from '../../dialogs';

const dialog = useDialog();

await dialog.alert('Saved.');
const ok = await dialog.confirm({
    title: 'Delete?', message: 'This cannot be undone.',
    confirmText: 'Delete', cancelText: 'Cancel', tone: 'danger'
});
const name = await dialog.prompt({ message: 'New name', defaultValue: '' });
```

Use this anywhere you'd otherwise reach for `window.alert/confirm/prompt`. **Never** use the native ones; they don't fit the player overlay z-index and look broken in our shell.

The dialogs render into one host element the provider keeps, which sits in `document.body`, or in `document.fullscreenElement` while the browser is in fullscreen (the video and Live TV players' `useFullscreen`), since nothing outside that element shows then. Going in or out of fullscreen moves the host, never the dialogs in it, so an open prompt keeps its text, its focus and its opener (a portal given a new container remounts what it holds). A fullscreen `<iframe>` or `<video>` (a YouTube trailer's own fullscreen button, a native video fullscreen) shows nothing but itself and cannot hold a dialog, so the host stays in the page and the provider leaves fullscreen as a dialog opens, so it is seen. Their Escape, Enter and Tab listener runs in the capture phase. Escape cancels and claims the key, so a page `Modal` under a dialog stays open. A held Escape (`repeat`) is claimed and does nothing, so holding Esc or Back closes one layer, never the dialog and the modal under it; the modal stack, the players' layers and every other Escape handler do the same (`useModalEscape`, `useEscapeToClose`, `NowPlayingShell`, `NowPlayingAudioPanel`, `SynthStyleMenu`, `PhoneNavDrawer`, `IconSelect`, `DeviceNicknameEditor`, `MusicSearchToggle`, `ActionMenu`), so each press steps back one layer. A browser that never sets `repeat` (some TV browsers) sends a held key as fresh presses; a dialog still answers only a press that began while it was on top: the provider follows which keys are down (`keydown` / `keyup`, all let go when the window loses focus), and an Enter or Escape already down when a dialog opens or comes back to the top does nothing in it until that key is let go. A key counts as down only for a second after its last `keydown`, and a press that comes more than a second after the one before it is a fresh press, because a `keyup` can go missing: macOS sends none for an Enter pressed with Cmd held, and some TV browsers send none at all. So a lost `keyup` costs at most a second, and Enter is never dead in a dialog. The other layers have only `repeat` to go on. Tab is left to the browser inside the dialog, so it moves between a date or time field's own parts and goes on from wherever a click left the browser's place (a click on plain text leaves focus on the dialog's root or the page body, and the browser goes on from the click); the trap steps in only on Tab from the last control (to the first), Shift+Tab from the first (to the last, the last shown radio of a group with none checked), or a Tab while a control outside the dialog has focus, and a `focusin` outside it while it is on top pulls focus back in, to the first control or, after a Shift+Tab, the last (`keepTabInside`, `keepFocusInside`, `utils/focusTrap.ts`). A date, time, `datetime-local`, month or week field at either end is left to the browser too, since its parts cannot be seen from script; Tab out of its last part lands outside and is pulled back. A Shift+Tab left to the browser counts for the pull-back only until that key's task is done, so a Shift+Tab that stayed inside a date field never sends a later stray focus to the last control. Only focus that lands inside the app (`#root`, `[data-vora-portal]`, `[data-vora-dialog-host]`) is pulled back: a password manager's inline menu (an iframe or custom element on `<body>` or `<html>`) keeps it. A dialog opens on its confirm button and a prompt on its field, but a danger confirm (`tone: 'danger'`) opens on Cancel, the safe choice, as the TV apps' confirm dialogs do. The dialog's root takes focus (`tabIndex={-1}`, no ring), so a click on its text puts focus on the dialog itself, in the page and in a fullscreen player alike (the player's root would take it otherwise). Enter confirms only from the confirm button, a prompt's one-line field and, except in a danger confirm, the dialog itself or the page body; in a danger confirm only the focused confirm button deletes. On any other control in the dialog, Cancel or a multi-line field, Enter is left to that control, so tabbing to Cancel of a delete and pressing Enter cancels it, and an Enter on a control outside the dialog is swallowed. A held Enter is swallowed until it is let go and pressed again after the dialog opened or came back to the top (an Enter flagged `repeat` with no fresh press since is swallowed too), so holding OK on a Delete button never answers the dialog it opens, even where `repeat` is never set, while a held Enter in a multi-line prompt keeps adding lines once it began there. No key is acted on while an input method is composing (`isComposing`, or `keyCode` 229, which Safari sends with the Enter that ends a composition). A dialog gives focus back to the element focused when it opened, if nothing else took focus as it closed. `alert`, `confirm` and `prompt` read that element when they are called and keep it on the dialog's state (`FocusOrigin`), not in an effect, because under `StrictMode` (`main.tsx`) the effect runs twice and the second run found the dialog's own button. With it they record its focusable ancestors (`focusOriginOf`), and when the opener has left the page or can no longer take focus (disabled, `display: none`) focus goes to the nearest of those that can (`returnFocusTo` focuses each in turn and stops at the first that `document.activeElement` then is): Record this episode closes `LiveTvRecordModal` and alerts in one go, so the alert's opener is gone when it closes and focus goes to the Live TV player's root (`tabIndex={-1}`), where the player's keys work, and any page `Modal` that closes and alerts at once lands the same way. A dialog opened as another closes (a confirm, then an alert saying it is done) finds focus still in the closing dialog or on the body, so it takes that dialog's opener as its own and gives focus back there too. A dialog closes only itself (by its id), never whichever is on top.

**Focus in a dialog is a fill, never a ring, in the client and the admin alike.** Rendered into `document.body`, a dialog sits outside `[data-vora-client]` and `[data-vora-admin]`, so their focus rules never reached it and Edge drew its own outline round a tabbed-to Cancel. Its root carries `data-vora-portal`, which in `tokens.css` takes the client's `vora-focus-fill` rules and its field ring and nothing else: no font, colour or canvas, so a dialog looks as it always did until something in it is focused. Cancel is a `vora-focus-fill` (the `--vora-accent-500` fill); the confirm button rests as a fill, so it carries `data-filled="true"` and focuses as the deeper 65% mix with `--vora-text-primary`, of `--vora-accent-500`, or with `data-tone="danger"` / `"success"` of `--vora-danger-500` / `--vora-success-500`. The prompt's field takes the ring every client field has (`[data-vora-client] *:focus-visible`: 2px of `--vora-accent-500`, 2px out). Wrapping the dialog in `data-vora-client` instead would have changed its font and smoothing and given its overlay the canvas background. In fullscreen the host sits in the player, inside `[data-vora-client]`, so the host carries `data-vora-dialog-host`, which puts back what it would have from the page: the default font family, feature and variation settings, the browser's own smoothing and `CanvasText`. Anything else portalled to `document.body` does the same: `TrailerOverlay` carries `data-vora-portal` and its Close pill is a `vora-focus-fill` with its resting colours as classes (an inline style would beat the fill).

## Shared modal primitives

`Modal`, `ModalHeader`, `ModalBody`, `ModalFooter` from `components/Common/Modal.tsx` provide the overlay/card scaffold for all in-page modals (Edit Collection, Edit Metadata, etc.). They handle Escape key (one open modal answers it, and not when something already claimed it), optional backdrop dismiss, surface color, size, z-index, and overlay padding. Use them instead of hand-rolling `fixed inset-0` overlays. **One open-modal stack.** `Modal`, `MediaInfoDialog`, `GuideProgramModal`, `LiveTvRecordModal`, `TrailerOverlay`, the admin's Ctrl+K `SearchPalette`, `useNoticeModal`, `MarkerEditorModal`, `ShowtimesLocationModal`, `SmartPlaylistEditorModal` and `AccountPanel` register their card in `useModalEscape` (`hooks/`), and Escape goes to the topmost entry whose card is not left under a full-size player (`isUnderFullPlayer`), so a dialog inside the music screen answers even when a page modal was opened under it later. A modal is registered in a layout effect, and one whose card holds another open modal's card goes below it: a parent and the child inside it opening in one commit (the child's effect runs first) still close child first. A modal that keeps its Escape (`closeOnEscape={false}`) stays in the stack and holds Escape for the ones under it. A hand-built modal that should take part calls `useModalEscape(cardRef, open, onClose)`, and `useFocusTrap(cardRef, open)` and `useFocusReturn(open)` (`hooks/useModalFocus.ts`) keep Tab inside it and give focus back to its opener when it closes (`useFocusReturn` reads the opener as `open` turns true, so a modal that stays mounted while closed works too). `Modal`, `MediaInfoDialog`, `GuideProgramModal`, `useNoticeModal`, `MarkerEditorModal`, `ShowtimesLocationModal` and `SmartPlaylistEditorModal` use the trap; `TrailerOverlay` (which opens on Close), `LiveTvRecordModal` (which opens on Record this episode, as the TV apps' record dialogs do) and `SearchPalette` use all three, so Ctrl+K over an admin modal takes focus and Escape closes the palette only. `AccountPanel` is in the stack for Escape only (`escapeCloses` holds it while a modal of its own is open). Every hand-built overlay's card carries `role="dialog"` and `aria-modal="true"`. Only the stack's top modal traps Tab and pulls focus back, so a modal over another never has focus pulled down into the one under it; nor does one that is inert, under a full-size player, under a dialog (`[data-vora-dialog-host] [aria-modal="true"]`), or has lost focus to a `role="dialog"` or `aria-modal` layer outside the stack (a dialog, or a hand-built overlay that is not registered). A modal with nothing to tab to holds focus on its card, which gets `tabindex="-1"` while it has focus (`focusLayer`, the same step that puts focus back on a card once a player is minimised); cards carry no `tabindex` of their own, so a click on a modal's text leaves the browser's place where the click was and Tab goes on from there. The trap steps in only at its ends and from outside, and pulls back a `focusin` outside it, as the dialogs' does (above). The trap goes round `tabbablesIn` (`utils/focusTrap.ts`): controls that are drawn (not `hidden`, `display: none`, `visibility: hidden` or folded in a closed `<details>`) and not disabled, positive `tabindex` first as the browser orders them, one stop per radio group (its checked radio, else its first), `audio`/`video` with `controls` included, and `[data-focus-sentinel]` left out. `LiveTvRecordModal` and `GuideProgramModal` hold both record buttons (a ref, and `aria-disabled` so focus stays on them) while the request is out, so a double press schedules once, and `LiveTvRecordModal`'s retention list is named by its label. **Escape cannot reach a focused cross-origin frame**: keys pressed inside the YouTube or Vimeo player go to that page, so `TrailerOverlay` keeps its Close pill reachable just before the frame and puts a `tabIndex={0}` sentinel after it that sends focus to Close, so Tab out of the frame's last control comes back to Close instead of the browser's own controls and then the page behind, and Shift+Tab out of its first lands on Close, the element before it. Tab from Close goes into the frame's first control. Shift+Tab from Close (or from outside the overlay) puts focus on that sentinel and leaves the key to the browser (`passesFocusOn` tells the sentinel not to send it back), so the browser steps back into the frame at its last control. It also uses `useInertUnderFullPlayer`, so it is never modal or active behind a full-size player, and closes when a player comes up over the page while it is open (`useCloseWhenCovered`, the rule `useCloseWhenPlayerExpands` gives the guide's programme modal), which takes the frame out and stops the trailer.

**Z-index convention.** The MainLayout header is `z-[100]`. Modal overlays must sit above it. The `Modal` primitive defaults to `z-[200]` and supports `z-[210]` for nested modals. If you write a handwritten overlay anyway, use `z-[200]+`. Full-screen players are at `z-[99999]` (`z-[100000]` for the audio screens) and dialogs (`useDialog`) at `z-[100001]`, over them; a dialog outside a player that has to sit over it carries `data-vora-over-player` (`utils/playerLayer.ts`). Keep that band for those three: a layer inside a player's root is stacked within the root, so it needs only to beat the player's own layers (`LiveTvRecordModal` is `z-[9100]`, over the Live TV player's own layers, the highest of which is `z-[9003]`).

**Token-only colors.** Modal contents use `var(--vora-bg-raised)`, `var(--vora-text-primary)`, `var(--vora-accent-500)`, etc. — never raw Tailwind palette classes. The `Modal` primitive itself accepts `surface="light"` for the admin-aware variant; client modals use the default surface.

`ArtworkPicker` from `components/Common/ArtworkPicker.tsx` is the shared poster/backdrop picker used by `EditMetadataModal` and, through `components/Collections/CollectionArtworkPanel.tsx` (Your artwork / Vora posters pills, provider fetch, selection lock), by both `CreateCollectionModal` and `EditCollectionModal`. It handles upload, add-by-URL, delete, sort-current-selection-first, and provider-fetch via slot props. See `docs/vora-posters.md` for how Create stages artwork until the collection exists.

The media tile system (`MediaCard`, `MediaRow`, `MediaGrid`, `DetailHero`, captions, sizing tokens) and the player shared primitives are in [`docs/frontend-client-ui.md`](frontend-client-ui.md).

The admin shell and its design tokens, the admin theme system, and the admin nav data are in [`docs/frontend-admin.md`](frontend-admin.md).

## Routing & state

- **Routing:** `react-router-dom`. Routes are wired in `App.tsx`. A client page reached on a particular server is mirrored under `server/:serverId` inside the client layout (`/server/<id>/media/…`); admin pages under `/admin/server/:serverId`. Any link that builds a server-scoped path needs that mirror. A path with no route falls to the `*` route, which quietly redirects to the home page: that is how Account settings and Play history in the profile menu, and the Settings buttons that also opened them, sent people home (issue #142). The server's own address, `/server/<id>`, is Home: without that index route, "Back to client" in the admin account menu showed the layout with an empty page (issue #164). A page on that mirror hands the id to each service call as its `serverId` argument. Many calls also take an optional profile id in the slot before it. Both are plain strings, so a server id in the wrong slot still compiles, and it only breaks on the mirror, because the plain route has no id to pass. Account settings did that with `getPlaylists`: under `/server/<id>/account` the API refused `profileId=server_<n>` with a 400 (discussion 244).
- **Pages load on demand** through `lazyPage` (`utils/newBuild.ts`), never bare `lazy`. A tab opened before a server update still asks for the old build's page files, which are gone; `lazyPage` reloads the tab once (`new_build_reload_at` in `sessionStorage` stops a loop), and `PageErrorBoundary` around the routes shows Reload / Go to Home for anything that still fails, instead of React clearing the screen. The server sends `index.html` as `no-cache` and the hashed `assets/` files as immutable (`WebClientFileCaching`).
- **Realtime:** `@microsoft/signalr` client → see `docs/realtime.md`.
- **Styling:** Tailwind (with PostCSS + Autoprefixer). Use `cursor-pointer` on every clickable element.
- **State management:** none formalized. Ask before introducing Redux/Zustand/React Query.
- **Other libs in use:** `hls.js` (HLS playback), `react-rnd` (resizable/draggable, used by `OverlayEditor`).

Remote-control (D-pad) navigation and row hover are in [`docs/frontend-client-ui.md`](frontend-client-ui.md).

## Lint must be clean

`npx eslint src` finishes with **no errors and no warnings**. There is no tolerated baseline — fix a problem where it is, including in files a change didn't otherwise touch, and don't silence a rule with an `eslint-disable` comment. The React Compiler rules catch real bugs here, not style:

- **`set-state-in-effect`** — resetting state when a prop changes. Derive it instead (`ArtImage` tracks *which* `src` failed; `LiveTvHubPage` computes the effective tab), key async results by what they were fetched for (`ActorDetailsPage` credits, `LibraryPage` recommendations, `MediaDetailsPage` quality media), or adjust during render behind a guard (`MediaDetailsPage` closing overlays when `id` changes). Setting state inside a promise callback is fine.
- **`exhaustive-deps`** — before adding a missing dependency, check that its identity is stable, or the effect re-runs. `DialogProvider` rebuilt its `api` object every render, so adding `dialog` to the live TV stream effect would have restarted the stream whenever any dialog opened; the fix was memoising the api, not skipping the dependency.
- **`purity`** — no `Date.now()` during render. `LiveTvGuide` keeps the current time in state on a one-minute interval and derives both the now line and the current-programme sort from it.

## Conventions you must follow

- **Strict TypeScript.** Never leave `any` or `unknown` in the code.
- **No `alert/confirm/prompt`.** Use `useDialog`.
- **`cursor-pointer` on every clickable element** (button, anchor, click handler on a div).
- All API calls through `apiClient` (or a service that wraps it), and a server's profile id, account id and permission claims from `profileIdForServer` / `userIdForServer` / `tokenClaimsForServer`, never from `profile_token` or `user_id` (see `src/api/` above).
- localStorage keys: see `docs/auth-and-devices.md`. Don't invent new ones in a vacuum. **`is_server_admin`** is the canonical admin flag — `is_admin` is dead.
- Device headers (`X-Vora-Device-Id`, `X-Vora-Client`, `X-Vora-Device`, `X-Vora-Device-Type`, `X-Vora-OS`) are set automatically in the `client.ts` interceptor. Don't set them by hand.
