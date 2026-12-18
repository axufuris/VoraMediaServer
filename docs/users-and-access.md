# Users & Access

The admin page for accounts: who has one, what each can reach, and how new people sign up. It is built to stay usable on a server with dozens of accounts. Registration modes, invitations and admin-created accounts are in `docs/auth-and-devices.md`; tokens and security stamps in `docs/auth-tokens.md`.

## The page

`pages/Admin/UserManagementPage.tsx`, at `/admin/users/:tab` (and the `server/:serverId` mirror). The tab is in the address, like External Connections; the bare path and an unknown tab open **Accounts**.

- **Accounts**: `AccountsTable`. Search matches every word against the account's name, email and profile names. Filters: role (admins / not), status (on / turned off), a library the account can see (an account with every library matches any), and how it signs in (`Password`, each provider by name, or not signed in yet). Sort by name, last active or email. The filtering and sorting are plain functions in `accountFilters.ts`, tested on their own.
- Columns: a checkbox, the account (Admin, Off and You badges), libraries (`All libraries` or `n of m`, the names in the tooltip), features beyond libraries (Live TV, DVR, Requests, AI, Podcast feeds; `featureLabels`), profile count, sign-in methods, and last active.
- **Last active** is `UserVM.LastActiveAt`: the latest `ClientDevices.LastConnectedAt` among devices whose `LastUserId` is the account, read in one grouped query by `UserRepository.GetAllProjectedUsersAsync`. Shown as a day (`Today`, `3 days ago`, `Never`), the time in the tooltip.
- Ticking rows shows a bar with **Turn off**, **Turn on**, **Delete** and **Clear selection**. Each action asks first (danger tone), runs one request per account, reloads, and lists any account that failed with the server's reason. Turn off only sends the accounts that are on, Turn on only those that are off. The admin's own account can't be ticked.
- **Sign-up & invitations**: `SignUpCard` (the registration mode and the action that fits it) above `InvitationsPanel` (outstanding email invitations, revoke, and **New invitation** with its own expiry). An invitation sent from the card refreshes the list. `/admin/invitations` redirects here; the old Email Invitations page and its sidebar entry are gone, and the Users & Access entry carries their search words.

## The account panel

Clicking a row (or its name) opens `AccountPanel`, a panel at the right (full width on a phone) that keeps the table in view. Escape closes it unless a window opened from it is up. Its tabs:

- **Access**: a summary of the account's access, and **Edit access** opening `UserAccessModal`.
- **Profiles**: each profile with **Client settings**, **Showtimes** (`ShowtimesLocationModal`) and **Clear history**.
- **Devices**: the devices whose `LastUserId` is the account, newest first, with a link to Authorized Devices to block or rename one.
- **Account**: set a new password, email a reset link, turn the account off or on, delete it. The admin's own account gets the first two only.

## Account actions (`IAccountAdminManager`)

`Vora.Application/Users/AccountAdminManager.cs`, behind AdminOnly routes on `/api/users/{userId}`:

| Route | Does | Answers |
|-------|------|---------|
| `POST /disable` | Sets `Users.DisabledAt`, rotates the security stamp, revokes every refresh token, sends `UserAccessUpdated`. Nothing if already off. | 204; 400 *Not your own account*; 404 |
| `POST /enable` | Clears `DisabledAt`, rotates the stamp, sends `UserAccessUpdated`. | 204; 400 *Not your own account*; 404 |
| `DELETE /` | Deletes the account (every foreign key to `Users` cascades: profiles, history, ratings, playlists, devices, identities), then its profile pictures. | 204; 400 *Not your own account*; 404 |
| `PUT /password` `{ newPassword }` | Sets the password (8 characters or more), sets `HasPassword`, rotates the stamp, revokes refresh tokens: signed out everywhere. | 204; 400 *Password too short*; 404 |
| `POST /password-reset-email` | Sends the normal reset email (`IAuthManager.RequestPasswordResetAsync`) to the account's address. | 204; 409 *Email is off*; 404 |

## A turned-off account

`Users.DisabledAt` (null = on). Turning off keeps everything; it only stops sign-in:

- Password sign-in (`AuthManager.LoginAsync`) checks the password first, then throws `AccountDisabledException`; `PasswordSignInService` answers 403 *Sign-in refused* with the message, so a wrong password never reveals that the account exists and is off.
- `SignInExternalAsync` (OIDC, LDAP, the one-time code) and `VerifyCredentialsAsync` (the password check when a provider sign-in links to an existing account) refuse it.
- `RefreshAsync` refuses it and revokes the token family; `GenerateProfileTokenAsync` returns not found.
- Tokens already issued die at once: `GetUserSecurityStampAsync` filters on `DisabledAt == null`, so the stamp check fails on the next request.

Folded into `ChangesSinceInitial` (`docs/database.md`); every existing account is left on.
