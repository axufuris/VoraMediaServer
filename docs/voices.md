# Vora's voices

The server can read any text aloud, so every client sounds the same and Roku, which has no voice for apps, can speak too. Used by comic read-along, and meant for ebooks without an audiobook as well. English only so far.

`GET /api/voices` answers `areReady`, `defaultVoice` and `voices`. `POST /api/voices/speech` takes `text` (up to 2,000 letters), `voice` and `speed` (0.5 to 2, normally left at 1 so that everybody shares one clip) and answers a signed `url` to an MP3, its length in `seconds`, and `words`: where each word is in the text (`start`, `length`) and in the sound (`from`, `to`).

## From text to sound

1. `SpokenParts` cuts long texts at the end of a sentence, because the model takes about 500 sounds at once.
2. `Pronouncer` turns the text into the sounds the model was trained on. `EnglishPronouncer` splits the text into words and marks, says numbers, prices and years as words (`NumberWords`), and picks between two ways to say a word ("close", "read", "live") from its neighbours. `EnglishWords` holds the word lists of misaki (Apache-2.0, American and British, in `Voices/Words`) and knows the endings -s, -ed and -ing.
3. A word outside the lists goes to espeak-ng (`EspeakWordSounder`). It is GPL-3, so Vora only ever runs it as a separate program. The Docker image installs it, and the Windows bundle carries its English part in `tools/espeak-ng`. That copy crashes without `--path`, so `EspeakWordSounder` always names the folder. Without it `LetterSounds` guesses from the spelling.
4. `KokoroSpeechEngine` runs Kokoro-82M (Apache-2.0) on the processor, 2 to 5 times faster than real time on 4 threads. The model also answers how long every sound lasts, which gives the time of each word.
5. `FFmpegVoiceEncoder` makes the MP3.

One text is spoken at a time. Up to 8 requests wait for their turn, more are answered with 503. Clips stay in `<data>/bookcache/voices` (`VoiceClipCache`, up to 1 GB, the least used ones go first). **Change the number in `VoiceClipCache.NameOf` when the same text should sound different.**

The files named in `VoiceCatalog` (330 MB, addresses, sizes and SHA-256 pinned there) are one `ModelPack` in `<data>/models/voices`, and `areReady` is true once every one of them is there. An admin downloads them on the Read-Along page, see [read-along.md](read-along.md#files-an-admin-downloads).

Speaking follows the account's read-along permission (`CanUseReadAlong`): without it `areReady` is false and `/speech` answers 403.

## Traps

- Use the full model. The quantized one is a third of the size and no faster, and it swallows words. The `q8f16` one crashes ONNX Runtime.
- Vora has no voice cloning and is not meant to get it.

## Which voice is used

A profile's own pick, then the server's default, then Vora's choice (`VoiceChoices.BuiltIn`), separately for e-books, speech in comics and captions in comics. Nothing is copied into a profile, so a changed default reaches everyone who hasn't picked. A stored voice that no longer exists is passed over.

| Endpoint | |
|---|---|
| `GET /api/voices` | `inUse` (`ebook`, `comic`, `comicNarrator`): what this profile hears. An app only needs this one. |
| `GET` / `PUT /api/voices/mine` | `chosen` (null where the profile follows the default) and `otherwise` (what counts then). A PUT replaces all three; an unknown voice answers 400. |
| `GET` / `PUT /api/voices/defaults` (admin) | the same for the whole server |
| `GET` / `PUT /api/voices/profiles/{id}` (admin) | the same for somebody else's profile |

The web shows one card for all three, `VoiceChoicesCard`, once the voices are downloaded. It leaves the e-book voice out until the web reads e-books with Vora's voices. A voice picked inside the comic reader is kept per device and wins there.
