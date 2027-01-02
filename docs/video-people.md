# People in Other Videos

An admin adds people (Dad, a grandchild, a friend) and tags them in the videos of an Other Videos library. Everybody can then see who is in a video, open a person and find all their videos. This has nothing to do with the cast of films and shows (`Actor`), which comes from metadata providers.

## Rules

- **Names, photos, birthdays and notes never leave the server.** Nobody is looked up online and nothing about them goes to the AI connection. They are kept out of logs and error messages too: a refusal never repeats the name.
- Only videos in a library of type `HomeVideo` can be tagged. A tag on any other title is refused (404).
- Only admins add, tag, edit, merge and delete. Everybody else sees a person once they can open at least one of that person's videos (`MediaAccessRules.Visible`), and the counts are the videos they can open.
- Names are unique whatever their case and spacing (`VideoPersonName.KeyOf`). Two people with one name need a surname.
- Deleting a person deletes their photo and tags. Videos are untouched.

## Server

- `VideoPeople` and `VideoPersonTags` (`PersonId` + `MediaItemId`, both cascade). Kept apart from `Actors` on purpose: those rows are made, matched and pruned by scans and by book authors.
- `VideoPeopleManager` over `IVideoPeopleRepository`, endpoints in `VideoPeopleEndpoints`:

| Call | What it does |
| --- | --- |
| `GET /api/people?libraryId=` | People, most videos first. An admin asking without a library also gets people with no video yet |
| `GET /api/people/{id}` | One person with their videos, newest first |
| `POST /api/people` | `{name}`; 409 when the name is taken |
| `PUT`, `DELETE /api/people/{id}` | `{name, birthday, note}` |
| `POST /api/people/{id}/merge` | `{duplicateId}`: `{id}` stays and takes the other's tags, and its photo, birthday and note where it has none |
| `PUT /api/people/tags` | `{mediaItemIds, addPersonIds, removePersonIds}`, up to 2,000 videos at once, all or nothing |
| `POST /api/people/{id}/photo?x&y&width&height` | An uploaded picture and the part to keep, as fractions of it |
| `GET /api/people/frames/{mediaItemId}?seconds=` | A frame of a video as JPEG, to choose from |
| `POST /api/people/{id}/photo/frame` | `{mediaItemId, seconds, crop}`: that frame as the photo |
| `DELETE /api/people/{id}/photo` | Takes the photo away |

- A photo is turned upright, cut square, kept at 720 px at most and saved without its EXIF data, so no location stays in it (`VideoPersonPicture`). Files are `person_*.jpg` in the custom artwork folder; a new one always gets a new name, so no cache shows the old one.
- A title's details carry `people` (null outside Other Videos), a library's items carry `personIds`, and `/api/search` answers `people`.
- `VideoPeopleChanged` goes to every client after any change, without details.
- Joining two versions of a video keeps the tags of both; splitting gives each video the tags ([`home-video-libraries.md`](home-video-libraries.md)).
- Backed up as `library.video-people`, photos excepted. Videos are matched by file path on restore.
- Tags of a video purged from the Trash are gone. If the file comes back later, it has to be tagged again.

## In the web app

`components/People/`. The video page has a **People** row with an **Add people** tile, the title menu has **People in this video…**, and the library has a **People** tab, a People filter (several people means videos they are all in) and **Select** for tagging many videos at once. `PeoplePickerModal` is the one picker for all of it: typing a name nobody has offers to add it. A person's page is `/people/{id}`, drawn by `ActorProfile`. Edit, merge and delete come from `usePersonActions`, on right-click of a person and as buttons on their page.

## Tests

`PostgresVideoPeopleTests` (access, tags, merging, joined and split videos), `VideoPeopleManagerTests`, `VideoPersonPictureTests`, `VideoPeopleEndpointTests` (who may do what), `VideoPeopleRestoreTests`, and the web tests in `components/People`.
