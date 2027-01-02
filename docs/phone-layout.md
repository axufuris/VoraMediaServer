# Phone layout

`Vora.Web` has one layout for phones and one for everything else. The breakpoint is Tailwind's `md` (48rem, 768px). Below it the browser gets the phone layout; at 48rem and wider it gets the desktop layout. A phone held sideways is usually wider than 48rem, so it gets the desktop layout.

## The rule: desktop never changes

Phone styles are additive. Every phone change is one of:

- a `max-md:` variant beside the existing classes (`px-8 max-md:px-4`, `grid-cols-7 max-md:hidden`);
- an element that only exists on phones (`md:hidden`), or a wrapper that disappears on desktop (`md:contents`, `contents max-md:hidden`);
- a token override inside the `@media (width < 48rem)` block in `styles/tokens.css`;
- a value picked in script with `useIsPhone()`, when a width is computed in JS rather than CSS.

Never edit a class or value that desktop uses: add the phone value next to it instead. Inline `style` beats a class, so to override an inline value on phones use the important modifier (`max-md:text-xs!`).

## The shells

Both shells wrap their sidebar in `components/Layout/PhoneNavDrawer.tsx`.

- **Desktop:** the wrapper is `display: contents`, so the sidebar sits in the layout exactly as before.
- **Phones:** the wrapper is a fixed panel that slides in from the left over a scrim (`z-[150]`, above the header).
  - It closes on the scrim, on Escape, when a link inside it is followed, or when a full-size player covers the page (`usePlayerCoversPage` with a `data-vora-full-player` root drawn), so it never sits open under a player.
  - Other controls inside it, such as Edit Navigation, leave it open.

The open buttons are `md:hidden`:

- client: in `MainLayoutUserMenu`;
- admin: `onToggleSidebar` on `TopAppBar`.

Both shells use `max-md:h-dvh`, so a phone's browser bar doesn't hide the bottom of the page.

**Folding the client sidebar (tablet and up).** The button beside the logo in `MainLayoutSidebar` folds the sidebar to a 4.5rem rail of icons, and back. Every folded style is an `md:` variant and the button is `max-md:hidden`, so on a phone the drawer always opens the full menu. **Nothing moves but the width while it opens and folds:** the logo, the icons and the rows keep their place and height in both states, the panel's edge uncovers the names, and a name (`NavLabel`) is always one line at its open width, so it never wraps halfway. A new entry must keep that. Folded, each label is `md:opacity-0` (links keep their names) and the link gets a `title` tooltip; the list icons come from `renderNavIconOrDefault`, so an item without an icon of its own still shows one. A library's entry carries no server name, unless another pinned library on another server has the same name: then the server follows on the same line (`navName`). Edit Navigation lists each library's server. It always opens at full width. The choice is remembered per browser (`useSidebarCollapsed`, `sidebar_collapsed` in `docs/auth-and-devices.md`).

**A template's icons-only menu** (`navigation.size: icons`) is that rail for good: no fold button, pin or peek, in a tab and in the installed app alike, and `useNavNameTag` shows the entry's name beside it under a mouse or the keyboard. Edit Navigation still opens at full width.

**Folding on its own (installed app and Vora Desktop, tablet and up).** Where there is no browser around the page (`useIsInstalledApp`, `docs/frontend-client-ui.md`, Back in an installed app) the sidebar folds itself, so a page keeps its room. Issue #302. A browser tab keeps the fold button alone, as above.

- **The rule:** open on Home (`/`, or `/server/<id>`), a rail on every other page. `MainLayout` works it out (`isAtHome`, `utils/homePath.ts`) and passes the sidebar the result as `collapsed`, so the sidebar draws a rail the way it does for the fold button.
- **The pin is the switch.** A pin button sits beside the logo (`aria-pressed`, `max-md:hidden`). Unpinned, the default, is the rule above, and the fold button is not drawn. Pinned, the sidebar stays as the viewer set it, open or a rail, and the fold button comes back. Pinning from a rail opens the sidebar and keeps it open (it clears `sidebar_collapsed`), since that is what pinning something open means. The pin is remembered per browser (`useSidebarPinned`, `sidebar_pinned` in `docs/auth-and-devices.md`).
- **Peeking:** under a mouse, or when the keyboard moves into it, the rail opens over the page and folds back when the pointer or focus leaves. The pin keeps its row under the logo while it peeks, so the entries don't shift. A touch never opens it (the rail's icons just work, and a tap would leave it stuck open); a mouse click's focus doesn't either (`:focus-visible` only), or a link just clicked would hold it open. The sidebar keeps the rail's 4.5rem in the layout and the full panel is `md:absolute` over the page with `--vora-shadow-overlay`, `md:z-[101]` while open so it sits over the top bar (`z-[100]`) and under the menus (`z-[105]` and up). That is why the sidebar is always wrapped: a `contents` element when it isn't folding itself, so pinning and unpinning don't remount it and drop the focus on the pin.
- **Edit Navigation** opens at full width and holds that room in the layout until Done.
- The pin fills with `--vora-accent-500` on focus, with no ring (`docs/frontend-client-ui.md`, A switch row fills on focus).

## Tokens

On phones, the `@media (width < 48rem)` block in `styles/tokens.css` shrinks the card sizes and the gutter:

- `--vora-card-w-*`, `--vora-card-min-w*` and `--vora-card-gap`: a library grid fits three posters across, and a row shows the edge of the next card.
- `--vora-person-w*` and `--vora-video-w`: person and video tiles shrink to match.
- `--vora-row-gutter`: 1rem.

Page gutters that are classes follow the same 1rem: `px-8 max-md:px-4`.

## Patterns

- **Page headers:** both `PageHeader` primitives stack the title over the actions, and the actions wrap. The admin `PageHeader` stays sticky on desktop only (`max-md:static`): stacked on a phone it took half the screen.
- **Tab bars:** the client `Tabs` and the admin `FeatureTabs` scroll sideways instead of wrapping.
- **Data tables:**
  - They keep their columns and scroll sideways inside their own `overflow-x-auto`.
  - A table that would squeeze its columns gets a phone minimum width (`max-md:min-w-[40rem]`).
- **Rows with a button group:** they wrap the buttons onto their own line (`max-md:basis-full` on the text, or `max-md:flex-wrap` on the row).
- **Calendar:** on phones, Week and Month render as a list of days (`RangeAgenda`). Month lists only the days that have releases.
- **Live TV guide:** the channel column is 88px on phones (`PHONE_CHANNEL_COLUMN_WIDTH`). Because the timeline width is computed from it, the guide reads it through `useIsPhone()`.
- **Players:**
  - The transport row and the tool row stack.
  - The volume slider is hidden on phones; the phone's own volume buttons do that job.
  - The video mini player keeps the title, play/pause, expand and close. The music, podcast, radio and Live TV bars keep only the artwork or picture, the title, play/pause and close (with the sleep timer's badge while one runs): tapping the artwork or picture opens the player, so their skip, Previous / Next and expand buttons hide.
  - The queue and station lists open over the Now Playing screen instead of beside it.
- **Menus opened on a title:** holding a poster opens its menu as a sheet from the bottom edge, with taller rows (`ActionMenu`). See `docs/frontend-client-ui.md` → The title menu.

## Reordering by touch

The browser's drag and drop (`draggable`, `onDragStart`, `onDrop`) only works with a mouse. Every reorderable list therefore also uses `hooks/useTouchReorder.ts` for fingers and pens. Today that covers:

- Edit Navigation;
- manual and music playlists;
- Customize Discovery;
- the admin Discover rows;
- Home Screen Rows;
- Manual Sort Order on collections.

To add it to a list:

- Spread `reorderListProps` on the list container and `reorderRowProps(index)` on each row.
- Spread `handleProps(index)` on the row's drag handle, and give the handle the `touch-none` class so a drag on it doesn't scroll the page. Only the handle drags; the rest of the row scrolls.
- Pass the list's move function to the hook. It is called once on release with `(from, to)`, the final index, the same move the mouse drop performs.
- `from` and `to` are positions in the list as drawn. If the list hides some items, apply the move to those positions, not to the full list. Edit Navigation hides the sections whose feature is off, so `MainLayout` moves with `moveShownNavItem` (`utils/navOrder.ts`), and a hidden section keeps its slot. Moving by the full list's positions picked up the wrong item whenever a section was hidden (issue #144).
- `rowStyle(index)` fades the dragged row and draws the accent drop line. Lists that already draw their own line (Edit Navigation) can read `drag` instead.

The hook:

- ignores mouse pointers, so the mouse keeps the existing drag and drop;
- scrolls the list's scroll container when a finger nears its top or bottom edge;
- swallows the click that follows a real drag, so dropping a row doesn't also open it.

A list whose rows have no handle shows one only on touch screens: `hidden pointer-coarse:flex`.

## Checking a change

Look at the page at 390px wide, and at 360px for the narrowest common phone. Then confirm desktop is unchanged at 768px and wider: a screenshot before and after the change should match pixel for pixel.
