# Vora's voices

The server can read any text aloud, so every client sounds the same and Roku, which has no voice for apps, can speak too. Used for comics, and for e-books without an audiobook. English only so far.

`GET /api/voices` answers `areReady`, `defaultVoice` and `voices`. `POST /api/voices/speech` takes `text` (up to 2,000 letters), `voice` and `speed` (0.5 to 2, normally left at 1 so that everybody shares one clip) and answers a signed `url` to an MP3, its length in `seconds`, and `words`: where each word is in the text (`start`, `length`) and in the sound (`from`, `to`).

## From text to sound

1. `SpokenParts` cuts long texts at the end of a sentence, because the model takes about 500 sounds at once.
2. `Pronouncer` turns the text into the sounds the model was trained on. `EnglishPronouncer` splits the text into words and marks, says numbers, prices and years as words (`NumberWords`), and picks between two ways to say a word ("close", "read", "live") from its neighbours. `EnglishWords` holds the word lists of misaki (Apache-2.0, American and British, in `Voices/Words`) and knows the endings -s, -ed and -ing.
   Marks around speech (`<Run!>`, `«»`, `‹›`, `⟨⟩`, `{}`) count as quotation marks, and `5 < 7` is "less than" (`ThoughtMarks`).
3. A word outside the lists goes to espeak-ng (`EspeakWordSounder`). It is GPL-3, so Vora only ever runs it as a separate program. The Docker image installs it, and the Windows bundle carries its English part in `tools/espeak-ng`. That copy crashes without `--path`, so `EspeakWordSounder` always names the folder. Without it `LetterSounds` guesses from the spelling.
4. `KokoroSpeechEngine` runs Kokoro-82M (Apache-2.0) on the processor, 2 to 5 times faster than real time on 4 threads. The model also answers how long every sound lasts, which gives the time of each word.
5. `FFmpegVoiceEncoder` makes the MP3.

One text is spoken at a time. Up to 8 requests wait for their turn, more are answered with 503. Clips stay in `<data>/bookcache/voices` (`VoiceClipCache`, up to 1 GB, the least used ones go first). **Change the number in `VoiceClipCache.NameOf` when the same text should sound different.**

The files named in `VoiceCatalog` (330 MB, addresses, sizes and SHA-256 pinned there) are one `ModelPack` in `<data>/models/voices`, and `areReady` is true once every one of them is there. An admin downloads them on the Read-Along page, see [read-along.md](read-along.md#files-an-admin-downloads).

Speaking follows the account's read-along permission (`CanUseReadAlong`): without it `areReady` is false and `/speech` answers 403.

## The device's own voice

Many device voices say "less than" for a `<` and "asterisk" for a `*`. So each app cleans a text right before it hands it to the device, and only there: the text on the page and the text sent to the server stay as written, and the places of words still match. The rule is `forDeviceVoice` in `spokenMarks.ts`; Android (`SpokenMarks.kt`) and the Apple apps (`SpokenMarks.swift`) have the same one with the same test cases. Change one, change all, and `ThoughtMarks` on the server.

- Marks around words become quotation marks. `<` and `>` stay when they stand between two numbers or single letters with the same spacing on both sides, or spaced between a word and a number as the only such mark.
- Stars, bullets, lines and a lone `#` are left out. `5 * 3` and `#1` stay.
- A text without a letter or number, such as `* * *` between scenes, isn't spoken.

Roku has no voice of its own and sends the text as it is.

## Traps

- Use the full model. The quantized one is a third of the size and no faster, and it swallows words. The `q8f16` one crashes ONNX Runtime.
- Vora has no voice cloning and is not meant to get it.

## Which voice is used

A profile's own pick, then the server's default, then Vora's choice (`VoiceChoices.BuiltIn`: Bella for e-books and for speech in comics, Michael for captions), separately for e-books, speech in comics and captions in comics. Nothing is copied into a profile, so a changed default reaches everyone who hasn't picked. A stored voice that no longer exists is passed over.

| Endpoint | |
|---|---|
| `GET /api/voices` | `inUse` (`ebook`, `comic`, `comicNarrator`): what this profile hears. An app only needs this one. Also `speed`, how fast this profile is read to (see below). |
| `GET` / `PUT /api/voices/mine` | `chosen` (null where the profile follows the default) and `otherwise` (what counts then). A PUT replaces all three voices; an unknown voice answers 400. `speed` changes only when it is sent. |
| `GET` / `PUT /api/voices/defaults` (admin) | the same for the whole server |
| `GET` / `PUT /api/voices/profiles/{id}` (admin) | the same for somebody else's profile |

The web shows one card for all three, `VoiceChoicesCard`, once the voices are downloaded. Every app has the same card in its settings. A voice picked inside a reader is kept per device and wins there.

**Listening first.** A play button beside each voice speaks `Hello, I'm {name}. This is how I sound when I read to you.` in the voice that is picked, at the speed that is picked. Every app sends exactly this text, so that the server makes each sample only once.

## Speed

`UserProfiles.ReadAloudSpeed`, 0.75 to 2, null for normal. It counts for e-books and comics read aloud by a voice, on every device. It is a profile's only: the server has no default for it, and one sent to `/defaults` is not kept.

- A `PUT` without `speed`, or with null, leaves it alone, because older apps don't send it. Normal speed is sent as 1. Anything outside the range answers 400. A server from before it answers no `otherwise.speed`, and the card then has no speed.
- Every app offers 0.75, 1, 1.25, 1.5, 1.75 and 2, in the card and in both readers.
- **A speed picked in a reader is kept on that device and wins there**, one for e-books and one for comics. Picking the profile's own speed there clears it, so that the device follows the profile again.
- Audiobooks, and the recording a book brings along, have a speed for each book (`UserReadingState.PlaybackSpeed`) and don't use this one.

