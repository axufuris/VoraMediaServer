# Client templates

A parallel system to the admin theme system already documented in `docs/admin-theme-bundles.md`. Same manifest schema (`ThemeManifest`). Same bundle layout, swapped folder name (`Templates/<id>/`). Separate registry, endpoint group, persistence, and SignalR event.

## Why parallel rather than reused

Sharing one registry between admin and client surfaces seems tempting but produces poor UX: a manifest tuned for admin readability (high-contrast neutrals) usually looks wrong against cinematic artwork, and vice versa. Plugin authors should be able to ship a "Christmas" template that targets the client without polluting admin pickers.

Plugins can ship both — a single plugin can drop manifests into `Themes/<id>/` (admin) and `Templates/<id>/` (client). The bundle loader scans both folders.

## Where custom templates live

`ClientTemplateBundleLoader` reads two folders, in this order; the first one that holds an id wins:

1. `StorageRoots.Templates`: `StoragePaths__Templates` when set, else `templates/` beside the other data folders (`/app/data/templates` in Docker). Put custom templates here. It is inside the data volume, so a container update keeps them.
2. `Templates/` in the app folder, for templates placed there before the data folder was read. In Docker an update wipes it.

Both are read when the server starts and when an admin opens **Admin → Client Templates** (`GET /api/admin/templates`), which tells the clients when something changed. Nothing watches or polls the folders, on purpose.

Most templates never need a file placed by hand: admins make them under **Admin → Client Templates**, see [The editor](#the-editor).

## The editor

`IClientTemplateEditor` (`Vora.Application/Templates/ClientTemplateEditor.cs`) creates, copies, edits, deletes, shares, imports and exports templates in the data folder. A template in the app folder can be copied, exported and shared, not changed (`AdminTemplateVM.CanEdit`).

- Every template the editor writes is complete. The page creates one by naming a built-in template in `extends`, and `BuiltInTemplates.CopyInto` puts that one's tokens and pictures in the new template and takes the link out. An import, a copy, a holiday template and an export get the same treatment. A template that still has a link, made by an older server or placed by hand, keeps its file until an admin saves it.
- `Templates/BuiltIn/` in `Vora.Application` repeats the web's built-in templates for this, with their drawn backgrounds as JPEGs that every client can show. **Change one in both places**: `theme/builtInFiles.test.ts` fails when they differ.
- **Undo** on a color or corner size goes back to the saved value. **Reset** on an optional `style` setting takes it out, so it is automatic again.
- Every save runs the checks below first and names the setting that is wrong. A number out of range is stored as the nearest allowed value.
- A save carries the revision the admin opened. When the template changed since, the server answers 409 and the page offers to load the newer one.
- A new version is built in a `*.tmp` folder beside the template and swapped in, so a client never reads half of one.
- `TemplatePicture` turns an upload into a JPEG (or a PNG when it is see-through) of at most 2560 pixels without its camera data, and names it `picture-<guid>`. A save removes uploads the template no longer uses. Assets are anonymous, so the name must not be guessable.
- An import is a zip as `Export` writes it. It always becomes a new template. File names, count and sizes are limited in `TemplateFiles`.

The pages are `pages/Admin/Templates/SchedulesPage.tsx` (the list) and `TemplateEditorPage.tsx`. Every setting is one entry in `components/Admin/Templates/templateFields.ts`, so **a new `style` field needs a line there**. A setting whose name isn't enough gets an `info` text there, shown in the box behind the **i** beside it. The preview draws the web client's own components in an iframe that `applyTheme(manifest, root)` themes on its own. Each device has its own pages, laid out like the app's: `previewPages.tsx` for the web, `previewTvPages.tsx` for the TV and `previewTouchPages.tsx` for tablets and phones. **When an app's Home, library, title or season page is laid out anew, change it there too.** Between them the pages should show every setting the editor has. `previewMenu.tsx` draws the menu open and folded as each device does it: the web menu folds and the page takes the space, a TV's strip opens over the page, and an Android phone or tablet hides it behind a button. Picking one of the four main colours fills in the shades that belong with it (`theme/templateColors.ts`).

## Sharing

`TemplateSharingStore` keeps `sharing.json` in the templates data folder: for each id `{ everyone, accountIds, profileIds }`. An account covers all its profiles.

- A template with no entry was placed by hand and is for everyone. One made, copied or imported on the page starts shared with nobody.
- An unreadable `sharing.json` hides every custom template from everyone but admins.
- Admin profiles can use every template, so an admin can try one first.
- `ClientTemplateManager` enforces it everywhere: the list, the manifest, choosing one, schedules and the default. A schedule whose template is not shared with a profile is skipped for that profile, and a default that is not shared falls back to Vora Cinema.
- The default has to be shared with everyone. `SetDefaultAsync` refuses a limited template, and `SetSharingAsync` refuses to limit the default. The page offers to share and set in one step. The fallback above still covers a server set up before this rule, and a restored backup.

Templates, their pictures and `sharing.json` are part of a backup (`templates.client-templates`).

## Copies on the clients

The server holds the master. A client keeps the last custom template it used with its revision, separately for each server, shows it at once on the next start and downloads it again only when `ActiveTemplateVM.Revision` is a different one. On the web this is `theme/savedTemplate.ts`.

### Glass

`surfaces.look` is what the menu, pop-up menus, dialogs, ordinary buttons, unselected chips and the facts on a title page are made of. Everything else keeps its fill, and focus is always a solid one.

| | `frosted` | `tinted` |
| --- | --- | --- |
| base | `bgSurface` | `bgSurface` with 34% of `accent500` mixed in |
| panel | base at 58%, blur 28, saturation 160% | base at 60%, blur 28, saturation 150% |
| edge | `textPrimary` at 20% | `accent500` at 55% |
| button | `textPrimary` at 12%, blur 14 | `accent500` at 22%, blur 14 |

- Every panel has a white line of 22% along its top edge, and a dialog covers the page with black at 42% in place of `bgOverlay`.
- A menu has no scrim, so it draws that same 42% black under its own fill. Text is hard to read over bright posters without it.
- Quiet text inside a panel uses `textSecondary`, because `textMuted` is too faint on glass.
- Red text at rest in a menu or dialog is `dangerText`, on a solid template too. `danger500` is only for fills.
- On `tinted`, `textSecondary`, `textMuted` and `dangerText` inside a panel are `textSecondary`, `textSecondary` and `dangerText`, each with 30% of `textPrimary` mixed in. The accent and a bright poster behind it lighten the panel: over a page of posters, with an orange accent, the plain colors fall to 3.7 to 4.6 on its lightest parts and these stay above 5. Text needs 4.5. Android, Roku and Apple may use them on the whole page.
- `buttons.fill` and `buttons.border` win over the glass of a button.
- Never draw a see-through panel without a blur. A client that cannot blur the page draws a blurred copy of the page's background picture, lined up with the screen, or the solid base when there is no picture.
- `GET .../assets/{path}?soft=true` sends such a copy, 480 pixels on its longest side. `TemplatePictureCopies` makes it once and keeps it in `imagecache/templates`.
- On the web the marks are `.vora-panel`, `.vora-scrim` and `.vora-glass-control` in `styles/tokens.css`. A parent with its own `backdrop-filter`, `filter` or `opacity` leaves the glass inside it with nothing to blur.

### Pictures

- An upload in the editor is saved at most 2560 on its longest side (`TemplatePicture`).
- A picture from an imported template, or one put in the folder by hand, keeps its file as it is. When it is larger than 2560 or 3 MB, `TemplatePictureCopies` makes a smaller copy the first time an app asks for it, in `imagecache/templates`, and sends that one from then on.
- The manifest an app downloads names a picture as `v-<version>/snow.jpg`. The version comes from the file's size and date, so a replaced picture has a new address, and the server lets the apps keep a versioned one for a year. Without a version the server asks them to check first. The editor and an export use the plain name.
- A picture replaced in the folder counts once the server has read the folder again: at the start, or when an admin opens Client Templates.

## What the server checks

`TemplateManifestValidator` rejects a manifest, with the reason in the log, when: the id has anything but letters, numbers, dots, dashes and underscores; `extends` is not a built-in client template; `tokens.colors` is missing; a `colors` or `misc` value is not `#hex`, `rgb(r, g, b)` or `rgba(r, g, b, a)` (the forms every client can read); a `radii` value is not `0`, `px` or `rem`; any token is not text; or `backgrounds` or `style` holds something a client cannot use (below).

A template may leave tokens out. The missing ones come from the built-in template named in `extends`, or from Vora Cinema when there is none, never from the template that was showing before. Only a template with `extends` also takes its parent's backgrounds and style. The web does this in `theme/completeManifest.ts`; each native client does the same for the tokens it reads.

## Revision

`TemplateMetaVM.Revision` and `ActiveTemplateVM.Revision` are a hash of the manifest and its asset files (`TemplateRevision`), `null` for built-ins. It changes with every edit, unlike `version`, which the author types. The web keeps a downloaded manifest under server + id + revision, so an edited template shows without a reload.

## Manifest

The shape is `ThemeManifest` in `Vora.Web/src/theme/types.ts`, shared with admin themes. Two blocks matter only to client templates: `backgrounds` and `style`. Both are optional, and so is every field in them.

### Backgrounds

| Slot | Drawn behind |
| --- | --- |
| `canvas` | the main pages |
| `titlePage` | movie, show, season, episode and Discover title pages. Falls back to `canvas` |
| `loginCanvas` | sign-in and the profile picker |
| `pageHeader` | the admin page header (web only) |

```json
"backgrounds": {
  "canvas": { "image": "snow.jpg", "tint": "rgba(8, 9, 11, 0.6)", "size": "cover", "position": "center" }
}
```

`image` is a file in the template's `assets/` folder (write `snow.jpg`, not `assets/snow.jpg`), an `https` address or a `data:image` value. Use JPEG, PNG or WebP: the native clients cannot draw a CSS gradient or SVG. `tint` is a colour drawn over the picture so text stays readable. `size` is `cover` or `contain`, and `position` names the part that stays in view: `center`, or `top` or `bottom` and `left` or `right`. The web and every app follow it, and it only shows where the picture and the screen differ in shape. Without one a picture is centred, except that the web keeps more of the bottom of Vora's own holiday pictures (`picture-holiday.jpg`), so their scenery stays in view on a very wide window. 2560 × 1440 is the best size. The editor frames what a TV and an upright phone show (`pictureCrop.ts`) and leaves out the sides that change nothing on either. Full-screen players never show the picture.

On the web the pictures come from the `[data-vora-client]` rules in `styles/tokens.css`: never put an inline `background` on an element with that attribute, because the shorthand clears the picture (`completeManifest.test.ts` checks the four wrappers).

### Style

Shapes, sizes, navigation and glass, as plain choices, colours and whole pixels. The rules live in `TemplateStyle`.

| Field | Values |
| --- | --- |
| `buttons.shape` | `square`, `rounded`, `pill` |
| `buttons.radius` | 0 to 40, used by `rounded` |
| `buttons.fill`, `text`, `border` | an ordinary button at rest. The main button keeps the accent |
| `buttons.highlight`, `highlightText` | a focused button |
| `tabs.style` | `pill` (default), `filled`, `underline` |
| `tabs.radius` | 0 to 40. `underline` has none |
| `tabs.fill`, `text`, `border` | the open tab |
| `tabs.highlight`, `highlightText` | a focused tab |
| `cards.radius` | 0 to 32 |
| `cards.border`, `highlight` | the edge of a card, and the ring on a focused one |
| `cards.showTitles` | `false` hides the title under a poster that has a picture |
| `rows.posterSize` | `small`, `medium`, `large` |
| `rows.spacing` | 4 to 40 |
| `rows.devices.<device>.posterSize` | overrides `rows.posterSize` on `phone`, `tablet`, `tv` or `web` |
| `grids.posterSize`, `grids.devices.<device>.posterSize` | as for rows |
| `grids.devices.<device>.columns` | posters across: phone 2 to 5, tablet 3 to 8, TV 3 to 10, web 3 to 12 |
| `cast.pictureSize`, `cast.devices.<device>.pictureSize` | `small`, `medium`, `large`: the people in a Cast & Crew row. They don't follow `rows.posterSize` |
| `extras.pictureSize`, `extras.devices.<device>.pictureSize` | the same for the videos in an Extras row |
| `navigation.placement` | `attached` (default), `floating` |
| `navigation.size` | `full`, `icons` |
| `navigation.autoHide` | `true` hides the menu until it is used |
| `navigation.autoCollapse` | `true` shrinks the menu to its icons until it is used |
| `navigation.radius` | 0 to 40, the corners of a floating menu |
| `surfaces.look` | `solid` (default), `frosted`, `tinted`. See [Glass](#glass) |
| `banner.message` | a greeting on Home, one line of at most 40 characters |
| `banner.fill`, `text` | its colours. Without them `bgRaised` and `accentText` |
| `logo.picture` | `santa-hat`, `pumpkin`, `easter-egg`, `fireworks`, `shamrock`, `leaf`, `heart`, `star` |
| `logo.color` | the V of the logo. Without it the accent |

- `medium` is the built-in size, `small` is 0.8 of it and `large` 1.25.
- A browser window narrower than 48rem reads the `phone` sizes.
- Focus is always a fill on buttons and tabs, whatever the tab style. Only artwork gets a ring.
- `highlight` without `highlightText` uses `accentContrast`.
- `navigation.size: icons` keeps the web and TV menus to their icons: nothing opens them, and the name of the entry in use shows beside its icon. Edit navigation still opens at full width. Left out, a web menu opens and folds as the viewer likes, and a TV menu rests as icons and opens over the page.
- `navigation.autoHide: true` takes the web and TV menus off the screen, and pages start at its edge. On a TV the menu slides in over the page when the remote moves left past the first item or Back is pressed. On the web a handle at the left edge brings it out. It opens with names, or with icons when `size` is `icons`. Phones and tablets ignore it: their menu is a drawer already.
- `navigation.autoCollapse: true` keeps the web and TV menus to their icons until they are used, then opens them over the page with names. Pages start beside the icons. On the web it opens for the mouse, the keyboard or a first tap, and has no button to fold or pin it. A TV menu already does this unless `size` is `full`. `autoHide` wins over it, and with `size: icons` there are no names to open to, so it does nothing. Phones and tablets ignore it.
- A row that scrolls goes on left under the menu, between it and the background.
- The web's search and profile button float over the page, which scrolls on behind them. They wear the panel look (`surfaces.look`), and there is no bar to color.
- The greeting shows on Home only, never takes focus, and is hidden without a message. On the web it sits left of the profile button; in a window under 1024 pixels, where it would squeeze the search, it sits on a line above the tabs. On a TV and a tablet it sits in the row of the tabs, and on a phone on a line above them. The logo's picture is beside it.
- The pictures are drawings that come with each app: the source is `src/assets/holiday/*.svg` on the web, and the native apps have a 192-pixel PNG of each. In the 64 × 64 box of the V a picture is 30 wide with its middle at 32, 8. The Santa hat is 36 wide at 14, 3, on the left tip (`logoPicturePlace`).
- A phone or tablet menu is always attached. iPhone, iPad and Apple TV keep the system navigation and ignore `navigation`.
- A client that does not know a field ignores it, so a new template works on an older app.

A number outside its range is moved to the nearest allowed value. A wrong type, colour or choice rejects the template with the reason in the log.

### Readability warnings

`TemplateReadability` gives a warning (in the log, and on the admin pages) when text and its background have a contrast below 3 to 1: main and secondary text, text on the accent, and the button and tab colours above. A warning never rejects a template.

## Backend

### Entities

Add to `Vora.Domain/Entities/Settings/ServerSetting.cs`:

```csharp
public string DefaultClientTemplateId { get; set; } = "vora-cinema";
```

Add to `Vora.Domain/Entities/Users/UserProfile.cs` (the profile entity — note: named `UserProfile`, not `Profile`):

```csharp
public string? ClientTemplateId { get; set; }                   // user's long-term default
public string? ScheduleOverrideTemplateId { get; set; }         // override for the schedule below
public Guid? ScheduleOverrideScheduleId { get; set; }           // which schedule this override belongs to
```

The override fields are nullable; null means "use whatever the schedule says". When a profile picks a template while a schedule is active, both override fields are written together. When no schedule is active, the user's pick writes only `ClientTemplateId`.

### Endpoints — `Vora.Api/Endpoints/TemplateEndpoints.cs`

| Method | Path | Auth | Returns |
| --- | --- | --- | --- |
| `GET` | `/api/templates/active` | profile | `{ templateId, source: 'schedule' \| 'override' \| 'profile' \| 'default', schedule?: ActiveScheduleVM }` |
| `GET` | `/api/templates` | profile | `TemplateMetaVM[]` |
| `PUT` | `/api/templates/active` | profile | `{ templateId }` — server figures out whether to store as `ScheduleOverride*` or `ClientTemplateId` |
| `DELETE` | `/api/templates/active` | profile | resets to `null` (falls back to default) |
| `GET` | `/api/templates/{templateId}/manifest` | profile | full `ThemeManifest` JSON (built-ins respond 404 — the frontend has them bundled) |
| `GET` | `/api/templates/{templateId}/assets/{*assetPath}` | **anonymous** | static asset stream, `?soft=true` for a blurred copy — same pattern as theme assets, so CSS `background-image` URLs work without auth |
| `GET` | `/api/admin/templates/schedules` | admin | `TemplateScheduleVM[]` |
| `POST` | `/api/admin/templates/schedules` | admin | create — see `template-scheduling.md` |
| `PUT` | `/api/admin/templates/schedules/{id}` | admin | update |
| `DELETE` | `/api/admin/templates/schedules/{id}` | admin | delete |
| `PUT` | `/api/admin/templates/default` | admin | sets `ServerSetting.DefaultClientTemplateId`, 400 when the template is not shared with everyone |
| `GET` | `/api/admin/templates`, `/api/admin/templates/{id}` | admin | `AdminTemplateVM`: the template, its manifest, sharing and warnings |
| `POST` | `/api/admin/templates/check` | admin | `{ problem, warnings }` for an unsaved manifest |
| `POST` | `/api/admin/templates` | admin | create from `{ manifest }` |
| `PUT` | `/api/admin/templates/{id}` | admin | save `{ manifest, revision }`, 409 when the revision is old |
| `DELETE` | `/api/admin/templates/{id}` | admin | delete with its pictures |
| `POST` | `/api/admin/templates/{id}/copy` | admin | copy as `{ name }` |
| `PUT` | `/api/admin/templates/{id}/sharing` | admin | who may use it |
| `POST` | `/api/admin/templates/{id}/pictures` | admin | upload a picture (form `file`), returns `{ name }` |
| `GET` | `/api/admin/templates/{id}/export` | admin | zip |
| `POST` | `/api/admin/templates/import` | admin | zip (form `file`) |
| `GET` | `/api/admin/templates/holidays` | admin | |
| `POST` | `/api/admin/templates/holidays/{id}` | admin | |

Endpoints stay thin per `docs/backend-conventions.md`. All logic lives in `Vora.Application/Templates/`:

- `IClientTemplateRegistry` — aggregates built-in + plugin templates.
- `IClientTemplateBundleLoader` — same `manifest.json` validation as `ThemeBundleLoader`.
- `IClientTemplateManager` — `GetActiveAsync(profileId)`, `SetActiveAsync(profileId, templateId)`, `ClearActiveAsync(profileId)`.
- `IClientTemplateScheduleManager` — schedule CRUD + `GetActiveSchedulesAsync(now)`, strongest first.
- `IClientTemplateEditor` and `ITemplateSharingStore` — see [The editor](#the-editor) and [Sharing](#sharing).

### Resolution algorithm

Single function: `IClientTemplateManager.GetActiveAsync(profileId)`.

```
now = UtcNow
schedule = first of scheduleManager.GetActiveSchedulesAsync(now) whose template the profile may use

if schedule != null:
    if userProfile.ScheduleOverrideScheduleId == schedule.Id and userProfile.ScheduleOverrideTemplateId != null:
        return (templateId: userProfile.ScheduleOverrideTemplateId, source: 'override', schedule)
    return (templateId: schedule.TemplateId, source: 'schedule', schedule)

if userProfile.ClientTemplateId != null and the profile may use it:
    return (templateId: userProfile.ClientTemplateId, source: 'profile')

return (templateId: serverSettings.DefaultClientTemplateId if the profile may use it, else 'vora-cinema', source: 'default')
```

Notes:

- The override is keyed to the **specific schedule** by id. When the schedule ends or a different schedule activates, the override naturally goes stale (the `if` branch fails) and resolution falls through to the profile default. This is the exact behavior the user asked for.
- We do **not** mutate the profile when a schedule ends — the stale override row just stops being used. A nightly cleanup worker (`ClientTemplateOverrideCleanupWorker` in `Vora.Infrastructure/Workers/`) zeroes out override fields whose `ScheduleOverrideScheduleId` no longer matches an active or future schedule. This keeps the row tidy but is **not** required for correctness.

### SetActiveAsync logic

When a profile chooses a template via `PUT /api/templates/active`:

```
schedule = first of scheduleManager.GetActiveSchedulesAsync(now) whose template the profile may use

if schedule != null and chosenTemplateId != schedule.TemplateId:
    // user is overriding the scheduled template
    userProfile.ScheduleOverrideTemplateId = chosenTemplateId
    userProfile.ScheduleOverrideScheduleId = schedule.Id
else if schedule != null and chosenTemplateId == schedule.TemplateId:
    // user explicitly chose to "match the schedule" — clear any prior override
    userProfile.ScheduleOverrideTemplateId = null
    userProfile.ScheduleOverrideScheduleId = null
else:
    // no active schedule — this becomes the profile's long-term default
    userProfile.ClientTemplateId = chosenTemplateId
```

If the user picks the *same* template that's already scheduled, we clear the override fields — there's nothing to override.

### SignalR

New event `ClientTemplateChanged(profileId, templateId)` on `IClientNotifier`, scoped per-profile. The frontend's `ClientTemplateProvider` subscribes via `useSignalREvent`. Schedule activation/deactivation broadcasts to **all profiles** on the server.

## Frontend

### `theme/ClientTemplateProvider.tsx`

Modeled on `ThemeProvider.tsx`. Hangs inside `BrowserRouter`, mounted between `ThemeProvider` and the route tree so the admin theme provider keeps owning the `/admin` surface and the client provider owns everything else.

```
DialogProvider → PlayerProvider → BrowserRouter → ThemeProvider → ClientTemplateProvider → Routes
```

Lifecycle:

1. First-paint: read `vora_client_template_id` from localStorage. Apply the built-in one, or the saved copy of a custom one. Otherwise apply the cinema default.
2. After mount: `GET /api/templates/active`. If different from first-paint, fetch the manifest (built-ins inline, plugins via `/api/templates/{id}/manifest`), apply, write localStorage.
3. Render an active-schedule banner ribbon at the top of every client page when `source === 'schedule'` (component: `Client/Primitives/ScheduledTemplateBanner`).
4. `setActive(id)` is async, optimistic, with revert on backend failure — exactly the admin pattern.
5. SignalR: subscribe to `ClientTemplateChanged`. If a schedule activates while the user is browsing, the banner appears and the template applies live.

### `api/System/clientTemplateService.ts`

Mirrors `themeService.ts` 1:1 in shape: `getActive`, `getAll`, `setActive`, `clear`, `getManifest`, plus admin-only `getSchedules`, `createSchedule`, etc.

### Built-in client templates (ships in repo)

Two built-ins, both in `Vora.Web/src/theme/clientTemplates/`:

| id | feel |
| --- | --- |
| `vora-cinema` | The default. Deep canvas, amber accent, subtle vignette. |
| `vora-aurora` | Deep navy with teal accent and an aurora-gradient canvas background image. |

`vora-noir` and `vora-velvet` were built in before. At startup and after a restore, `RetiredTemplateKeeper` writes one that a profile, a schedule or the default uses into the templates folder as an ordinary template with the same id, shared with everyone. It happens once: `sharing.json` keeps an entry after the admin deletes it. A template that still `extends` one gets its values from the server when it is loaded.

Manifest registration mirrors what admin does: list in `BUILT_IN_CLIENT_TEMPLATES`, add `ThemeMetaVM` entries to `IClientTemplateRegistry`, add swatches to the settings page swatch map.

### Settings → Templates tab UI

Card grid (`grid-cols-2 lg:grid-cols-3`), each card is a `ThemeCard` analog with:

- Background swatch strip (or `preview` image if the manifest defines one).
- Name, description, version, "Built-in" / "Plugin" badge.
- "Active" badge on the resolved template.
- Action button: "Set as default" (no active schedule) or "Use during {{scheduleName}}" / "Revert to schedule" (schedule active).

A `ScheduledTemplateBanner` sits at the top of the tab when a schedule is active, showing schedule name, end time, and a "Revert to my default" action that clears any override.

## Migrations

One PMC migration: `AddClientTemplates`.

- `ServerSetting.DefaultClientTemplateId` (default `"vora-cinema"`).
- `UserProfile.ClientTemplateId` (nullable).
- `UserProfile.ScheduleOverrideTemplateId` (nullable).
- `UserProfile.ScheduleOverrideScheduleId` (nullable, FK to `ClientTemplateSchedule.Id` with cascade-null on delete).
- New table `ClientTemplateSchedules` — see `template-scheduling.md`.

**Do not** hand-write this migration. Run `add-migration AddClientTemplates` in the VS Package Manager Console after the entity changes are merged.
