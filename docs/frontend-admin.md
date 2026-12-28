# Admin UI (`Vora.Web`)

The admin side of the frontend: the admin shell and its design tokens, the admin theme system, and the admin nav data. The folder layout, dialogs, and the rules every frontend change follows are in [`docs/frontend-conventions.md`](frontend-conventions.md).

## Admin shell + design tokens

The admin section (`/admin` and `/admin/server/:serverId`) is rendered inside `components/Admin/Shell/AdminShell.tsx`, which composes the top app bar, the sidebar (`SidebarV2`), and the routed page outlet. The old `layouts/AdminLayout.tsx` is a deprecated stub (look for `// DEPRECATED` or `Safe to git rm`) and is no longer referenced.

**Design tokens.** All admin colors, spacing, radii, shadows, motion, and layout dimensions are CSS variables defined in `styles/tokens.css`. They're prefixed `--vora-*` (`--vora-bg-canvas`, `--vora-text-primary`, `--vora-accent-500`, `--vora-radius-md`, etc.). The `:root` block in `tokens.css` is a first-paint fallback only — the active theme overrides them via JS once `ThemeProvider` mounts.

**Semantic utility classes** in `tokens.css` for hand-authoring:

- `.vora-card`, `.vora-card-interactive` — admin card surfaces (with hover lift)
- `.vora-button-primary`, `.vora-button-secondary` — accent and neutral buttons
- `.vora-input` — text/number/select inputs
- `.vora-page-header` — the sticky page-header strip (used by `PageHeader` primitive)
- `.vora-skeleton` — the shimmering load placeholder

Prefer these over hand-rolling `bg-[var(--vora-...)]` chains; reach for the `var(--vora-*)` directly only when composing inside another Tailwind expression.

**`data-vora-page` marker.** Every admin page (and `pages/Client/LibraryDashboard`, which is admin-flavored) wraps its root in `<div data-vora-page="">`. That's a value-less marker that scopes the page-surface CSS rule in `tokens.css` to "this is the page's primary surface, paint it with `--vora-bg-canvas`." Don't omit it — the page will render with no background.

**Building an admin page.** Compose with `Primitives/`: `PageHeader` (title + actions strip), `StatCard` / `EntityCard` / `ListCard`, `HealthBadge`, `StatusDot`, `EmptyState`. Group inputs into sections with the `vora-card p-6` surface. The `FeatureTabs` primitive handles tabbed sub-sections inside a page.

**Folder fields** use `FolderBrowser/FolderPathInput`: a path box plus **Browse**, which opens `FolderBrowserModal` on the server's file system. For a single-path setting the picked folder fills the box (`onChange`). A form that collects a list of folders passes `onBrowseSelect`, so a picked folder goes straight into the list and the box stays for typed or pasted paths: the library folders on Create Library and Manage Library do, through the same duplicate check as **Add path**.

## Admin theme system

`ThemeProvider` from `theme/ThemeProvider.tsx` is mounted inside `BrowserRouter` in `App.tsx` and exposes `useTheme()` with `{ active, builtInThemes, isLoading, isSwitching, setActive }`. Built-in manifests live in `theme/themes/` (`voraDefault.ts`, `voraDark.ts`, `voraOcean.ts`); the schema is in `theme/types.ts`.

On mount, the provider:
1. Applies localStorage / URL-param / default manifest to `:root` for the first paint.
2. Calls `/api/admin/themes/active` to learn the server's persisted theme.
3. If it's a plugin theme (not bundled), fetches `/api/admin/themes/{id}/manifest`, hydrates `assetsBaseUrl`, applies it.

`setActive(id)` is async — optimistically applies + writes localStorage + POSTs to the backend; reverts on backend failure. Live propagation across browsers is via the `AdminThemeChanged` SignalR event.

URL escape hatch: append `?theme=<id>` to any URL to preview without persisting.

Authoring a new built-in theme: see the row in `docs/architecture.md`. Plugin-shipped themes don't touch frontend code at all — see `docs/admin-theme-bundles.md`.

## Admin nav data (single source of truth)

`components/Admin/Shell/adminNavData.tsx` exports `ADMIN_NAV` (the canonical list of admin pages with `label`, `pathTemplate`, `icon`, `section`, optional `keywords` for the palette, optional `requires: 'ai'` runtime gate). Both `SidebarV2` and `SearchPalette` consume this list. **Add a new admin page in exactly one place** — it will appear in the sidebar with the right icon/section and in the Cmd-K palette with the right keywords automatically. Same file exports `Icons` (the SVG-path map) and `resolveAdminPath(template, serverId)` (the `/admin/...` → `/admin/server/<id>/...` rewriter).

The sidebar's **Sign-in Providers** entry (`/admin/sign-in-providers`, `key` icon) is one such line in `ADMIN_NAV`; the page is described in `docs/sso.md` (The web app).

## External Connections

`pages/Admin/ExternalConnectionsPage.tsx`: one page for the services Vora talks to, in the sidebar's Server section right after Plugins (`External Connections`, the `radio` icon). It replaced two places: the **Library Updates** page (it sat under Library) and the **Request Servers** tab of System Settings. A page header, then the shared `FeatureTabs` strip with two tabs. **The active tab is in the address**, so another page can link straight to one:

| Tab | Address | Mounts |
| --- | --- | --- |
| **Request Servers** (the default) | `/admin/external-connections/request-servers` | `components/Admin/Settings/RequestServersTab.tsx` |
| **Webhooks** | `/admin/external-connections/webhooks` | `components/Admin/ExternalConnections/WebhooksTab.tsx` |

- **Routes.** One route per scope in `App.tsx`, `external-connections/:tab?`, under `/admin` and under `/admin/server/:serverId`. Links are built with `resolveAdminPath('/admin/external-connections/<tab>', serverId)` so they keep the server. The bare `/admin/external-connections` and a tab the page doesn't know redirect to the Request Servers tab with `<Navigate replace>`, so Back does not return to the address that redirected. Clicking a tab pushes its address, so Back returns to the tab before.
- **Old addresses.** `/admin/library-updates` and `/admin/server/:serverId/library-updates` redirect (replacing) to the Webhooks tab on the same scope (`LibraryUpdatesRedirect` in `App.tsx`), so a bookmark or an old link still works.
- **Nav, palette, breadcrumb.** The `ADMIN_NAV` entry points at `/admin/external-connections`, and its `NavLink` matches by prefix, so it stays highlighted on both tab addresses. Cmd-K finds it by *external, connection, request(s), request servers, radarr, sonarr, lidarr, webhook(s), notify, import, integration*; picking it opens the default tab. The breadcrumb reads Admin → External Connections → Request Servers or Webhooks (`Breadcrumb`'s `LABELS`).
- **System Settings no longer has Request Servers.** Its tabs are Core, Remote Access, Email and Storage. The tab it last showed is remembered in `localStorage` (`admin_settings_tab_<server|global>`); a remembered `requests` (from before the move) is not a tab now and opens Core, which then replaces it. An address with `?tab=core|remote|email|storage` opens that tab instead (the Dashboard's storage link uses `?tab=storage`); picking another tab drops the parameter. The OK / error card Request Servers reports a save or a failed test with is `useNoticeModal` (`components/Admin/Primitives/NoticeModal.tsx`), shared by System Settings and this page.
- **Request Servers tab.** Radarr and Sonarr servers as cards with **Add server** and an edit form; the same component and behaviour as before, only its home moved. Its explanations (`components/Admin/Settings/requestServerText.ts`) are shared with the Setup Guide.
- **The Setup Guide is separate.** It has its own `SetupRequestServerCard` and does not mount this page or use the System Settings tab key or its storage; the only things it had of the old place were two sentences naming it, now pointing here (`docs/setup-guide.md`).

### Webhooks tab

Radarr, Sonarr, Lidarr or any system that can send a webhook tells Vora when a file is imported, upgraded, renamed or deleted, so the library updates at once and a library's real-time watching can be turned off. These are **incoming** webhooks (the tab's intro says so, since outgoing ones may come later). Each link is a **webhook connection**: the admin adds as many as they like, each made from a **template** (Radarr, Sonarr, Lidarr or Custom). It works like Request Servers: a list, and an add/edit form. What the server does with a delivery is in `docs/media-webhooks.md`; the tab only configures it.

The tab is a short intro, the **connection tiles**, then **Recent deliveries**, all under `components/Admin/ExternalConnections/` (the folder was `LibraryUpdates/`; `libraryUpdates.ts` inside it keeps its name):

- **Tiles** (`ConnectionTiles.tsx`): a wrapping grid (`grid-cols-[repeat(auto-fill,minmax(14rem,1fr))]`) of compact button tiles, so Recent deliveries stays on screen with a few connections. A tile shows the connection's name, its template name, a `Ready` / `Off` badge (`connectionStatus`) and a last-delivery line (`lastDeliveryText`): `Last: 5 min ago, ok`, `Last: 12 min ago, failed` (the failure is in words, and bold in the danger colour) or `Nothing received yet`. The relative time takes `now` from the tab, which keeps it in state and ticks it every minute (no `Date.now()` in render). The last tile is **Add connection**. A tile opens the edit modal.
- **Recent deliveries** (`RecentDeliveries.tsx`): time (`formatDateTime`), connection name (+ instance), event, path and outcome, newest first. The outcome carries an icon and the word OK or Failed, never colour alone. A **Filter by connection** dropdown (`All connections` by default) refetches with `connectionId`; **Refresh** reloads the list (with the same filter) and the tiles. Empty: `Nothing received yet. Press Test in the app, or send a sample.` The table scrolls sideways on phones (`max-md:min-w-[44rem]` inside `overflow-x-auto`). The tab keeps the answer with the key (server + filter) it was fetched for and shows a skeleton until the current key has one. A note says the list clears on a server restart, since the server keeps it in memory.
- **The modal** (`ConnectionModal.tsx`, the admin `Modal` with `surface="light"`; one component for Add and Edit; it scrolls inside `max-md:max-h-[calc(100dvh-2rem)]`; Escape is ignored while one of its confirm dialogs is up). **Add** starts with a **Template** dropdown (names from the server, the chosen one's description under it; the name follows the template's `defaultConnectionName` until the admin types their own, the settings restart from the new template's defaults). When the template has a `requestServerProviderId` and the admin has Request Servers whose `webhookProviderId` is that template, **Fill in from a Request Server** (`RequestServerFill.tsx`) asks the server for that Radarr/Sonarr's root folders and fills the path mappings (and the name, only while it is still the template's default); it confirms through `useDialog().confirm` before replacing text already in the box, and shows `error` without filling anything. Saving creates the connection, then the same modal shows its **address and secret** (`created` state) with Copy buttons and the setup steps, instead of closing; **Done** closes it. **Edit** has: Name; the **On** and **Move deleted files to Media Trash** switches (`ConnectionSwitch.tsx`, one `role="switch"` button row like Edit Collection's, helper text that deletes the app reports are ignored when it is off); the read-only **address** (`window.location.origin` + `receivePath`, or the managed server's vault address on a multi-server page, `receiveUrl`); the **secret** (`SecretField` in `ConnectionAccess.tsx`: masked, Reveal / Hide, Copy, **Regenerate** after a confirm that the app's connection must be updated; read from `GET connections/{id}` when the modal opens); **Path mappings** (one `from => to` per line); the template's own settings (`TemplateSettings.tsx`); **Setup instructions** (`SetupInstructions.tsx`, the template's `setupInstructions` split on new lines into a numbered list, collapsible and closed when editing; Add shows a line saying the address and secret are made on save instead, because the steps point to them, and the steps open beside them once it is saved); **Try a sample payload** (`SamplePayload.tsx`: paste a payload, **Run** sends the unsaved values to `/preview` and lists the event, instance and each change with its kind, reported and mapped path or note, library and whether it is on disk; nothing is queued); and **Delete connection** (confirm, edit only). **Save** is disabled while the name is empty or a shown required setting is. A 400 `{ error }` from the server is shown in the modal (`webhookErrorMessage`).
- **Template settings** come from the template's `settings` definitions (`connectionForm.ts`): `text`, `textarea`, `select` (each `options` entry is `value` or `value=Label`, split on the first `=`, the label shown and the value stored) and `library` (a dropdown of `libraryService.getLibraries`, stored as the library id, loaded only when a shown template has one). A required field has a `*`. `showWhen` (`key=value`) shows a field only while that setting has that value, and a hidden field is not required. A new connection starts from each `defaultValue`. All settings are sent on save and in a preview.
- **Focus is a fill**: every tile, button and switch fills with `--vora-accent-500` on keyboard focus and drops the ring (`FOCUS_FILL` in `libraryUpdates.ts`). A dropdown is a plain `<select class="vora-input">` like every other one in the app and keeps the input's own focus style: a fill on the select would be inherited by its open list, so every option came up accent-coloured. Children with their own colour flip to `--vora-accent-contrast` with `group-focus-visible:` (`FOCUS_CONTRAST_TEXT`). The modal's close button takes the same through `ModalHeader`'s `closeClassName`. **Save** and **Done** are `vora-button-primary`, already accent-filled, so their focus fill is `--vora-accent-active` (`FOCUS_FILL_PRIMARY`) to stay visible; the other buttons are `vora-button-secondary`.
- Phones: the grid is one column when it cannot fit two, the address and secret rows wrap, the footer wraps, and the modal body drops to `max-md:p-4`; desktop is unchanged.

The calls are in `api/System/webhookAdminService.ts`, all admin only, under `/api/admin/webhooks` (each takes the optional `serverId`): `GET /providers` (`getProviders`: the templates), `GET /connections` and `GET /connections/{id}` (`getConnections`, `getConnection`: the detail adds the `secret`; the list never does), `POST /connections` (`createConnection`: 201 with the connection and its generated `secret`), `PUT /connections/{id}` (`updateConnection`), `POST /connections/{id}/secret` (`regenerateSecret`), `DELETE /connections/{id}` (`deleteConnection`), `GET /deliveries?limit=100&connectionId=` (`getDeliveries`), `POST /preview` (`preview`: a dry run on a pasted payload), `GET /request-servers` (`getRequestServers`: the Radarr/Sonarr Request Servers and the template that fits each) and `GET /request-servers/{id}/mappings` (`getRequestServerMappings`: that app's root folders, suggested mappings, the roots it could not match, or an `error`).

## Request Queue

`pages/Admin/RequestsPage.tsx` keeps **movie and show requests apart**: a Movies tab and a Shows tab (the shared `Tabs` strip), each counting what is pending, and under them the Pending / Processing / Available pills, counted for the type on show. A show is a request whose `type` is `TvShow`, in any case; everything else is a movie. It opens on Movies, or on Shows when only shows are waiting; after that, reloads (an approval, a delete) leave the tab alone.

**The sidebar's Request Queue entry carries a red count of the requests waiting for a decision**, both kinds together (`GET /api/requests/pending-count`, admin only, `RequestStatus.Pending` only), capped at `99+` and not drawn at zero. `usePendingRequestCount` reads it on mount and again on `RequestQueueChanged`, which `RequestManager` sends to the admins group (`docs/realtime.md`) when a request is created, approved or deleted, so a new request shows up without a refresh. `SidebarV2` gives `NavItem` the count for `/admin/requests` only.

**Approve & Send says it worked.** `useActionToast` (`components/Admin/Primitives/ActionToast.tsx`) returns a `toast` element to render at the end of the page and a `showToast(message)`; it is a polite live region, bottom right, gone after a few seconds. Approving shows `Approved "Title" and sent to Radarr.` (the default server for the request's type, or just `and sent.` when none is named). A failure keeps its alert and shows no toast.

## Dynamic-range pills

The Dashboard's Now Playing rows and the Watch History rows show a coloured **dynamic-range pill** (`components/Media/DynamicRangePill.tsx`): Dolby Vision in accent, HDR10+ in info, HDR10 in warning, HLG in success, and nothing for SDR. The pill reflects the **effective delivered** range — the output when the video is being transcoded, otherwise the source — so a 4K DV source tonemapped to SDR shows a resolution arrow and no pill. The web player (`GlobalVideoPlayer`) shows the same pill from `display.hdr`. The raw `HdrType` strings (`DoVi`, `DoVi/HDR10`, `HDR10PLUS`, …) are classified in one place, `utils/dynamicRange.ts` (`classifyDynamicRange`, priority DV > HDR10+ > HDR10 > HLG, mirroring the server's `BadgeResolver`; `effectiveDynamicRange` picks output-vs-source); reuse it rather than re-deriving the labels.
