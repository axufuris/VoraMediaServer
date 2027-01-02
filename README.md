# Vora

A self-hosted media server with a cinematic, template-themed client. Vora
indexes your media library and surfaces it through a modern UI with
support for movies, TV, music, e-books, audiobooks, comics, IPTV with
DVR, multi-server clients, profiles, plugins, and scheduled visual
templates.

## Community

- **Discord:** [discord.gg/X8UsBptTGB](https://discord.gg/X8UsBptTGB) —
  help, bug reports, feature requests, QA builds and release news
- **Reddit:** [r/VoraMediaServer](https://www.reddit.com/r/VoraMediaServer)
- **Website:** [getvora.net](https://getvora.net)
- **Issues:** [GitHub Issues](https://github.com/axufuris/VoraMediaServer/issues)

## Tech stack

- **Backend:** .NET 10, C#, minimal APIs (`Vora.Api`)
- **Database:** PostgreSQL with the `vector` extension, EF Core
- **Real-time:** SignalR (`/hubs/Vora`)
- **Frontend:** React + TypeScript + Vite + Tailwind (`Vora.Web`)
- **Container:** Single Docker image bundling the API and React client;
  FFmpeg + Comskip included for transcoding and DVR commercial detection.
  An optional, smaller **transcode worker** image lets other machines'
  GPUs take playback transcodes (see
  [Optional: transcode workers](#optional-transcode-workers))
- **Windows:** an installer for the server (with its own PostgreSQL) and
  one for the transcode worker, both run as Windows services (see
  [Windows installer](#windows-installer))

## Running Vora

Vora is distributed as a Docker image at
`ghcr.io/axufuris/vora-media-server`. The container serves both the API
and the bundled React client on port `8080`. It expects a PostgreSQL
database with the `vector` extension enabled.

The full deployment is two pieces:

1. A PostgreSQL server (with `pgvector`).
2. The Vora container itself.

When the Vora container starts in any non-`Development` environment, it
automatically applies any pending EF Core migrations against the
configured database — so there's no manual schema step. You only need
to make sure the database exists and is reachable.

The sections below walk through each piece on a single Linux host using
Docker, with an Unraid-specific walkthrough at the end. The same
pattern works on TrueNAS Scale or any host with Docker installed; tweak
volume paths to match your system.

On a Windows PC you can skip Docker: **[the Windows installer](#windows-installer)**
sets up Vora and its own PostgreSQL as Windows services, and updates
itself from the admin pages.

### 1. Set up PostgreSQL with `pgvector`

The recommended path is the official `pgvector/pgvector` image, which
ships PostgreSQL with the `vector` extension prebuilt. Create a
dedicated data directory on the host and start the container:

```bash
mkdir -p /srv/vora/postgres-data

docker run -d \
  --name vora-postgres \
  --restart unless-stopped \
  -e POSTGRES_DB=vora \
  -e POSTGRES_USER=vora \
  -e POSTGRES_PASSWORD=change-me-to-a-strong-password \
  -p 5432:5432 \
  -v /srv/vora/postgres-data:/var/lib/postgresql/data \
  pgvector/pgvector:pg16
```

A few notes:

- Pin a specific Postgres major (`pg16`, `pg17`, …) rather than a moving
  tag. Postgres major upgrades require a manual `pg_upgrade` step.
- If Vora and Postgres will share a Docker network (recommended — see
  the compose example below), drop the `-p 5432:5432` publish so the
  database isn't exposed on the host's public interface.
- Pick a real password. The connection string is the only thing
  protecting your library metadata.

Once the container is healthy, verify that the `vector` extension is
available:

```bash
docker exec -it vora-postgres psql -U vora -d vora -c "CREATE EXTENSION IF NOT EXISTS vector;"
```

You should see `CREATE EXTENSION` (or `NOTICE: extension "vector"
already exists`). EF Core will also create the extension on first
migration, but running this once up front confirms the image is wired
up correctly.

### 2. Run the Vora container

Pull the image from GHCR and run it with a connection string pointing
at the Postgres container, a JWT secret for signing auth tokens, and
volume mounts for your media and persistent data. On first start, Vora
will apply all EF Core migrations against the database; subsequent
starts only apply new ones.

Make sure `ASPNETCORE_ENVIRONMENT` is **not** set to `Development`
(it's unset by default, which falls back to `Production` — that's what
you want for a server).

```bash
mkdir -p /srv/vora/data

docker run -d \
  --name vora \
  --restart unless-stopped \
  -p 8080:8080 \
  -p 7360:7360/udp \
  -e PUID=99 \
  -e PGID=100 \
  -e ASPNETCORE_HTTP_PORTS=8080 \
  -e ConnectionStrings__DefaultConnection="Host=vora-postgres;Port=5432;Database=vora;Username=vora;Password=change-me-to-a-strong-password" \
  -e Jwt__SecretKey="$(openssl rand -base64 64)" \
  -e StoragePaths__CustomArtwork=/app/data/custom_artwork \
  -e StoragePaths__OriginalArtworkCache=/app/data/original_artwork_cache \
  -e StoragePaths__EpgCache=/app/data/iptv/epg_cache \
  -e StoragePaths__IptvDvr=/app/data/iptv/dvr \
  -e StoragePaths__UserImages=/app/data/users \
  -e StoragePaths__Plugins=/app/data/plugins \
  -e StoragePaths__Subtitles=/app/data/subtitles \
  -e StoragePaths__VideoThumbnails=/app/data/video-thumbnails \
  -e StoragePaths__Logs=/app/data/logs \
  -e StoragePaths__Backups=/app/data/backups \
  -e StoragePaths__Templates=/app/data/templates \
  -e StoragePaths__Themes=/app/data/themes \
  -e StoragePaths__ConvertedBooks=/app/data/bookcache/converted \
  -e StoragePaths__ComicPages=/app/data/bookcache/pages \
  -e StoragePaths__ReadAlong=/app/data/readalong \
  -e StoragePaths__Models=/app/data/models \
  -e StoragePaths__OfflineCopies=/app/data/offlinecopies \
  -e StoragePaths__DataProtection=/app/data/dp-keys \
  -v /srv/vora/data:/app/data \
  -v /mnt/media/movies:/media/movies:ro \
  -v /mnt/media/shows:/media/shows:ro \
  -v /mnt/media/music:/media/music:ro \
  -v /mnt/media/audiobooks:/media/audiobooks:ro \
  -v /mnt/media/books:/media/books:ro \
  -v /mnt/media/comics:/media/comics:ro \
  --link vora-postgres \
  ghcr.io/axufuris/vora-media-server:latest
```

Vora is now reachable at `http://<host>:8080`. The first account you
create through the setup flow becomes the server admin, and signing in
opens the **Setup Guide**: your server's name, language and time zone,
playback and the GPU, remote access, sign-ups and email, the metadata,
artwork and ratings services, Live TV, radio, podcasts, music, AI and
backups. Each step saves as you go, every step after the basics can
be skipped, and you can run it again any time from **Settings →
Setup guide**. Then add your libraries. Leave out the folders you don't
have; what books and comics need is under
[Books, audiobooks and comics](#books-audiobooks-and-comics).

Key environment variables:

- `PUID` / `PGID` — the user and group the container runs as, just
  like Jellyfin, Plex, and the LinuxServer images. On startup, while
  still root, the container ensures a `vora` user/group with these
  ids, recursively chowns the `/app/data` and `/transcode` mounts to
  match, then drops privileges and runs the app as that user. This
  makes bind mounts writable no matter how the host directories are
  owned, with **no host-side `chown` needed**. The library mounts
  under `/media` are **never** chowned — they keep their host
  ownership (mount them `:ro` anyway). Defaults are `99` / `100`
  (Unraid's `nobody:users`); on a plain Linux host set them to your
  own `id -u` / `id -g`. Restarts are idempotent — the ids are
  re-applied cleanly every time. An optional `UMASK` (default `022`)
  controls the permissions of files the app creates.
- `ConnectionStrings__DefaultConnection` — Npgsql connection string.
  Use the **container name** of the Postgres service as `Host` when
  both run on the same Docker network.
- `Jwt__SecretKey` — long random string used to sign profile and
  account tokens, at least 32 characters (the server refuses to start
  with a shorter one or the placeholder). Generate once and keep it
  stable; rotating it invalidates every existing session.
- `TZ` — the container's time zone, e.g. `America/Chicago`. Without
  it a container runs on **UTC**. Times you set in Vora (the nightly
  scan, backups, a profile's allowed hours) are in your own time zone,
  whatever the server's is. The server's decides when a day starts and
  ends, and when the jobs run that nobody has set a time for. Either
  set this, or pick a zone under **Settings → General → Server time
  zone**, which overrides it.
- `StoragePaths__*` — locations inside the container for
  user-uploaded artwork, the original-artwork download cache, the IPTV
  EPG cache, DVR recordings, user profile images, uploaded plugins,
  downloaded subtitles, scrub-bar thumbnails, custom client templates and
  admin themes, converted e-books, resized comic pages, read-along
  timings, speech models and voices,
  smaller copies of films and episodes for saving offline,
  log files, backups and the keys that protect the saved SMTP password. Keep them all under
  one mounted volume so a single backup covers everything. The app's
  own folder (`/app`) is not writable, so a path must never point
  there. Any path you leave out goes in the same folder as the ones
  you did set, or in `/app/data` when none is set, so mounting
  `/app/data` is enough on its own. At startup Vora logs where each
  folder is, and raises an admin alert for any it cannot write to.
  Transcoder scratch (HLS segments, IPTV timeshift)
  lives under `/transcode` and is configured separately through the
  admin UI — that path should be a fast local disk or tmpfs.
  Custom client templates go in `StoragePaths__Templates` and admin
  themes in `StoragePaths__Themes`, one folder each with a
  `manifest.json`; the built-in ones are part of the app and are not in
  there. See
  [`docs/design/client-templates.md`](docs/design/client-templates.md)
  and [`docs/admin-theme-bundles.md`](docs/admin-theme-bundles.md).
  The server also writes a **resized-artwork cache** under
  `StoragePaths__CustomArtwork/imagecache` (posters/stills/backdrops
  the clients request through `/api/artwork/thumb`). It self-bounds at
  512 MB and needs no separate volume — see
  [`docs/artwork-image-cache.md`](docs/artwork-image-cache.md).

Media mounts should be read-only (`:ro`) unless you want Vora to
manage the files. Read-only is safer; the API only needs to read.

### docker-compose example

For most self-hosted setups it's easier to run the whole stack from a
single `docker-compose.yml`. The repo includes one tuned for local
development; the snippet below is a server-ready version:

```yaml
services:
  postgres:
    image: pgvector/pgvector:pg16
    container_name: vora-postgres
    restart: unless-stopped
    environment:
      POSTGRES_DB: vora
      POSTGRES_USER: vora
      POSTGRES_PASSWORD: change-me-to-a-strong-password
    volumes:
      - /srv/vora/postgres-data:/var/lib/postgresql/data

  vora:
    image: ghcr.io/axufuris/vora-media-server:latest
    container_name: vora
    restart: unless-stopped
    depends_on:
      - postgres
    ports:
      - "8080:8080"
      - "7360:7360/udp"
    environment:
      PUID: 99
      PGID: 100
      ASPNETCORE_HTTP_PORTS: 8080
      ConnectionStrings__DefaultConnection: "Host=postgres;Port=5432;Database=vora;Username=vora;Password=change-me-to-a-strong-password"
      Jwt__SecretKey: "REPLACE_WITH_A_LONG_RANDOM_STRING"

      # Without this the container runs on UTC and every scheduled
      # time in the admin settings is read against UTC.
      TZ: "America/Chicago"
      StoragePaths__CustomArtwork: /app/data/custom_artwork
      StoragePaths__OriginalArtworkCache: /app/data/original_artwork_cache
      StoragePaths__EpgCache: /app/data/iptv/epg_cache
      StoragePaths__IptvDvr: /app/data/iptv/dvr
      StoragePaths__UserImages: /app/data/users
      StoragePaths__Plugins: /app/data/plugins
      StoragePaths__Subtitles: /app/data/subtitles
      StoragePaths__VideoThumbnails: /app/data/video-thumbnails
      StoragePaths__Logs: /app/data/logs
      StoragePaths__Backups: /app/data/backups
      StoragePaths__Templates: /app/data/templates
      StoragePaths__Themes: /app/data/themes
      StoragePaths__ConvertedBooks: /app/data/bookcache/converted
      StoragePaths__ComicPages: /app/data/bookcache/pages
      StoragePaths__ReadAlong: /app/data/readalong
      StoragePaths__Models: /app/data/models
      StoragePaths__OfflineCopies: /app/data/offlinecopies
      StoragePaths__DataProtection: /app/data/dp-keys
    volumes:
      - /srv/vora/data:/app/data
      - /srv/vora/transcode:/transcode
      - /mnt/media/movies:/media/movies:ro
      - /mnt/media/shows:/media/shows:ro
      - /mnt/media/music:/media/music:ro
      - /mnt/media/audiobooks:/media/audiobooks:ro
      - /mnt/media/books:/media/books:ro
      - /mnt/media/comics:/media/comics:ro
```

Bring it up with `docker compose up -d`. Vora will wait for the
Postgres container to start, apply migrations, and then begin serving.

### Books, audiobooks and comics

Mount their folders like any other media, then add a library of each
kind: **E-books**, **Audiobooks** or **Comics**. Give each kind a folder
of its own.

| Library | Files it takes | A layout that reads well |
| --- | --- | --- |
| E-books | EPUB, AZW3, MOBI (also `.azw`, `.kf8`, `.prc`), PDF | `Author/Title/` or `Author/Series/02 - Title/`; a Calibre library works as it is |
| Audiobooks | M4B, M4A, MP3, FLAC, OGG, Opus, AAC, WMA, WAV | `Author/Title/` or `Author/Series/3 - Title/`, one folder for each book |
| Comics | CBZ, CBR, CB7, CBT, PDF | `Series (2016)/Series 012.cbz`; a `ComicInfo.xml` inside wins over the name |

E-books with copy protection are listed but can't be opened in Vora.
A PDF e-book is shown page by page, without text size, search or read-along.

- **Covers and details** come from the files first. Open Library and
  Audnexus fill in books and audiobooks without a key. For comics, add a
  free [Metron](https://metron.cloud) token or a
  [Comic Vine](https://comicvine.gamespot.com/api) key (see
  [Plugins and their settings](#plugins-and-their-settings)).
- **Read-along** lights up the sentence of an e-book while its audiobook
  plays. It is off until you turn it on under **Admin → Read-Along**,
  because listening to an audiobook keeps the processor busy. The speech
  model it needs (60 MB for the default one) is downloaded the first
  time. A [transcode worker](#optional-transcode-workers) can do the
  listening instead.
- **Reading comics aloud** needs two downloads that never start by
  themselves: press **Download** on the same page for the text reader
  (31 MB) and for Vora's voices (330 MB, English). Both run on your
  server.
- **Requests** go to Chaptarr or LazyLibrarian for e-books and
  audiobooks, and to Kapowarr or Mylar3 for comics. Add them under
  **Requests → Request Servers**.
- **Other reading apps**, such as KOReader, can browse your books over
  OPDS and keep their place in step with Vora. This is off until you turn
  on *Allow reading apps* under **Webhooks & API Keys → Reading Apps**.
  An account also needs *Allow book downloads* to fetch files. Each
  person makes a key under **Settings → Reading apps** and uses it as the
  password. The catalog is at `http://<host>:8080/opds`, and KOReader's
  progress sync server is `http://<host>:8080/koreader`.
- **Collections** can hold books, audiobooks and comics beside films and
  shows. Add them from a title's menu.
- **Reading history** can be brought over from Goodreads, StoryGraph,
  Calibre, Audiobookshelf, Komga or Kavita, by each person in their own
  account settings. For the last three, first enter the server's address
  on its plugin.

What Vora makes for books stays under `/app/data`, and needs no mount or
variable of its own:

| Folder | Holds | Size |
| --- | --- | --- |
| `bookcache/converted` | Kindle books turned into EPUB for the reader; made again when needed | no limit; safe to empty at any time |
| `bookcache/pages` | Comic pages resized for the screen; made again when needed | 4 GB at most |
| `bookcache/voices` | Spoken sentences; made again when needed | 1 GB at most |
| `readalong` | When each sentence of an audiobook is spoken; takes hours to make again and isn't in Vora's own backups, so copy it along when you move the server | a few MB a book |
| `models` | The speech model, the comic text reader and the voices; downloaded again when needed | about 60 MB to 1 GB |

Book folders can be mounted `:ro` like the rest. The one exception is a
library with *Save read-along files beside the books* on, which writes a
small file next to each book and needs a folder it can write to.

### Optional: GPU transcoding

Vora can transcode on an NVIDIA, Intel or AMD GPU (x86-64), or on the video
processor of a Rockchip board such as the RK3588 (arm64). Under **Settings →
Playback**, **Hardware acceleration** starts on
**Auto**: at startup Vora test-encodes a 2-second clip on each GPU it can
see (NVIDIA first, then Rockchip, Intel Quick Sync, then VAAPI) and uses the first
that works. **Test hardware** runs the same check on demand. If a GPU
can't start a stream, Vora retries that stream on the CPU.

#### NVIDIA

Install the NVIDIA Container Toolkit on the host and add a `deploy`
block to the `vora` service:

```yaml
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: 1
              capabilities: [gpu, video]
```

The image ships with `NVIDIA_VISIBLE_DEVICES=all` and
`NVIDIA_DRIVER_CAPABILITIES=all` baked in, so on any host that launches
it with the NVIDIA runtime, `libnvidia-container` injects `libcuda.so.1`
plus the NVENC/NVDEC and Vulkan/OpenCL driver libraries — CUDA decode,
NVENC encode, and the `tonemap_cuda` HDR→SDR filter all work out of the
box. **The host only needs the NVIDIA Container Toolkit runtime
enabled.** Don't override `NVIDIA_DRIVER_CAPABILITIES` with a narrower
value (e.g. `utility`) — that omits `libcuda.so.1` and you'll see
`Could not dynamically load CUDA` / `Cannot load libcuda.so.1` when a
transcode starts.

#### Intel or AMD

Pass the host's render devices into the `vora` service:

```yaml
    devices:
      - /dev/dri:/dev/dri
```

Nothing else is needed. The image's FFmpeg carries the Intel and AMD
VA-API drivers, Intel's Quick Sync runtime and the Vulkan drivers, and
the container's start script adds Vora's user to the group that owns
the render device, so there are no permissions to fix by hand. If it
still can't open the device, the container log says so at startup.
Intel tone-maps HDR on the GPU. AMD does too through Vulkan where the
card supports it; otherwise it decodes and encodes on the GPU and
tone-maps on the CPU.

#### Rockchip (new, being tested)

The host needs a kernel with Rockchip's media drivers (the vendor "BSP"
kernel, as in Armbian's `vendor` images or Joshua Riek's Ubuntu for
RK3588), so that `/dev/mpp_service` exists. A mainline kernel has no
`/dev/mpp_service` and Vora transcodes on the CPU there. Pass the devices
into the `vora` service:

```yaml
    devices:
      - /dev/mpp_service:/dev/mpp_service
      - /dev/rga:/dev/rga
      - /dev/dri:/dev/dri
      - /dev/dma_heap:/dev/dma_heap
```

The container adds Vora's user to the groups that own those devices and says
in its log at startup when it still can't open one. The chip decodes, scales
and encodes; HDR is tone-mapped on the CPU (its encoder is 8-bit, so a
transcode never keeps HDR), and burned-in subtitles are drawn on the CPU.
If something looks or fails wrong, turn the **Hardware acceleration** setting
to **Off** and tell us what you saw, with the server log.

### Optional: transcode workers

Vora can hand playback transcodes to **other machines**: a gaming PC
with an NVIDIA card, a few mini PCs with Intel graphics, or the GPU
nodes of a Kubernetes cluster. Each one runs the small transcode worker
image, `ghcr.io/axufuris/vora-transcode-worker`. The worker connects
out to your server: nothing connects to the worker, it opens no ports
and it never touches the database. Clients only ever talk to the
server; the worker sends each finished piece of video back to it.

The server still makes every decision. When a stream needs a transcode
and a worker has a free slot, the worker runs it; otherwise the server
runs it as it always has. If a worker is stopped or drops off mid-stream,
the stream carries on from the server (or another worker) after a short
pause. Live TV, DVR, scrub-bar thumbnails and intro/credit detection stay
on the server. Workers are off unless you turn them on.

Workers need Vora 1.5.0 or later, and each worker runs the image of its
server's version.

**1. On the server**, add three variables and restart the container:

| Variable | Value |
| --- | --- |
| `Workers__Enabled` | `true` lets workers connect. |
| `Workers__JoinToken` | A long random string, e.g. the output of `openssl rand -hex 32`. Every worker needs the same value. Treat it like a password. |
| `Workers__Dispatch` | `true` sends transcodes to workers. With `false`, workers connect and show in the log, but every transcode still runs on the server, which is a safe way to check a new worker first. |

The server's log then says `Transcode workers can connect at
/hubs/workers with the join token.` (and, with dispatch on, `Playback
transcodes go to a transcode worker with a free slot, else run on this
server`). Leave **Hardware acceleration** and **Hardware encoding** on
under **Settings → Playback** (they are on by default),
even if the server has no GPU of its own: they are what sends a video
encode to a worker's GPU.

**2. On each worker machine**, run the worker with its GPU passed in.
With an NVIDIA card (the NVIDIA Container Toolkit on Linux, or Docker
Desktop on Windows):

```bash
docker run -d \
  --name vora-worker \
  --restart unless-stopped \
  --gpus all \
  -e Vora__ServerUrl=http://192.168.1.10:8080 \
  -e Vora__JoinToken=the-same-string-as-the-server \
  -e Vora__WorkerName=gaming-pc \
  -v /mnt/media/movies:/media/movies:ro \
  -v /mnt/media/shows:/media/shows:ro \
  ghcr.io/axufuris/vora-transcode-worker:latest
```

For an Intel or AMD GPU, use `--device /dev/dri` in place of
`--gpus all`. The same worker in a `docker-compose.yml`:

```yaml
services:
  vora-worker:
    image: ghcr.io/axufuris/vora-transcode-worker:latest
    container_name: vora-worker
    restart: unless-stopped
    environment:
      Vora__ServerUrl: "http://192.168.1.10:8080"
      Vora__JoinToken: "the-same-string-as-the-server"
      Vora__WorkerName: "gaming-pc"
    volumes:
      - /mnt/media/movies:/media/movies:ro
      - /mnt/media/shows:/media/shows:ro
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: 1
              capabilities: [gpu, video]
    # Intel or AMD instead of the deploy block:
    # devices:
    #   - /dev/dri:/dev/dri
```

The worker's variables:

| Variable | Required | Meaning |
| --- | --- | --- |
| `Vora__ServerUrl` | yes | The server's address as the worker reaches it: `http://<server-ip>:8080` on your network, or your `https://` address. |
| `Vora__JoinToken` | yes | The server's `Workers__JoinToken`. |
| `Vora__WorkerName` | no | The name in the server's log. Defaults to the container's host name. |
| `Vora__MaxGpuTranscodes` | no | How many transcodes it runs on its GPU at once. Default `2`. |
| `Vora__MaxCpuTranscodes` | no | How many it runs on its CPU at once. Default `0`: the worker only takes GPU work, and remuxes stay on the server. CPU slots take remuxes, a transcode whose GPU attempt failed, and video encodes when the server's **Hardware encoding** is off. |
| `Vora__ListenToBooks` | no | Whether it listens to audiobooks for read-along when **Read-Along** is on, so the server's processor stays free. It uses half of this machine's processor at a low priority. Default `true`. |
| `Vora__PathMappings` | no | Where the server's media folders are on this worker, when they are mounted at other paths (below). |
| `PUID` / `PGID` | no | The user the worker runs as, as on the server. Defaults `99` / `100`. |
| `Vora__TempDirectory` | no | Scratch space for the video before it is sent to the server; each piece is deleted once sent. The speech model for read-along is kept here too. Default `/tmp/vora-worker`. |

**How the worker reads your media.** Pick whichever is easiest:

- **Mount the media at the same paths as the server** (`/media/movies`,
  `/media/shows`, …), read-only, as in the examples. The worker reads the
  files directly. Best for speed.
- **Mount it at other paths** and tell the worker where, one
  `server path => worker path` per line, e.g.
  `Vora__PathMappings: "/media/movies => /mnt/nas/movies"`. In compose,
  several lines go in a block: `Vora__PathMappings: |` followed by one
  mapping per indented line.
- **Mount nothing.** The worker streams each file from the server over
  the network instead. It works anywhere, at the cost of the file's
  bitrate on your network for each stream.

**Run the same version as the server.** Use `:latest` on both, or the
same version number on both, and update them together. A worker of
another version is refused, and its log names both versions.

**Check it worked.** The worker's log shows its GPU test (`Hardware
test: NVIDIA (NVENC) … encoded a test clip`) and then `Registered with
http://192.168.1.10:8080/ as worker …`. The server's log shows
`Transcode worker gaming-pc (version …) joined`. Play something that
needs a transcode: the server logs `The transcode of … goes to transcode
worker gaming-pc on a GPU slot.`, and **Playback info** in the player
shows the worker's encoder. To try a machine before connecting it, run
the self-test, which tests its GPUs and a sample transcode and prints a
report (`--device /dev/dri` for Intel or AMD):

```bash
docker run --rm --gpus all ghcr.io/axufuris/vora-transcode-worker:latest self-test
```

If the worker's log says the server **refused the join token**, the two
tokens differ; if it says the server **doesn't accept transcode
workers**, the server is missing `Workers__Enabled=true` or the token,
or is still on an older image.

**Through a reverse proxy.** On your own network, point workers at the
server's own address and skip the proxy. A worker that has to come in
through your HTTPS address needs the proxy to pass WebSockets and to
accept uploads of several megabytes each, one per few seconds of video:
on Nginx and Nginx Proxy Manager, set `client_max_body_size 100m;`
(Nginx's default of 1 MB refuses them).
The worker's join token, your media and the transcoded video all travel
over that connection, so use HTTPS for anything outside your home
network.

**Where it runs.** Linux with Docker and any NVIDIA, Intel or AMD GPU.
Windows with an NVIDIA card, Intel graphics (Quick Sync) or an AMD card
(AMF, beta) through the worker installer below; Docker Desktop on Windows
reaches NVIDIA cards only. Docker on macOS has no GPU.
On Kubernetes, run one worker per GPU node as a DaemonSet; see
[`docs/distributed-transcoding.md`](docs/distributed-transcoding.md).
Stopping or updating a worker moves its streams to the server or another
worker; nothing needs to be drained by hand.

**A Windows worker without Docker.** Run `Vora-Worker-Setup-X.Y.Z.exe`
from the server's release on GitHub, with the same version as the server.
Its pages ask for the server's address and join token (**Check** tries
them), a name and how many GPU and CPU transcodes to run (**Test this
PC** runs the self-test), how it reads your media (over the network from
the server, or from a share with `server path => \\nas\share` mappings)
and which account runs it (the built-in one, or a user that can reach
the share). It runs as the `VoraWorker` service, opens no ports, and
installs the server's version by itself when the server is updated.
Silent install: `Vora-Worker-Setup-X.Y.Z.exe /VERYSILENT /SUPPRESSMSGBOXES
/SERVER=http://192.168.1.10:8080 /NAME=gaming-pc /GPU=2 /CPU=0`, with the
join token in the environment variable `VORA_SETUP_JOIN_TOKEN` (never on
the command line). Details in [`docs/windows-worker.md`](docs/windows-worker.md).

### Windows installer

Windows 11 version 23H2 or later, or Windows Server 2019 or later, 64-bit.
Every release from 1.5.0 on carries the installer: download
`Vora-Server-Setup-X.Y.Z.exe` from the release's assets on
[GitHub](https://github.com/axufuris/VoraMediaServer/releases). It isn't
code-signed yet, so Windows SmartScreen may ask first: **More info → Run
anyway**.

It asks three things:

- **Network**: the port for the web app (8080 unless it is taken), and
  whether to allow connections when the PC is on a *Public* network
  (off; home and work networks are allowed).
- **Database**: Vora's own PostgreSQL, installed and looked after for you
  (the usual choice), or your own PostgreSQL 13 or later with `pgvector`,
  by connection string.
- **Run as**: the built-in service account, or a Windows user. Choose a
  user only when your media is on another computer: the built-in account
  can't sign in to a NAS. Add those libraries by UNC path
  (`\\nas\media\movies`); a mapped drive letter like `Z:` is invisible
  to a service. When a scan can't open a library folder, a notice in the
  admin pages names the folder and says what to change.

Then open `http://localhost:8080` (or the port you chose) and create the
admin account, as on Docker. Vora starts with Windows and runs whether or
not anyone is signed in.

| Where | What |
| --- | --- |
| `C:\Program Files\Vora` | the program, FFmpeg and PostgreSQL |
| `C:\ProgramData\Vora\config\appsettings.json` | settings; restart the `Vora` service after editing |
| `C:\ProgramData\Vora\data` | artwork, thumbnails, subtitles, backups (`data\backups`), logs (`data\logs`) |
| `C:\ProgramData\Vora\postgres-data` | the database |

**GPU transcoding** works on NVIDIA cards, Intel graphics (Quick Sync)
and AMD cards (AMF, beta: tested by testers rather than by us). Leave
hardware acceleration on Auto: it tries NVIDIA, then Intel, then AMD, and
uses the first that passes a 2-second test encode. Intel graphics are
often switched off in the PC's firmware settings when a graphics card is
fitted; turn them on there if you want Quick Sync beside the card.

**Keep the PC awake.** A sleeping PC can't stream, and a recording
scheduled while it sleeps is missed: Vora keeps Windows from sleeping on
its idle timer while it streams, records or transcodes, but it can't wake
a PC that is already asleep. On a PC that serves Vora, set **Settings →
System → Power & battery → Screen, sleep & hibernate timeouts → When
plugged in, put my device to sleep after** to **Never** (or run
`powercfg /change standby-timeout-ac 0` and `powercfg /change
hibernate-timeout-ac 0` as administrator). Closing a laptop's lid still
sleeps unless you change what the lid does.

**Antivirus.** Microsoft Defender scans every file Vora writes, which slows
transcoding and the database. Excluding the folders that only hold Vora's
own working files is safe and helps; leave your media and
`C:\Program Files\Vora` scanned. In PowerShell as administrator:

```powershell
Add-MpPreference -ExclusionPath "C:\ProgramData\Vora\transcode", "C:\ProgramData\Vora\temp", "C:\ProgramData\Vora\postgres-data"
```

**Transcode workers** are set in the config file rather than environment
variables: add `"Workers": { "Enabled": true, "JoinToken": "…",
"Dispatch": true }` beside the `"Vora"` section, then restart the `Vora`
service.

**Updating.** When a new release is out, the admin sidebar's version gets
a dot and **Settings** shows **Update to X.Y.Z**. One click checks
the release's signature, saves a copy of the database and a backup,
downloads the installer, and installs it; Vora restarts by itself a few
minutes later. If streams, recordings or tasks are running it asks first.
The update's logs are in `C:\Windows\SystemTemp\VoraUpdate`. Running a
newer installer by hand also upgrades and keeps your settings and data,
but saves no copy of the database first.

**Install updates automatically** on the same card lets Vora install a new
release by itself in a nightly window (03:00 to 05:00 unless you change
it) when nothing is playing, recording or about to record. It is off by
default, and a release that failed to install is never tried again
automatically.

**If Vora doesn't come back after an update**, put the database back and
reinstall the release you had. In PowerShell as administrator:

```powershell
& "C:\Program Files\Vora\setup\Vora.ServerSetup.exe" restore-snapshot --no-start
```

That restores the copy the update saved (Vora stays stopped). Then run the
previous release's `Vora-Server-Setup-X.Y.Z.exe` from
[GitHub](https://github.com/axufuris/VoraMediaServer/releases); it starts
Vora. See [`docs/windows-updates.md`](docs/windows-updates.md).

**Moving from Docker.** Make a backup on the Docker server (Admin →
Backup & Restore), install Vora on Windows, create your libraries with the
same names and types and scan them, then upload the backup there and
restore it. The restore lists the backup's folders (`/media/Movies` and
the like) with where each one is on this PC, filled in from your library
with the same name; check them before restoring, so the libraries keep
their Windows folders and hand edits find their files. See
[`docs/backups.md`](docs/backups.md).

**Silent install:** `Vora-Server-Setup-X.Y.Z.exe /VERYSILENT
/SUPPRESSMSGBOXES /PORT=8080`; add `/PUBLIC=1` for Public networks, and
`/ACCOUNT=DOMAIN\user` with the password in the environment variable
`VORA_SETUP_SERVICE_PASSWORD`. To use your own PostgreSQL, put its
connection string in `VORA_SETUP_CONNECTION_STRING` first.

**Uninstall** from Settings → Apps. It asks whether to delete your data
in `C:\ProgramData\Vora` too (no by default, so a reinstall picks up where
you left off). Silently: `"C:\Program Files\Vora\unins000.exe" /VERYSILENT`
keeps the data, and `/DELETEDATA=1` removes it. Either way the update's
working folder in `C:\Windows\SystemTemp\VoraUpdate` goes too.

### Unraid

Unraid users typically install both containers from **Apps → Add
Container** (Community Applications) using a manual template. Both
templates need the **Network Type** set to the same custom Docker
network so the Vora container can resolve Postgres by its container
name. Create one first if you don't already have a user-defined
bridge:

```
Settings → Docker → Add Network → bridge → name it "vora"
```

Then add each container. The fields below assume the Unraid array is
mounted at `/mnt/user` and that your media lives under
`/mnt/user/media`.

**Postgres container**

| Field | Value |
| --- | --- |
| Name | `vora-postgres` |
| Repository | `pgvector/pgvector:pg16` |
| Network Type | `vora` (the custom bridge above) |
| Console shell | `Bash` |
| Restart Policy | `unless-stopped` |
| Path: `/var/lib/postgresql/data` | `/mnt/user/appdata/vora-postgres` |
| Variable: `POSTGRES_DB` | `vora` |
| Variable: `POSTGRES_USER` | `vora` |
| Variable: `POSTGRES_PASSWORD` | a strong password you generate |

Leave the port unmapped — keeping Postgres off the LAN is safer, and
the Vora container will reach it over the internal Docker network.
Apply, then wait for the container to go green in the Docker tab.

**Vora container**

| Field | Value |
| --- | --- |
| Name | `vora` |
| Repository | `ghcr.io/axufuris/vora-media-server:latest` |
| Network Type | `vora` (same custom bridge as Postgres) |
| Restart Policy | `unless-stopped` |
| Port: container `8080` | host `8080` (or any free port) |
| Variable: `PUID` | `99` (Unraid's `nobody`) |
| Variable: `PGID` | `100` (Unraid's `users`) |
| Path: `/app/data` | `/mnt/user/appdata/vora` |
| Path: `/media/movies` | `/mnt/user/media/movies` — Access Mode `Read Only` |
| Path: `/media/shows` | `/mnt/user/media/shows` — Access Mode `Read Only` |
| Path: `/media/music` | `/mnt/user/media/music` — Access Mode `Read Only` |
| Path: `/media/audiobooks` *(optional)* | `/mnt/user/media/audiobooks` — Access Mode `Read Only` |
| Path: `/media/books` *(optional)* | `/mnt/user/media/books` — Access Mode `Read Only` |
| Path: `/media/comics` *(optional)* | `/mnt/user/media/comics` — Access Mode `Read Only` |
| Variable: `ASPNETCORE_HTTP_PORTS` | `8080` |
| Variable: `ConnectionStrings__DefaultConnection` | `Host=vora-postgres;Port=5432;Database=vora;Username=vora;Password=<the password from above>` |
| Variable: `Jwt__SecretKey` | a long random string (e.g. output of `openssl rand -base64 64` from any shell) |
| Variable: `StoragePaths__CustomArtwork` | `/app/data/custom_artwork` |
| Variable: `StoragePaths__OriginalArtworkCache` | `/app/data/original_artwork_cache` |
| Variable: `StoragePaths__EpgCache` | `/app/data/iptv/epg_cache` |
| Variable: `StoragePaths__IptvDvr` | `/app/data/iptv/dvr` |
| Variable: `StoragePaths__UserImages` | `/app/data/users` |
| Variable: `StoragePaths__Plugins` | `/app/data/plugins` |
| Variable: `StoragePaths__Subtitles` | `/app/data/subtitles` |
| Variable: `StoragePaths__VideoThumbnails` | `/app/data/video-thumbnails` |
| Variable: `StoragePaths__Logs` | `/app/data/logs` |
| Variable: `StoragePaths__Backups` | `/app/data/backups` |
| Variable: `StoragePaths__Templates` | `/app/data/templates` |
| Variable: `StoragePaths__Themes` | `/app/data/themes` |
| Variable: `StoragePaths__ConvertedBooks` | `/app/data/bookcache/converted` |
| Variable: `StoragePaths__ComicPages` | `/app/data/bookcache/pages` |
| Variable: `StoragePaths__ReadAlong` | `/app/data/readalong` |
| Variable: `StoragePaths__Models` | `/app/data/models` |
| Variable: `StoragePaths__OfflineCopies` | `/app/data/offlinecopies` |
| Variable: `StoragePaths__DataProtection` | `/app/data/dp-keys` |
| Path: `/transcode` | `/mnt/user/appdata/vora-transcode` (or a fast scratch disk) |

`PUID=99` / `PGID=100` are Unraid's `nobody:users`, which own
everything under `/mnt/user` by default — so Vora writes to its
`appdata` and `transcode` shares out of the box with no manual
`chmod`/`chown`. They're already the container defaults; the rows
above just make them visible and editable on the template. If your
shares are owned by a different user, set these to that user's id
instead.

Apply. Vora will auto-migrate the database on first launch (watch the
container log if you want to confirm — you should see
`Applying N pending database migration(s)`). Once it's up, open
`http://<unraid-ip>:8080` and create the first account, which becomes
the server admin.

For an Intel or AMD GPU on Unraid, set the template's **Intel/AMD GPU**
field to `/dev/dri` (or add `--device=/dev/dri` to **Extra
Parameters**).

For NVIDIA GPU transcoding on Unraid, install the **Nvidia-Driver**
plugin from CA, then on the Vora container template set **Extra
Parameters** to `--runtime=nvidia`. That's the only change required —
the image already carries `NVIDIA_VISIBLE_DEVICES=all` and
`NVIDIA_DRIVER_CAPABILITIES=all`, so you do **not** need to add those
variables by hand (Unraid's `--runtime=nvidia` path ignores the compose
`deploy` capabilities list, which is why baking them into the image is
what makes CUDA work here). To pin a specific GPU, you can still add a
`NVIDIA_VISIBLE_DEVICES` variable set to its UUID from `nvidia-smi`, but
leave `NVIDIA_DRIVER_CAPABILITIES` alone — narrowing it drops
`libcuda.so.1` and breaks transcoding.

**Transcode workers on Unraid.** To let other machines take transcodes
(see [Optional: transcode workers](#optional-transcode-workers)), open
the Vora container's template, click **Show more settings**, and set
**Transcode Workers: Enabled** to `true`, **Transcode Workers: Join
Token** to a long random string and **Transcode Workers: Dispatch** to
`true`. An older template has no such fields: use **Add another Path,
Port, Variable, Label or Device** → **Variable** for each of
`Workers__Enabled`, `Workers__JoinToken` and `Workers__Dispatch`.

To run a worker on another Unraid server, install **Vora-Transcode-Worker**
from **Apps** (or, until the template shows up there, add a container by
hand under **Docker → Add Container**). Its fields:

| Field | Value |
| --- | --- |
| Name | `vora-worker` |
| Repository | `ghcr.io/axufuris/vora-transcode-worker:latest` (the same tag as the server) |
| Network Type | `bridge` (anything that can reach the Vora server) |
| Extra Parameters | `--runtime=nvidia` for an NVIDIA card (with the **Nvidia-Driver** plugin) |
| Device | `/dev/dri` for an Intel or AMD GPU |
| Variable: `Vora__ServerUrl` | `http://<vora-server-ip>:8080` |
| Variable: `Vora__JoinToken` | the Vora server's join token |
| Variable: `Vora__WorkerName` | a name for this machine, e.g. `tower-2` |
| Path: `/media/movies` | the movies share, Access Mode `Read Only` (repeat for each library, at the same container paths as the Vora server) |

The worker needs no appdata and no ports.

### Behind a reverse proxy

Nothing to configure. Vora reads the real client address from the `X-Forwarded-For` header whenever the connection comes from a private network (`127.0.0.0/8`, `10.0.0.0/8`, `172.16.0.0/12` — which includes Docker's networks — `192.168.0.0/16`, and IPv6 unique-local / link-local). That covers a proxy on the same machine, in Docker beside Vora (Nginx Proxy Manager, SWAG, Traefik, Caddy), or elsewhere on your LAN, and chains such as a Cloudflare tunnel feeding a proxy. The real address is what the **Devices** page shows and locates, what per-client rate limits use, and what decides whether a stream counts as remote for your remote-bitrate and upload limits.

It can't be spoofed from the internet: an address on the public internet is never trusted to forward, and the header is read from the right, stopping at the first address that isn't one of your own proxies.

To narrow it to specific proxies, or turn it off:

```yaml
environment:
  - ForwardedHeaders__KnownProxies__0=192.168.1.5        # only this proxy
  - ForwardedHeaders__KnownNetworks__0=172.18.0.0/16     # or only this network
  - ForwardedHeaders__Enabled=false                      # or not at all
```

Listing any proxy or network replaces the private-network default. **Without a proxy**, devices on your LAN that reach the container through Docker's port mapping can appear as Docker's gateway (for example `172.20.0.1`); on Unraid, give the container its own address (Network Type **br0**) to see each device's own address.

### Upgrading

When a new image is published, pull it and restart the Vora container.
On startup it detects any new EF Core migrations and applies them
automatically before serving traffic; your `/app/data` volume and the
Postgres data directory persist across upgrades. If a migration fails,
the container exits without serving traffic — check the logs, fix the
issue, and restart. Background tasks that were queued or running when the
container stopped (a library scan, a subtitle pass, thumbnails) are queued
again on startup instead of being lost.

## Bootstrapping plugin API keys from environment variables

You can supply plugin API keys (and any other plugin setting) as
environment variables in your `docker run` / `docker-compose.yml`.
On startup Vora reads them, validates that the plugin and setting key
both exist, and writes the value into the database — but **only when
the row is empty**. Once a value lives in the database, the seeder
leaves it alone so changes you make later through the admin UI are
preserved across container restarts.

### Format

```
Vora__PluginSettings__<pluginId>__<settingKey>=<value>
```

The double underscores are the standard .NET configuration separator;
they map to the `Vora:PluginSettings:<pluginId>:<settingKey>` config
path inside the app. The `<pluginId>` matches the plugin's internal
id (see the table below), and `<settingKey>` is one of the setting
keys that plugin defines.

Every plugin also responds to a special `is_enabled` key, so you can
enable or disable a plugin from compose:

```
Vora__PluginSettings__openai_recommendations__is_enabled=true
```

### What gets seeded, what doesn't

The seeder runs once per container start, after database migrations
and before workers come up. For each environment variable it sees, it:

1. **Verifies the plugin exists.** If `<pluginId>` doesn't match an
   installed plugin, the variable is skipped with a warning in the
   logs:
   `WARN  Plugin settings environment variable references plugin 'foo', but no plugin with that id is installed — skipping.`
2. **Verifies the setting key exists.** If `<settingKey>` isn't a
   recognized setting for that plugin (and isn't `is_enabled`), it's
   skipped with:
   `WARN  Plugin 'tmdb_metadata' has no setting named 'bogus_key' — skipping seed value.`
3. **Checks the database.** If the setting already has a non-empty
   value in the database, the env var is ignored — admin UI edits win.
   The seed only fires when the row is missing or blank.
4. **Redacts values in logs.** The seeder logs which keys it wrote
   (`fanart_artwork.api_key`, `tmdb_metadata.api_key`, …) but never
   the values themselves, so API keys never end up in your log files
   or the in-app log viewer.

### Plugins and their settings

The table below lists every plugin shipped with Vora and the settings
it accepts. Every plugin also supports `is_enabled` (`true` / `false`)
in addition to the keys shown.

| Plugin id | Plugin name | Settings |
| --- | --- | --- |
| `tmdb_metadata` | The Movie Database (TMDB) | `api_key` |
| `tmdb_discovery` | TMDB Discovery Engine | `discovery_region`, `discovery_language` |
| `tmdb_artwork` | TMDB Artwork | — |
| `tvdb_metadata` | The TV Database (TVDB) | `api_key`, `subscriber_pin` |
| `tvdb_artwork` | TVDB Artwork | — |
| `omdb_imdb` | OMDb — IMDb Ratings | `api_key` |
| `omdb_metacritic` | OMDb — Metacritic (Critic), movies only | — *(uses the `omdb_imdb` key)* |
| `mdblist_rotten_tomatoes` | MDbList — Rotten Tomatoes (Critic) | — *(uses the `mdblist_collection_sync` key)* |
| `mdblist_rotten_tomatoes_audience` | MDbList — Rotten Tomatoes (Audience) | — *(uses the `mdblist_collection_sync` key)* |
| `fanart_artwork` | Fanart.tv Artwork | `api_key` |
| `fanart_music_artwork` | Fanart.tv Music Artwork | — |
| `mediux_artwork` | MediUX Artwork | `api_key` |
| `theaudiodb_artwork` | TheAudioDB Artwork | `api_key` |
| `musicbrainz_artwork` | MusicBrainz Artwork | — |
| `mal_artwork` | MyAnimeList Artwork | `client_id` |
| `mal_discovery` | MyAnimeList Discovery Engine | — |
| `listenbrainz_listening` | ListenBrainz (popularity, similar artists, scrobbling) | `read_token` *(optional: a ListenBrainz user token; adds the artist's top songs and albums, which covers files without MusicBrainz ids in their tags; blank uses a linked profile's token)* |
| `musicbrainz_metadata` | MusicBrainz Artist Info (genres, Wikipedia biographies) | — |
| `lastfm_listening` | Last.fm (optional; reads need Last.fm Pro) | `api_key`, `api_secret` |
| `genius_lyrics` | Genius Lyrics | `access_token` |
| `lrclib_lyrics` | LRClib Lyrics | — |
| `serpapi_theater` | SerpApi Google Showtimes | `api_key`, `default_location`, `max_theaters`, `auto_showtimes` |
| `radarr_calendar` | Radarr Calendar | — *(reads from the servers under Requests → Request Servers tagged "Use for Release Calendar")* |
| `radarr_requester` | Radarr | — *(uses Requests → Request Servers)* |
| `sonarr_calendar` | Sonarr Calendar | — *(reads from the servers under Requests → Request Servers tagged "Use for Release Calendar")* |
| `sonarr_requester` | Sonarr | — *(uses Requests → Request Servers)* |
| `chaptarr_calendar` | Chaptarr (e-books, audiobooks), release calendar | — *(reads from the servers under Requests → Request Servers tagged "Use for Release Calendar")* |
| `chaptarr_requester` | Chaptarr (e-books, audiobooks) | — *(uses Requests → Request Servers)* |
| `kapowarr_calendar` | Kapowarr (comics), release calendar | — *(reads from the servers under Requests → Request Servers tagged "Use for Release Calendar")* |
| `kapowarr_requester` | Kapowarr (comics) | — *(uses Requests → Request Servers)* |
| `lazylibrarian_calendar` | LazyLibrarian (e-books, audiobooks), release calendar | — *(reads from the servers under Requests → Request Servers tagged "Use for Release Calendar")* |
| `lazylibrarian_requester` | LazyLibrarian (e-books, audiobooks) | — *(uses Requests → Request Servers)* |
| `mylar_calendar` | Mylar3 (comics), release calendar | — *(reads from the servers under Requests → Request Servers tagged "Use for Release Calendar")* |
| `mylar_requester` | Mylar3 (comics) | — *(uses Requests → Request Servers)* |
| `trakt_collection_sync` | Trakt.tv Lists | `client_id` |
| `trakt_chronology` | Trakt.tv Community Lists | — |
| `mdblist_collection_sync` | MDbList.com | `api_key` |
| `mdblist_chronology` | MDbList.com Timelines | — |
| `imdb_collection_sync` | IMDb Public Lists | — |
| `imdb_chronology` | IMDB Community Lists | — |
| `itunes_podcast_discovery` | iTunes Podcast Discovery | — |
| `opensubtitles_search` | OpenSubtitles | `api_key`, `auth_mode`, `username`, `password`, `default_languages` |
| `theintrodb_markers` | TheIntroDB (skip markers) | `api_key`, `allow_sharing`, `min_confidence` |
| `openlibrary_books` | Open Library (books) | — |
| `audnexus_books` | Audnexus (audiobooks) | `region` *(Audible store, default `us`)* |
| `openlibrary_discovery` | Open Library (book rows on Discover) | — |
| `librivox_discovery` | LibriVox (audiobook rows on Discover) | — |
| `anilist_discovery` | AniList (manga rows on Discover) | — |
| `metron_comics` | Metron (comics) | `api_token` |
| `comicvine_comics` | Comic Vine (comics) | `api_key` *(free, non-commercial use only)* |
| `wiktionary_dictionary` | Wiktionary (dictionary) | `contact` *(filled in with Vora's GitHub page)* |
| `wikidata_series` | Wikidata (which book series follows another) | `contact` *(filled in with Vora's GitHub page)* |
| `audiobookshelf_history` | Audiobookshelf (reading history import) | `server_address` |
| `komga_history` | Komga (reading history import) | `server_address` |
| `kavita_history` | Kavita (reading history import) | `server_address` |
| `openai_recommendations` | AI Smart Recommendations (holds the AI connection for every AI feature) | `base_url`, `api_key`, `chat_model`, `collections_model`, `music_playlists_model`, `embedding_model`, `schedule_time`, `monthly_token_limit` |
| `local_imagesharp_overlays` | Vora Native Overlays | `enable_schedule`, `schedule_time` |
| `local_metadata` | Local Assets (NFO & Images) | — |
| `local_artwork` | Local Assets Artwork | — |
| `local_recommendations` | Vora Local Recommendations | — |
| `local_calendar` | Vora Local Calendar | — |
| `Vora_scanner` | Vora Standard Scanner | — |
| `polling_watcher` | Polling Watcher | — |
| `native_watcher` | Native OS Watcher | — |

**A note on the TVDB key.** TVDB v4 issues API keys **per project, not per
person** — register your own at
[thetvdb.com/api-information](https://thetvdb.com/api-information). Vora ships
no key of its own, so each install uses the one its owner registered, and
nobody shares a rate limit. There are two kinds:

- A **licensed** key authenticates on its own. Set `api_key` and leave
  `subscriber_pin` empty.
- A **user-supported** (free) key also needs the PIN of a TVDB subscriber,
  shown on your account's subscription page. Set both.

If TVDB rejects a key that looks correct, a missing PIN is the usual reason —
Test Connection on the plugin page says so explicitly.

### Full docker-compose example

A realistic environment block prefilling the common third-party
provider keys:

```yaml
    environment:
      ASPNETCORE_HTTP_PORTS: 8080
      ConnectionStrings__DefaultConnection: "Host=postgres;Port=5432;Database=vora;Username=vora;Password=change-me"
      Jwt__SecretKey: "REPLACE_WITH_A_LONG_RANDOM_STRING"

      # Storage
      StoragePaths__CustomArtwork: /app/data/custom_artwork
      StoragePaths__OriginalArtworkCache: /app/data/original_artwork_cache
      StoragePaths__EpgCache: /app/data/iptv/epg_cache
      StoragePaths__IptvDvr: /app/data/iptv/dvr
      StoragePaths__UserImages: /app/data/users
      StoragePaths__Plugins: /app/data/plugins
      StoragePaths__Subtitles: /app/data/subtitles
      StoragePaths__VideoThumbnails: /app/data/video-thumbnails
      StoragePaths__Logs: /app/data/logs
      StoragePaths__Backups: /app/data/backups
      StoragePaths__Templates: /app/data/templates
      StoragePaths__Themes: /app/data/themes
      StoragePaths__ConvertedBooks: /app/data/bookcache/converted
      StoragePaths__ComicPages: /app/data/bookcache/pages
      StoragePaths__ReadAlong: /app/data/readalong
      StoragePaths__Models: /app/data/models
      StoragePaths__OfflineCopies: /app/data/offlinecopies
      StoragePaths__DataProtection: /app/data/dp-keys

      # Metadata + artwork
      Vora__PluginSettings__tmdb_metadata__api_key: "YOUR_TMDB_API_KEY"
      Vora__PluginSettings__tvdb_metadata__api_key: "YOUR_TVDB_API_KEY"
      # Only for a user-supported (free) TVDB key; a licensed key needs no PIN.
      # Vora__PluginSettings__tvdb_metadata__subscriber_pin: "YOUR_TVDB_SUBSCRIBER_PIN"
      Vora__PluginSettings__omdb_imdb__api_key: "YOUR_OMDB_API_KEY"
      Vora__PluginSettings__fanart_artwork__api_key: "YOUR_FANART_KEY"
      Vora__PluginSettings__mediux_artwork__api_key: "YOUR_MEDIUX_KEY"
      Vora__PluginSettings__theaudiodb_artwork__api_key: "YOUR_AUDIODB_KEY"
      Vora__PluginSettings__mal_artwork__client_id: "YOUR_MAL_CLIENT_ID"

      # Comic details. Books and audiobooks need no key.
      Vora__PluginSettings__metron_comics__api_token: "YOUR_METRON_TOKEN"
      Vora__PluginSettings__comicvine_comics__api_key: "YOUR_COMIC_VINE_KEY"

      # Discovery tuning
      Vora__PluginSettings__tmdb_discovery__discovery_region: "US"
      Vora__PluginSettings__tmdb_discovery__discovery_language: "en-US"

      # Music info. ListenBrainz and MusicBrainz need no key, and songs and albums
      # with MusicBrainz ids in their tags get popularity without one. A ListenBrainz
      # user token adds the rest by name (blank uses a linked profile's).
      # Last.fm is optional: a free key only scrobbles, the rest needs Last.fm Pro.
      Vora__PluginSettings__listenbrainz_listening__read_token: "YOUR_LISTENBRAINZ_TOKEN"
      Vora__PluginSettings__lastfm_listening__api_key: "YOUR_LASTFM_KEY"
      Vora__PluginSettings__lastfm_listening__api_secret: "YOUR_LASTFM_SECRET"
      Vora__PluginSettings__genius_lyrics__access_token: "YOUR_GENIUS_TOKEN"

      # Subtitle search (Find Subtitles). auth_mode is "apikey" (default) or
      # "account"; username/password are only read in account mode, and a blank
      # pair falls back to the anonymous quota with a warning rather than failing.
      Vora__PluginSettings__opensubtitles_search__api_key: "YOUR_OPENSUBTITLES_KEY"
      Vora__PluginSettings__opensubtitles_search__auth_mode: "account"
      Vora__PluginSettings__opensubtitles_search__username: "YOUR_OPENSUBTITLES_USERNAME"
      Vora__PluginSettings__opensubtitles_search__password: "YOUR_OPENSUBTITLES_PASSWORD"
      Vora__PluginSettings__opensubtitles_search__default_languages: "en,es"

      # Movie showtimes
      Vora__PluginSettings__serpapi_theater__api_key: "YOUR_SERPAPI_KEY"
      Vora__PluginSettings__serpapi_theater__default_location: "90210"
      Vora__PluginSettings__serpapi_theater__max_theaters: "10"
      Vora__PluginSettings__serpapi_theater__auto_showtimes: "true"

      # Trakt / MDbList list sync
      Vora__PluginSettings__trakt_collection_sync__client_id: "YOUR_TRAKT_CLIENT_ID"
      Vora__PluginSettings__mdblist_collection_sync__api_key: "YOUR_MDBLIST_KEY"

      # AI features (opt-in). OpenAI needs only the key; the rest are its defaults.
      Vora__PluginSettings__openai_recommendations__is_enabled: "true"
      Vora__PluginSettings__openai_recommendations__api_key: "YOUR_OPENAI_KEY"
      Vora__PluginSettings__openai_recommendations__chat_model: "gpt-4o-mini"
      Vora__PluginSettings__openai_recommendations__schedule_time: "02:00"
      # A model you run yourself instead (Ollama shown): no key, and name the models.
      # Vora__PluginSettings__openai_recommendations__base_url: "http://host.docker.internal:11434/v1"
      # Vora__PluginSettings__openai_recommendations__chat_model: "llama3.1"
      # Vora__PluginSettings__openai_recommendations__embedding_model: "nomic-embed-text"

      # Local poster overlays
      Vora__PluginSettings__local_imagesharp_overlays__enable_schedule: "true"
      Vora__PluginSettings__local_imagesharp_overlays__schedule_time: "03:00"
```

Only set the keys you actually use — the seeder simply does nothing
for plugins you don't reference. If you later add a new key to your
compose file and rebuild, it will be picked up on the next start
*provided* the database row is still empty for that key. If you've
already saved a value through the admin UI, you can clear it in the
UI to let the env var take effect on the next start, or just continue
to manage it through the UI from then on.

## API keys and outgoing webhooks

Scripts, dashboards and home automation can talk to Vora through a small,
stable API under `/api/v1`: what is playing, watch history (with TMDB, TVDB
and IMDb ids), libraries and their titles a page at a time, a show's seasons
and episodes, title lookups and search, the key's own profile's watched state
and Continue Watching (and marking titles watched), starting a library scan,
stopping a stream, and making requests that follow the chosen profile's
approval rules. Make a key in **Admin → Webhooks & API Keys → API Keys**,
choose what it may do and the profile it acts as, and send it in the
`X-Api-Key` header. A key is never an admin; a key can be paused or replaced
from the same tab. The **API Documentation** tab beside it lists every call a
key can make, with the permission it needs, what to send, what comes back and
an example to copy; it works without internet access. The OpenAPI description
of the API can be downloaded there for tools such as Postman.
Behind a reverse proxy, a key's allowed networks are checked against the
proxy's address unless the proxy is named in `ForwardedHeaders__KnownProxies__0`
(or `ForwardedHeaders__KnownNetworks__0`).

**Outgoing Webhooks** on the next tab post signed JSON (or a Discord
message) when playback starts, pauses or stops, a title is watched or added, a request
is made, approved or arrives, a recording finishes, an update is out or a
sign-in fails. See [`docs/public-api.md`](docs/public-api.md) for the routes,
the scopes, the events and how to check a signature.

## Poster overlays

Vora can add badges to your posters and episode thumbnails: resolution
(4K, HDR, Dolby Vision…), audio codec, content rating, edition
(Director's Cut, Extended…), a post-credits "stinger" tag, a
"Multi-Audio" tag, and a cluster of ratings. A movie or episode gets the
tag when its audio is in two or more languages; commentary tracks don't
count. A season gets it when every episode whose audio languages are
known has two or more (episodes not analyzed yet, with untagged audio, or
missing are left out), and a show when any of its seasons, Specials
aside, has it. Design the layout in **Admin → Poster Overlays**, with a
template each for movie, TV show and season posters (2:3) and episode
thumbnails (16:9).
Vora applies it after a library is scanned and analysed, and can also
run on a schedule through the **Vora Native Overlays** plugin
(`local_imagesharp_overlays`: `enable_schedule`, `schedule_time`).
Deleting a template puts the posters back as they were. See
[`docs/artwork-image-cache.md`](docs/artwork-image-cache.md) for how it
works.

### Thanks to the Kometa team

The overlay badge images Vora uses come from the
[Kometa](https://kometa.wiki/) project and are used with the Kometa
team's permission. A big thank you to the whole
[Kometa team](https://github.com/Kometa-Team) for their work and for
letting Vora use it, and a special thanks to **Sohjiro** and
**Bullmoose**.

Learn more about Kometa at <https://kometa.wiki/>.

## Versions and releases

Vora follows [semantic versioning](https://semver.org). Released images are
published to GHCR as
`ghcr.io/axufuris/vora-media-server:<version>`.

- **Stable releases** — `1.2.3`, plus the rolling `1.2`, `1` and `latest` tags.
- **Pre-releases** — `1.1.0-beta.1` and friends. A GitHub release marked as a
  pre-release never moves `latest` or the rolling tags, so `latest` always
  points at the newest stable build. Pin the exact tag to run a beta.
- **Architectures** — release tags hold an `amd64` (x86-64) and an `arm64` image
  (Raspberry Pi 4/5, Rockchip boards, Apple-silicon Macs running Docker), and
  Docker pulls the one for the machine. On arm64 Vora uses a Rockchip board's
  video processor when it can, otherwise the CPU; the NVIDIA, Intel and AMD
  paths in *Optional: GPU transcoding* are x86 hardware. Direct play needs no transcoding, so it is the same everywhere. The
  transcode worker image is published for both too.
- **QA builds** — every push to `main` publishes `:qa` and `:qa-<short-sha>`,
  for both architectures.
  Not for production.

The transcode worker, `ghcr.io/axufuris/vora-transcode-worker`, is built
from the same commit and published with exactly the same tags, so a
worker on the server's tag always matches it.

From 1.0, breaking changes (schema, endpoints, plugin contracts) only land in a
major release; minor releases add features and patch releases fix bugs. Read
the release notes before upgrading.

The running server reports its own build at `GET /api/system/version`, and the
admin sidebar shows it at the bottom. Include that version in any bug report.

### Cutting a release (maintainers)

1. Tag the commit: `git tag v1.0.0 && git push origin v1.0.0`.
2. Publish a GitHub release for that tag, ticking **Set as a pre-release** for
   anything that isn't stable.
3. `deploy-prod.yml` then runs the test suite, builds the image with the tag
   baked in as its version, and pushes it to GHCR.
4. `windows-installer.yml` builds the Windows server and worker installers
   for the same tag, signs their update manifests with the
   `windows-release` environment's key, and attaches them to the release
   with `SHA256SUMS-windows.txt`. Windows servers are offered the update
   only once these are attached, and never for a pre-release. If it fails,
   run it again with `gh workflow run windows-installer.yml --ref vX.Y.Z`.

The version comes from the tag, not from a file in the tree: the workflow
passes it to the build, and `Directory.Build.props` only supplies the fallback
used by local builds.

Building in Release needs a Six Labors licence for ImageSharp. The workflows
read it from the `SIXLABORS_LICENSE_KEY` secret; locally, put `sixlabors.lic`
at the repo root (it is gitignored). See
[`docs/architecture.md`](docs/architecture.md#six-labors-licence).

## Documentation

Project documentation lives under [`docs/`](docs/). Highlights:

- [`docs/architecture.md`](docs/architecture.md) — solution layout and
  dependency rules
- [`docs/backend-conventions.md`](docs/backend-conventions.md) — API
  structure and C# conventions
- [`docs/frontend-conventions.md`](docs/frontend-conventions.md) — React
  app structure and conventions
- [`docs/database.md`](docs/database.md) — schema, migrations, vector
  extension
- [`docs/public-api.md`](docs/public-api.md) — API keys, the `/api/v1`
  routes and outgoing webhooks
- [`docs/setup-guide.md`](docs/setup-guide.md) — the first-run Setup
  Guide for server admins
- [`docs/scanning-and-tasks.md`](docs/scanning-and-tasks.md) — media
  ingest, background tasks, parallel per-unit scan+enrich, exclude
  filters, and Media Trash
- [`docs/task-resume.md`](docs/task-resume.md) — how queued and
  interrupted tasks resume after a restart
- [`docs/backups.md`](docs/backups.md) — scheduled backups and atomic
  restore
- [`docs/artwork-image-cache.md`](docs/artwork-image-cache.md) — resized
  artwork cache and poster overlay badges
- [`docs/auth-and-devices.md`](docs/auth-and-devices.md) — auth flow and
  device tracking
- [`docs/streaming.md`](docs/streaming.md) — playback decision and HLS
  session output
- [`docs/hardware-acceleration.md`](docs/hardware-acceleration.md) —
  NVIDIA, Intel and AMD transcoding and the GPU tests
- [`docs/distributed-transcoding.md`](docs/distributed-transcoding.md) —
  transcode workers: how jobs reach them, failover, and Kubernetes
- [`docs/subtitles.md`](docs/subtitles.md) — how subtitles reach the
  player, the extraction cache, and the Find Subtitles provider plugin
- [`docs/iptv-and-dvr.md`](docs/iptv-and-dvr.md) — IPTV, EPG, and DVR
  architecture
- [`docs/music-and-audio.md`](docs/music-and-audio.md) — music subsystem
- [`docs/music-data-sources.md`](docs/music-data-sources.md) — ListenBrainz,
  MusicBrainz and the optional Last.fm
- [`docs/ai-playlists.md`](docs/ai-playlists.md) — AI music playlists
  built from the library's own songs, and what they cost
- [`docs/audiobooks.md`](docs/audiobooks.md),
  [`docs/ebooks.md`](docs/ebooks.md) and
  [`docs/comics.md`](docs/comics.md) — the book libraries: what a scan
  reads, how files become titles, reading and listening
- [`docs/book-and-comic-metadata.md`](docs/book-and-comic-metadata.md) —
  Open Library, Audnexus, Metron and Comic Vine
- [`docs/joining-books.md`](docs/joining-books.md) — how Vora joins authors written in different ways, ebooks and audiobooks with different titles, and split series: work ids, then folder and title, and what stays as an admin left it.
- [`docs/reading-collections.md`](docs/reading-collections.md) — books
  and comics in collections, beside films and shows
- [`docs/book-requests.md`](docs/book-requests.md) — requests to
  Chaptarr, LazyLibrarian, Kapowarr and Mylar3
- [`docs/read-along.md`](docs/read-along.md) and
  [`docs/voices.md`](docs/voices.md) — matching an audiobook to its
  e-book, and Vora's own voices
- [`docs/reader-apps.md`](docs/reader-apps.md) — OPDS and KOReader sync
- [`docs/reading-import.md`](docs/reading-import.md) — reading history
  from other services
- [`docs/playlists.md`](docs/playlists.md) — manual and smart playlists
- [`docs/smart-lists.md`](docs/smart-lists.md) — home-screen rows and
  their sources (library rules, favourite channels and stations, podcasts,
  albums, recordings)
- [`docs/collections.md`](docs/collections.md) — collection content
  sync, the AI List (franchise/universe) provider, and AI chronological
  ordering
- [`docs/design/`](docs/design/) — client templates, scheduling, and
  design language, including the shared client primitives (`MediaCard`,
  `MediaRow`, `MediaGrid`, `DetailHero`) and the media metric tokens
- [`docs/clients/`](docs/clients/) — cross-platform contracts for the
  native clients: design tokens, primitive specs, and OpenAPI codegen

## License

Vora is released under the **GNU Affero General Public License v3.0**.
See [`LICENSE`](LICENSE) for the full text.

AGPL-3.0 means you are free to use, study, modify, and distribute Vora,
including in commercial settings — but if you run a modified version
that interacts with users over a network, you must make the modified
source code available to those users under the same license.

## Trademark

"Vora" and the Vora logo are trademarks of **Andreas (Andy) Xufuris**.

The AGPL-3.0 license grants you broad rights to use, modify, and
redistribute the Vora source code, but it does **not** grant any right
to use the Vora name, logo, or other brand assets. If you fork this
project or build a derivative work, you must use a different name and
visual identity. You may state factually that your project is "based on
Vora" or "a fork of Vora," but you may not present your fork as Vora
itself or use the Vora marks in a way that suggests endorsement.

Use of the Vora name and marks in any commercial context — including
hosted services, distributions, or merchandise — requires prior written
permission.

See [`TRADEMARK.md`](TRADEMARK.md) for the full trademark policy.
