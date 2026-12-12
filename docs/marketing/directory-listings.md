# Where Vora is listed

The search engines and directories Vora has been submitted to, how each was done, and the follow-ups that are waiting on a date or a condition. Update the tables when a listing changes. The site side of search (titles, the alternative pages, structured data, `llms.txt`, IndexNow) lives in the `vora-site` repo.

## Key facts (used by every listing)

| | |
|---|---|
| Name | Vora (Vora Media Server) |
| Site | https://getvora.net |
| Code | https://github.com/axufuris/VoraMediaServer |
| License | AGPL-3.0 |
| Author / country | Andreas Xufuris, United States |
| First tagged release | v1.0.0, **2026-10-08** UTC (tagged the evening of 2026-10-07, US Central). The age rules below count from this |
| Repo created | 2026-09-27 |
| Icon | https://getvora.net/vora-icon-512.png |
| Screenshots | `https://getvora.net/screenshots/<group>/<name>.webp`, for example https://getvora.net/screenshots/admin/dashboard.webp (groups: `admin`, `appletv`, `ipad`, …) |
| App Store | https://apps.apple.com/app/id6836645744 (one listing for iPhone, iPad and Apple TV) |
| Roku | https://channelstore.roku.com/details/243de173df931cd17978bf333f6bfacf:448780000c7862706faff8975d8f24db/vora |
| Community | https://www.reddit.com/r/VoraMediaServer, Discord https://discord.gg/X8UsBptTGB |
| Sitemap | https://getvora.net/sitemap-index.xml |

Copy may call the server free; never call the client apps free (they may be paid later).

## Done (2026-12-12)

| Where | Status | Notes |
|---|---|---|
| Google Search Console | Done | Domain property for getvora.net, verified by DNS; sitemap submitted |
| Bing Webmaster Tools | Done | Imported from Search Console, which brings the sitemap. Bing's index also feeds Yahoo and DuckDuckGo |
| IndexNow | Done | Every page submitted (HTTP 202). The key file is `94cfbe545fc09be66acbd02b47bbcba0.txt` at the site root; resubmit new pages |
| r/selfhosted | Posted | In the weekly New Project Megathread, which is where projects under 3 months old must go |
| AlternativeTo | Submitted, in the free review queue | Account axufuris. Plex, Jellyfin and Emby added as alternatives. The free queue can take a long time (the paid $25 / $35 review was offered and skipped) |
| selfh.st | Submitted | Through the selfh.st/submit "My Project" form |
| OpenAlternative | Refused at submit | The form refuses repos under 50 stars (17 stars on 2026-12-12). Resubmit later, see below |
| Unraid Community Applications | Listed | https://ca.unraid.net/apps/vora-0x4x4ng184lu9k (template first seen 2026-10-08) |

## Follow-ups (do these later)

| When | What | Why it's waiting |
|---|---|---|
| Once AlternativeTo approves the page | Check the listing looks right and that the Plex, Jellyfin and Emby alternatives stuck | Still in the review queue |
| On or after **2027-01-08** | A standalone r/selfhosted post is allowed (the project is 3+ months old). Disclose AI use as the sub's AI rules require | Under 3 months, new projects may only post in the megathread |
| On or after **2027-02-08** | **awesome-selfhosted**: add `software/vora.yml` to awesome-selfhosted/awesome-selfhosted-data by PR, following `CONTRIBUTING.md` and the template in `.github/ISSUE_TEMPLATE/addition.md`. See the rules below | The first release must be more than 4 months old |
| When the repo has **50+ stars** | **OpenAlternative** (openalternative.co/submit): name Vora, site getvora.net, the repo URL, proprietary alternative Plex. The free queue publishes about one listing per weekday; paid packages skip the queue | The form refused 17 stars on 2026-12-12. A stricter rule (250+ stars while the repo is under 6 months old, i.e. before 2027-03-27) was noted but is not on OpenAlternative's public pages: check the form |
| Ongoing | Land a commit at least every 3 months | OpenAlternative and awesome-selfhosted drop unmaintained projects |

### awesome-selfhosted rules

**Andy writes and submits this entry by hand.** The list bans machine- or LLM-generated contributions and bans whoever submits one, and its `CONTRIBUTING.md` tells AI agents not to open issues or PRs, write the text, or tick the "done by a human" box. So no Claude session drafts the YAML or the PR text. What the entry has to meet (checked 2026-12-12):

- `description` under 250 characters, sentence case, no redundant words like "free", "open-source" or "self-hosted", ending with `(alternative to Plex, Jellyfin, Emby)`.
- `licenses`: `AGPL-3.0`. `platforms`: `C#` and `Docker`. `tags`: `Media Streaming - Multimedia Streaming`.
- Optional fields: `related_software_url` (the apps page) and `icon_url`. The list prefers https://dashboardicons.com/ for icons.
- File name in kebab-case. The PR template asks for working install instructions and an actively maintained project.

## Other places worth considering later

- Hacker News "Show HN", LibHunt, Product Hunt.
- r/PleX and r/jellyfin threads about switching servers. Read each sub's self-promotion rules first.
