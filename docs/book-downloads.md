# Downloading books and sending them to an e-reader

The *Save file* entry in the "more" menu of an e-book's or comic's page: a copy for use outside Vora. *Download* in the same menu is for offline reading in the apps. Code: `Vora.Application/BookDownloads`, `BookDownloadEndpoints`, `BookDownloadDialog` on the web.

## Who may

- The account permission *Allow book downloads* (`canDownloadBookFiles`, **off** by default, always on for an admin), the same one reading apps use (`docs/reader-apps.md`). Without it the entry isn't drawn and every address below answers 403.
- The profile's libraries and ratings apply: a title it can't open is not found.
- Protected books and audiobooks have no downloads.

## Addresses

| Address | What |
|---|---|
| `GET /api/book-downloads/{itemId}` | The title's files (`format`, `sizeBytes`, `hasEpubCopy`, `canSend`) and the profile's e-reader |
| `GET /api/book-downloads/{itemId}/{fileId}/url?epub=true` | A signed address for the file, good for an hour; 409 with the reason when it can't be had |
| `GET /api/book-downloads/file/{token}` | The file as an attachment, with ranges. Anonymous: a browser's own download can't send a token header |
| `POST /api/book-downloads/{itemId}/{fileId}/send` | Emails the file to the profile's e-reader; 409 with the reason |
| `GET` / `PUT /api/book-downloads/e-reader` | `address`, `isEmailReady`, `sentFrom`; an empty address removes it |

- The file is always the original. `epub=true` gives a MOBI or AZW3 as the EPUB the reader already uses (`IEbookShelf.FindEpub`), named after the original.
- A signed address keeps working for its hour when the permission is taken away meanwhile.

## Sending

- Uses the server's email settings (`docs/email.md`), template `BookDelivery`, with the file as `EmailMessage.Attachment`. The attachment is a path, read when the message is sent.
- **Sent while the viewer waits** (`SendImmediateAsync`), not queued, so they are told when it fails. What the mail server answered is only in the delivery log, for admins. A viewer leaving doesn't stop it.
- EPUB and PDF go as they are and a Kindle book goes as its EPUB. Comics archives aren't offered: e-readers don't take them by email.
- Files over 50 MB are refused, which is Amazon's limit for one email. Many mail providers stop at 20 to 25 MB, and then the send fails with a sentence that says so.
- The address is the profile's (`UserProfiles.EReaderAddress`): one plain address, nothing with a name or a list.
- A Kindle drops email from senders that aren't on its owner's approved list, without an error that reaches Vora. That is why the dialog names the server's from address.

Nothing has been sent to a real Kindle, Kobo or PocketBook.

## Tests

`BookDownloadManagerTests`, `BookDownloadEndpointTests`, `SmtpAttachmentTests` (a small mail server in the test), `BookDownloadDialog.test.tsx`.
