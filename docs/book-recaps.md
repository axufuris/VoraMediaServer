# Book recaps

A recap of an e-book and a list of who is who, up to the page the reader is on. Opened from the web reader's top bar. Code: `Vora.Application/Books/Recaps`, `RecapEndpoints`, `ReaderRecapPanel`, `useBookRecap`.

## No spoilers

- **Text after the open page is never sent.** The saved place is turned into a sentence (`ReadAlongPlaces.SentenceAt`), and `RecapPassages.Before` stops in front of it. The web reader saves the first words on the page, so the page that is open is not sent either.
- A finished book is sent to its end.
- The prompts carry no title, author or series, and tell the model to add nothing it knows from elsewhere. A model can still recognise a famous book, so this lowers the chance and doesn't remove it. The panel says AI wrote it.
- `RecapWriterTests` checks every sentence of a made-up book on both sides of the place.

## How one is written

1. The text read is cut from the start into parts of 24,000 characters (about 6,000 tokens), always at the same sentences.
2. Each whole part becomes short notes. They are kept per book file in `recaps/` under the converted books folder (`RecapNotes`, the newest 500 books), so the next recap sends only what was read since. A part's notes are used only for someone who has read all of it.
3. The notes, in order, and the pages after the last whole part become the recap. Notes too long for one request are condensed first.

Raise `RecapPrompts.Version` when a change should make kept notes be written again.

A recap is made in the background (`RecapJobs`), one at a time per profile, and is kept in memory until the server restarts. Parts are sent side by side on OpenAI and one by one elsewhere (`GetParallelismAsync`), each in its own scope because the usage log shares the database context.

## Who can use it

- **The server**: `ServerSetting.EnableBookRecaps`, off until an admin turns it on, on the AI page, which names where the text goes. Without an AI connection that can chat, nothing is offered.
- **The profile**: `UserProfile.BookRecapsEnabled`, off until the profile turns it on in the panel, which first says what is sent and where. Turning it off forgets the recaps written for it.

What leaves the server is the book's text up to the page, and nothing about the reader. Calls go through `IOpenAiClient` as `book_recaps`, so the monthly limit, house rules and usage page cover them.

## API

| Call | Answer |
| --- | --- |
| `GET /api/books/{id}/recap` | `isAvailable`, `isOn`, `isSentToOpenAi`, `state` (`None`, `Making`, `Ready`, `Failed`), `done` 0 to 1, `readTo`, `hasReadOn`, `problem`, `recap` (paragraphs), `people` (`name`, `about`). 404 when it isn't an e-book the profile can open. |
| `POST /api/books/{id}/recap` | Starts one at the saved place and answers the same. Save the place first. |
| `PUT /api/books/recaps` `{ isOn }` | The profile's own switch. |

Ask again every 2 seconds while `Making`.

## Limits

- E-books only. An audiobook has no text, and a comic's text is not read for this.
- A model on your own computer needs a context of about 8,000 tokens.
- Tried against a stand-in AI server. The wording has not been judged with a real model.
