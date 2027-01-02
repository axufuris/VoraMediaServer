# Device names

What a device is called wherever Vora shows it. How a device is tracked and which headers it sends: `docs/auth-and-devices.md`.

## Readable device names

Apps send what the system gives them, which is often a model code. `DeviceDisplayName.For(name, type)` (`Vora.Application/Devices/`) makes it readable in one place, where `ReadDeviceIdentity` reads the headers and where `ReadingLog.DeviceName` saves a place read offline, so no app has to know it:

- Roku sends only the model: `75S431` is "TCL Roku TV (75S431)". A model whose brand the pattern doesn't give away is "Roku TV (…)" when it starts with a screen size, else "Roku (…)". A name that says Roku is kept.
- Apple: `iPhone (iPhone16,1)` is "iPhone 15 Pro". Fire TV: `Amazon AFTKA` is "Amazon Fire TV Stick 4K Max (1st Gen)". Both come from `DeviceModelNames`: add new models there; an unknown one keeps its code.
- Samsung phones and tablets, and Fire tablets, name their family before the code. Everything else is kept as sent.
- The web app sends the browser and the system, "Chrome on Windows" (`utils/browserName.ts`).

Applying it twice changes nothing. At startup `IDeviceRepository.UseReadableNamesAsync` renames devices and reading places saved under a code. Nothing may decide how to play by the name: use `DeviceType`.

## The Devices page and nicknames

`GET /api/admin/devices` (admin only, `ClientDeviceVM`) lists every device; `PUT /api/admin/devices/{id}/block` and `/unblock`, and `DELETE`, act on one. `PUT /api/admin/devices/{id}/nickname` (`{ "nickname": "…" }`, 204, 404 for a device that is not there) gives an admin's own name for a device, the way a person names a speaker. `DeviceNickname.Normalize` trims it, turns runs of white space into one space, and refuses control characters and anything over 64 characters (400); an empty or missing nickname takes it off. It is stored in `ClientDevices.Nickname`. Neither device tracking nor a capability report writes it, so it stays when the client renames itself, and only the admin endpoints carry it: a device's own app never sees it. The Dashboard, History and the public API show it in place of the device's name. The Client settings Devices tab shows it too (`ProfileDeviceVM.nickname`, `docs/client-settings.md`).

`AuthorizedDevicesPage` (with `components/Admin/Devices/`) shows the nickname first and the device's own name beneath it; the pencil beside it renames, Enter saves and Escape cancels. It filters in the browser, since the whole list is already loaded: a **Device** box (every word must match somewhere in the nickname, name, client, type, system, address, location, or the last user's account or profile name) and a **Last user** list with the number of devices beside each name (`deviceList.ts`). **By user** groups the devices under the account that used each one last, in name order with a deleted account ("Unknown user") and anonymous devices last, each group folding away on its own; the choice is kept in `localStorage` (`admin_devices_grouped`). **Settings** on a row opens the last profile's Client settings on its Devices tab with that device ready to edit.
