# Admin themes

How the server admin's look works: the built-in themes, the ones admins make, and the files behind them. Client templates are the same idea for the screens people watch on, and share most of this code; [`design/client-templates.md`](design/client-templates.md) covers the parts both use.

One theme is the default (`ServerSetting.AdminThemeId`) and every admin of the server sees it. There is nothing to share and nothing to pick per person. Vora Dark, Vora Light and Vora Ocean are built in and cannot be changed, only copied.

## Making one

**Admin → Appearance** lists the themes. **New theme** starts from Vora Dark, and **Copy** from any other. The editor (`/admin/appearance/:themeId`) shows a sample of the admin beside the settings, at computer and phone size, drawn with the admin's own parts. The real admin changes after a save, and only while the theme is the default; every open admin page follows without a reload.

**Export** gives a zip, **Import** takes one and always adds a new theme. Deleting the default puts the admin back on Vora Dark.

`?theme=<id>` on any admin address shows a theme without saving it. Use `?theme=vora-dark` to get back from one that cannot be read.

## Where the files are

`ThemeBundleLoader` reads two folders; the first that holds an id wins:

1. `StorageRoots.Themes`: `StoragePaths__Themes` when set, else `themes/` beside the other data folders (`/app/data/themes` in Docker).
2. `Themes/` in the app folder, for themes placed there by hand. In Docker an update wipes it. One found there can be copied and exported, not changed.

They are read when the server starts and when an admin opens Appearance. Nothing watches or polls them.

```
themes/
  midnight/
    manifest.json
    assets/
      canvas.jpg
```

The folder name must match the manifest's `id`. The three built-in ids are reserved. Themes and their pictures are part of a backup (`templates.admin-themes`).

## manifest.json

`src/Vora.Web/src/theme/types.ts` has the full type and `src/Vora.Web/src/theme/themes/voraDark.ts` a complete example. `id`, `name`, `version` and `tokens.colors` are required.

```jsonc
{
  "id": "midnight",
  "name": "Midnight",
  "version": "1.0.0",
  "extends": "vora-dark",
  "tokens": {
    "colors": { "bgCanvas": "#0b0f17", "accent500": "#14b8a6" },
    "radii": { "lg": "14px" },
    "layout": { "sidebarWidth": "260px" }
  },
  "style": {
    "sidebar": { "fill": "#101828", "text": "#dbe4f0" },
    "page": { "size": "compact" }
  },
  "backgrounds": {
    "canvas": { "image": "canvas.jpg", "position": "center", "size": "cover", "tint": "rgba(11,15,23,0.5)" }
  }
}
```

A theme placed by hand may leave tokens out: they come from the built-in theme in `extends`, or from Vora Dark. One the editor writes is always complete (`BuiltInThemes.CopyInto`). `Vora.Application/Themes/BuiltIn/` repeats the web's built-in themes for that, so **change one in both places**; `theme/builtInFiles.test.ts` fails when they differ.

### Style

| Group | Settings | What it changes |
|---|---|---|
| `buttons` | `shape` square / rounded / pill, `radius`, `fill`, `text`, `border`, `highlight`, `highlightText` | every button except the main one, which keeps the accent |
| `tabs` | `style` pill / filled / underline (underline in the built-in themes), the same colors | tab strips |
| `fields` | `radius` 0-40, `fill`, `text`, `border` | boxes you type in and lists |
| `sidebar` | `fill`, `text`, `border`, `openFill`, `openText` | the menu, and the page that is open in it |
| `topBar` | `fill`, `text`, `border` | the bar across the top |
| `navigation` | `placement` attached / floating, `radius` | the menu's place, on a computer only |
| `page` | `size` compact / normal / large | the root font size, 93.75% or 112.5%, so text, controls and spacing scale together |
| `cards` | `border` | the edge of cards |
| `surfaces` | `look` solid / frosted / tinted | what menus, dialogs and buttons are made of |

`fields`, `sidebar`, `topBar` and `page` are for admin themes only. The web writes them as variables and `data-vora-*` marks in `theme/applyStyle.ts`, and `styles/tokens.css` reads them with the normal look as the fallback. **Keep control sizes in `rem`** there, or `page.size` stops reaching them.

A new setting needs: `TemplateStyle.cs` (what is allowed), `TemplateReadability.cs` when it is a text color, `theme/types.ts`, `applyStyle.ts`, `tokens.css`, and one entry in `components/Admin/Templates/themeFields.ts`, which draws its control.

### Pictures

`backgrounds.canvas` sits behind every page and `backgrounds.pageHeader` behind the page titles. `image` is a file in `assets/`, an `https` address or a `data:image` value; an `https` one tells that host who opened the admin. `tint` is a color laid over the picture so text stays readable.

An SVG data URI that points at a gradient contains `url(#id)`. Percent-encode those parentheses or the whole image is refused.

## What the server checks

The same rules as client templates (`TemplateManifestValidator`, `TemplateStyle`): a wrong value is refused with the setting's name. Text that is hard to read against its background is a warning, shown in the editor and on the card, and does not stop a save.

`ThemeMetaVM.Revision` is a hash of the manifest and its pictures. The web keeps its last downloaded copy under server, id and revision, so the admin opens in the right look and an edit shows at once.

## Endpoints

`Vora.Api/Endpoints/ThemeEndpoints.cs`, admins only except the pictures:

| Method | Path | Purpose |
|---|---|---|
| `GET` | `/api/admin/themes`, `/{id}` | the themes with manifest, warnings and `canEdit` |
| `POST` | `/api/admin/themes`, `/{id}/copy`, `/import` | make one |
| `PUT` | `/api/admin/themes/{id}` | save, with the revision that was opened; 409 when someone saved since |
| `DELETE` | `/api/admin/themes/{id}` | delete |
| `POST` | `/api/admin/themes/check` | what is wrong with an unsaved one |
| `POST` | `/api/admin/themes/{id}/pictures` | add a picture |
| `GET` | `/api/admin/themes/{id}/export`, `/{id}/manifest` | the zip, the manifest |
| `GET`, `PUT` | `/api/admin/themes/active` | the default; a change raises `AdminThemeChanged` |
| `GET` | `/api/admin/themes/{id}/assets/{file}` | a picture, without signing in, so uploads get a name nobody can guess |

## When a theme does not show up

The log names the reason on a line starting `Skipping admin theme` or `Rejected admin theme`: no `manifest.json`, a folder name that differs from the id, a reserved or repeated id, or a bad value.
