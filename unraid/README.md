# Unraid Community Applications templates

These templates let Unraid users install Vora from **Apps** (Community Applications).

- `../ca_profile.xml` — repo profile (description, support, icon) read by Community Applications. Kept at the repo root.
- `vora.xml` — the Vora media server container.
- `vora-transcode-worker.xml` — the optional transcode worker (Vora-Transcode-Worker), for another machine with a GPU.

## Requirements for users
Vora needs a PostgreSQL database with the `pgvector` extension. From **Apps**, install the
existing **pgvector** application, name its container `vora-postgres`, and set a database,
user, and password for Vora. Put the pgvector container and Vora on the same user-defined
Docker network (create one under **Settings → Docker → Add network**, e.g. `vora`) so Vora
can reach Postgres by container name. If you name the pgvector container something other than
`vora-postgres`, update the **Database Connection** host in the Vora template to match.

## Transcode workers (optional)
Other machines with a GPU can take Vora's playback transcodes by running the
`ghcr.io/axufuris/vora-transcode-worker` image; on Unraid, install **Vora-Transcode-Worker** from **Apps**. On the Vora container, open **Show more settings**
and set **Transcode Workers: Enabled** and **Dispatch** to `true` and **Join Token** to a long random
string. Each worker needs the server's address (`Vora__ServerUrl`) and the same token
(`Vora__JoinToken`), and must use the same image tag as the server. The worker template asks for both,
maps the libraries at the server's container paths (`/media/movies`, `/media/shows`, `/media/music`, read-only),
and takes an Intel/AMD GPU as `/dev/dri` or NVIDIA through `--runtime=nvidia` in **Extra Parameters**.
The [README](../README.md#optional-transcode-workers) has the `docker run` and compose versions for any other machine.

## Submitting to Community Applications
1. Ensure a `:latest` image tag exists (cut a production GitHub release).
2. Push these files to the public repo.
3. Submit the repo URL at https://ca.unraid.net/submit/new (sign in → add repo → review → submit).

Support questions go to [Q&A in Discussions](https://github.com/axufuris/VoraMediaServer/discussions/categories/q-a); bugs to [Issues](https://github.com/axufuris/VoraMediaServer/issues/new/choose).
