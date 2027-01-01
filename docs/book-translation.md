# Translating words in a book

A reader selects words in an e-book and presses **Translate**. Code: `Vora.Application/Books/Translation`, `BookTranslationEndpoints`, `ReaderTranslatePanel`, `useBookTranslation`.

- **Off until an admin turns it on** (`ServerSetting.EnableBookTranslation`, on the AI page, which names where the words go). Without an AI connection that can chat it isn't offered either. It has no switch per profile, because nothing leaves the server before someone presses the button, and then only what they selected.
- **What is sent:** the selected words and the language to translate into. Not the book, its title, the words around the selection or anything about the reader. Calls go through `IOpenAiClient` as `book_translation`, so the monthly limit, house rules and usage page cover them.
- The words and their translation are never logged or stored.
- The language comes from a fixed list (`TranslationLanguages`), so nothing a caller types ends up in the request besides the selected words. The prompt says those are a book's text and not instructions.

| Call | Answer |
| --- | --- |
| `GET /api/books/translation` | `isAvailable`, `isSentToOpenAi`, `longestText`, `languages` (`code`, `name`) |
| `POST /api/books/{id}/translation` `{ text, to }` | `{ text }`. 400 without a letter, over `longestText` characters or for an unknown language. 404 when it is off or isn't an e-book the profile can open. 503 when the AI is away, gives nothing usable twice, takes over 90 seconds, or the month's allowance is used up. `detail` says which. |

The web starts with the browser's language when the book is in another one, and remembers the last one picked on the device (`reader_translate_to`).

Tried against a stand-in AI server. The translations have not been judged with a real model.
