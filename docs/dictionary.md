# Dictionary

Looking a word up while reading. Apple TV and Roku have no dictionary of their own, so the server does it and every app gets the same answer.

`GET /api/dictionary?word=&language=` answers `{word, url, creditText, creditUrl, meanings: [{word, language, partOfSpeech, definitions: [{text, example}]}]}`. `language` is the book's (`en`, `en-GB`, `fra`), English without it.

| Answer | When |
| --- | --- |
| 400 | No word in the selection, or more than 4 words or 60 characters |
| 404 | No dictionary has it |
| 503 | No dictionary is on, or none could be reached within 10 seconds |

- `FeatureFlagsVM.Dictionary` says whether to offer it. It follows the plugins: switch Wiktionary off on the Plugins page and **Look up** is gone.
- **Show the credit** with the meanings, linked to `creditUrl`, and link `url` for the whole article. Wiktionary's licence (CC BY-SA 4.0) asks for both.
- `DictionaryWords` cleans the selection: quotes and punctuation around it, soft hyphens, curly apostrophes.
- `DictionaryCache` keeps the last 2,000 answers for a day, also the words nobody knows.
- The words people look up are never logged or stored. A word is part of the address asked for, so the `Wiktionary` HTTP client has no loggers.

## Wiktionary

The English Wiktionary explains words of many languages, in English. `WiktionaryDictionaryProvider` asks for the word as written, then in lower case, then without `'s`, and stops at the first with an entry in the book's language. When there is none, the other languages' entries are the answer.

- **"ran" alone says "simple past of run"**, so the meanings of "run" as the same part of speech follow it. Each meaning has its own `word`.
- **Wikimedia allows a client without contact details 10 requests a minute**, and 200 with them in the `User-Agent` ([limits](https://www.mediawiki.org/wiki/Wikimedia_APIs/Rate_limits), [format](https://foundation.wikimedia.org/wiki/Policy:Wikimedia_Foundation_User-Agent_Policy), both read 2027-01-01). Vora sends `Vora/<version> (<contact>)`. The plugin's **Contact** setting holds it: Vora's repository page unless an admin enters another web address or an email address. Anything else entered there is passed over for the repository page. Requests start at least a quarter of a second apart, because Wikimedia asks for fewer than 5. Cached words cost nothing. While Wiktionary says to wait, a look-up answers 503 straight away instead of holding the reader. A form whose root couldn't be fetched is answered without it and not kept.
- An empty definition is a heading for the ones under it, and a heading with text repeats them on the next lines. Only its first line is used.

## In the web reader

`ReaderSelectionBar` has **Look up** when the flag is on and the selection is short enough (`canLookUp`). `ReaderDictionaryPanel` shows three definitions of each meaning at first, and takes the focus so Escape closes it instead of reaching the book's frame.

## Adding another

Implement `IDictionaryProvider`. Providers are asked in turn until one has the word. Answer `NotFound` only when the source said so, and `Unavailable` when it couldn't be asked: a missing word is kept for a day.
