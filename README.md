<div align="center">

# Jellyseerr Requester

**Search Jellyseerr from inside Jellyfin, and request what's missing from any app, on any screen.**

![Jellyfin 12.x](https://img.shields.io/badge/Jellyfin-12.x-00a4dc?style=flat-square&logo=jellyfin&logoColor=white)
![Version 1.7.2](https://img.shields.io/badge/version-1.7.2-4f46e5?style=flat-square)
![Works with Jellyseerr, Overseerr and Seerr](https://img.shields.io/badge/works%20with-Jellyseerr%20%C2%B7%20Overseerr%20%C2%B7%20Seerr-4f46e5?style=flat-square)

[What users get](#what-users-get) ·
[Install](#install) ·
[Configure](#configure) ·
[Client support](#client-support) ·
[Troubleshooting](#troubleshooting) ·
[How it works](#how-it-works)

</div>

---

Your users search in Jellyfin. If a movie or show isn't in your library yet, it still shows up in the results,
straight from [Jellyseerr](https://github.com/Fallenbagel/jellyseerr). One tap on the heart and the request is
on its way. There's no second app to open and no new button to learn, and it works the same on the web,
Apple TV, Android TV, iOS and Android.

> [!IMPORTANT]
> **The [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) plugin is needed**
> for everything this plugin adds to Jellyfin web: the Request button and dialog, live download progress, and the
> Downloads, seasonal, Recommended, Trending and Popular rows. [Install it first](#install). Search, status badges,
> More Like This and requesting with the heart work without it, in every app.

<p align="center">
  <img src="docs/home.jpg" width="860" alt="Jellyfin web's home page: a Downloads row with posters marked Not available yet, Importing, Downloading with the percentage and time left, and Queued, then a Recommended for you row where each title says why it's there.">
  <br>
  <sub>Downloads, with live progress, and recommendations on the Jellyfin home page.</sub>
</p>

<p align="center">
  <img src="docs/request-dialog-tv.png" width="560" alt="The Request dialog in Jellyfin web: a show with its seasons, two already available or downloading, two selected, and a 'Request all 2 seasons' button.">
  <br>
  <sub>The optional Request dialog in Jellyfin web. In other apps, users request with the heart button.</sub>
</p>

## What users get

### 1. Missing titles in search
Library results come first. Matching Jellyseerr titles that aren't in the library yet follow in the usual
**Movies** and **Shows** rows. Their detail pages have the poster, backdrop, year, rating, genres and runtime,
and the overview starts with *"Not in your library, available to request"*.

Search finds a title even when it isn't typed the way TMDB has it:

| Typed | Found |
|---|---|
| A typo: `inceptoin`, `harry poter` | *Inception*, *Harry Potter* |
| The year after the title: `dune 2021`, `Dune (2021)` | The 2021 *Dune*, not the 1984 one |
| Without accents or punctuation: `amelie`, `spiderman` | *Amélie*, *Spider-Man* |
| Another language's title: `Le Voyage de Chihiro` | *Spirited Away*, from the library, even when Jellyfin knows it only by its English name |

Other spellings are only tried when nothing looks like what was typed, so most searches still make a single call
to Jellyseerr.

### 2. Request with the heart
Every Jellyfin app already has a favorite button, Swiftfin on Apple TV included, so that's the request button.

| Heart on a | Requests |
|---|---|
| **Movie** | The movie |
| **Show** | Every season that isn't already available or requested |
| **Season** | Just that season (open the show, then the season) |

The heart stays filled once the request is in.

### 3. Status on the poster
Posters carry a badge that updates as Jellyseerr does its job:

| Badge | Meaning |
|---|---|
| **Request** | Not requested yet |
| **Requested** | Waiting for approval |
| **Searching** | Approved; Radarr or Sonarr is looking for a release |
| **Not released** | Approved, but not out yet |
| **Queued**, **Paused** | Waiting or paused in the download client |
| **Downloading 45%** | On its way, with a progress bar (in steps of 5%) |
| **Importing** | Downloaded, being added to the library (until it shows up in Jellyfin) |
| **Not available yet** | Taking longer than expected; the details say why (see below) |
| **Request more** | Some seasons are missing |
| **Available** | Ready to watch (shown per season) |

### 4. Downloads
Requested titles show how their download is going: progress and time left from Radarr or Sonarr, or *Queued*,
*Paused*, *Importing*, *Waiting for the release*. A title is marked **Not available yet** instead when its download
looks stuck:

- Radarr or Sonarr report a problem with it (failed, warning such as a torrent without peers, download client unavailable),
- it hasn't progressed, or its ETA has passed, for longer than the delay in the settings (24 h by default),
- or the request was approved that long ago and nothing is in the download queue (no release found, or never sent
  to Radarr/Sonarr). Titles that aren't released yet say **Not released** instead.

The reason is on the title's page and in the dialog, for example *No progress for 3 days, still at 45%*.

**Removing a download.** Jellyfin administrators, and users with *Manage Requests* in Jellyseerr, can remove a
download so it stops and can be requested again:

| Title | What Remove does |
|---|---|
| Movie, or show with nothing available yet | Removed from Radarr/Sonarr (with any partial files) and cleared in Jellyseerr |
| Show with some seasons already available | Its open requests are cancelled; the available seasons and their files are kept |

In Jellyfin web, the Request button turns into the progress, or **Not available yet**, and opens the dialog with the
progress and a **Remove download** button (click twice to confirm). In other apps, removing a title that's *not available yet* from
your favorites (♥) removes it. A **Downloads** row on the web home page lists every download, stuck ones first.

<p align="center">
  <img src="docs/download-dialog.jpg" width="520" alt="The dialog of a title being downloaded: a progress bar, the percentage, size and time left, and a Remove download button.">
</p>

Jellyfin web shows progress live: percentage, size and time left update every 5 seconds (configurable) without
reloading. In other apps, it's up to date each time a page is opened or refreshed.

> [!NOTE]
> Jellyseerr can't touch the download client itself: after a removal, Radarr/Sonarr may leave the torrent or
> NZB in the client's queue. Delete it there if it's still listed.

### 5. Trending and popular on the home page
Jellyfin web's home page gets three more rows, below Jellyfin's own sections: **Trending**, **Popular Movies** and
**Popular TV Shows**, the same lists as Jellyseerr's *Discover* page. Titles that aren't in the library carry
their status badge and open their request page. Titles already in the library get a check mark and open the
library item, or can be left out. Each row links to the full list in Jellyseerr.

### 6. Seasonal rows
At the right time of year, Jellyfin web's home page gets a row for the season, above *Recommended for you*:

| Row | When |
|---|---|
| Movies and shows for Valentine's Day | February 1 to 14 |
| Easter movies and shows | The two weeks before Easter, to Easter Monday |
| Spring movies and shows | March 20 to June 20 |
| Summer movies and shows | June 21 to September 22 |
| Halloween movies and shows | October |
| Christmas movies and shows | December |
| New Year's Eve movies and shows | December 26 to January 1 |

They hold the most popular movies and shows with the matching TMDB keyword (*christmas*, *halloween*…), moved up
when they match the genres the user watches and likes. Titles in the library get a check mark and open the library
item; at least half of the row is kept for titles to request. When a holiday falls in a season (Easter in spring),
both rows are shown and a title is only in one of them, the holiday's. Dates follow the Jellyfin server's clock. A row with
fewer than 6 titles isn't shown.

### 7. Recommended for you
Jellyfin web's home page also gets a **Recommended for you** row for each user, based on what they watched and liked
(favorites) in Jellyfin. Each title says why it's there: *Because you watched The Matrix*. Titles they've already seen,
started or liked are left out; unseen ones from the library are included with a check mark, unless turned off.
At least half of the row is kept for titles that aren't in the library, which open their request page. When there aren't
enough recommendations, as for a new user, the row is completed with popular titles (*Popular right now*).

Recommendations are recalculated in the background after each movie or episode seen, and when a title is liked.
You can make that every few titles, and count whole seasons or shows instead of episodes.
To recalculate a user's recommendations right away, press ↻ next to their name in the *Users* section of the
settings page: it says how many came out, or why it couldn't.

### 8. More Like This
On a movie or show page, **More Like This** mixes in related titles that aren't in the library, with their status badge.
They're ordered by how close they are and by what the user watched and liked; titles already seen are left out.
It works in every app that shows the section, and on the pages of titles that aren't in the library too.

<p align="center">
  <img src="docs/more-like-this.jpg" width="860" alt="The More Like This row of a movie: one title from the library, and five others with their status: Request, Downloading, Requested and Queued.">
</p>

### 9. A Jellyseerr library in the other apps
Swiftfin, Android TV and the other native apps can't show the home page rows of Jellyfin web. They get a
**Jellyseerr** library instead, next to the others:

- **Their home page** gets a *Latest Jellyseerr* row (*Jellyseerr récents* in French) with the titles of every row,
  Downloads and the seasonal row first.
- **The library** lists them all. Browsed by folder, it has one folder per row: *Downloads*, *Recommended for you*,
  *Trending*, *Popular Movies* and *Popular TV Shows*, as each one is turned on in the settings.
- **Seasonal lists** are libraries of their own while they're on: *Christmas movies and shows* in December (*Films et
  séries de Noël*), *Halloween movies and shows* in October, and so on (see [Seasonal rows](#6-seasonal-rows)). Each one
  gets its own row on the apps' home page, above *Latest Jellyseerr*, and disappears when its season is over.
- **Order**: the rows' order, best first, unless you pick a sort other than by name (year, rating, random).
- **Titles already in the library** are the library items themselves, so they play.

Jellyfin web and the apps built on it (desktop app, Android app) don't list it: they have the rows. It can be turned off
with *Add a Jellyseerr library to the other apps*.

### 10. In English and in French
Everything the plugin shows is in French for people who use Jellyfin in French: web, posters, title pages, messages and
the settings page. In Jellyfin web it follows the display language; in other apps, the language the app asks for, or the
server's (*Dashboard → General*) when it doesn't say. Other languages get English. Titles, descriptions, genres and
posters of Jellyseerr titles come from TMDB in the user's language, whatever it is (German, Spanish…), when TMDB has
them; otherwise TMDB gives them in English.

<p align="center">
  <img src="docs/home-fr.jpg" width="860" alt="The same home page in French: Téléchargements, Pas encore disponible, Importation, Recommandé pour vous, Parce que vous avez aimé Sintel.">
</p>

### In Jellyfin web
A **Request** button replaces Play on these titles. It opens a dialog where missing seasons are already selected
(or just the season you're looking at), with an optional **Standard / 4K** choice. Play and Shuffle are
hidden, since there's nothing to play yet.

> [!NOTE]
> Requests are made **as the user's own Jellyseerr account**. Permissions, quotas, auto-approval and
> notifications all work as usual, and the API key never leaves the Jellyfin server.

## Install

1. **Check your Jellyfin version** in *Dashboard → General*, or at `http://<server>:8096/System/Info/Public`. The plugin
   needs Jellyfin 12.x.
2. **Install the File Transformation plugin**, needed for the features in Jellyfin web. Under
   *Dashboard → Plugins → Repositories*, add `https://www.iamparadox.dev/jellyfin/plugins/manifest.json`, then install
   **File Transformation** from the catalog.
3. **Get the zip** `jellyseerr-requester_1.7.2.0_jf12.zip` from the
   [releases](https://github.com/darkweak/jellyfin-jellyseerr-plugin/releases) or `dist/`, or [build it](#build).

4. **Stop Jellyfin.** Extract `Jellyfin.Plugin.JellyseerrRequester.dll` into
   `<jellyfin config>/plugins/JellyseerrRequester/`, replacing any older copy. In Docker that's usually
   `/config/plugins/JellyseerrRequester/`.
5. **Start Jellyfin.** *Dashboard → Plugins* should list **Jellyseerr Requester** and **File Transformation** as *Active*.

> [!WARNING]
> Only replace the DLL while Jellyfin is stopped. Overwriting it on a running server can make that run fail when
> it shuts down.

<details>
<summary><b>Or host your own plugin repository</b></summary>
<br>

```sh
REPO_URL=https://your.host/jellyfin-plugins ./build.sh
```

Upload `dist/` (the zips and `manifest.json`) to that URL. Then add
`https://your.host/jellyfin-plugins/manifest.json` under *Dashboard → Plugins → Repositories* and install from
the catalog. Updates then arrive like any other plugin's.

</details>

## Configure

Open *Dashboard → Plugins → **Jellyseerr Requester***. The page tests the saved connection as soon as it opens.
Use **Test connection** again after changing the URL or key.

**Connection**

| Setting | What to enter |
|---|---|
| Jellyseerr or Seerr URL | The address the **Jellyfin server** uses to reach Jellyseerr, e.g. `http://jellyseerr:5055` |
| API key | In Jellyseerr: *Settings → General → API Key* |
| Public Jellyseerr or Seerr URL | Optional. The address browsers use for "Open in Jellyseerr" links |

> [!TIP]
> **Seerr** (the merged successor of Jellyseerr and Overseerr, v3 and later) works the same way: point the plugin at it
> and use its API key. Its API is the same for everything this plugin does. **Test connection** says which one it
> found, and links in Jellyfin web name it.

**Search results**

| Setting | Default |
|---|---|
| Add Jellyseerr titles to Jellyfin search | On. The main feature; the options below only apply while it's on |
| Titles per search | 20 movies and 20 shows (up to 100; more Jellyseerr result pages are read for higher numbers) |
| Leave out titles that are already fully available | On |
| Show the status on posters | On |
| Explain how to request at the top of the overview | On |

**Movie and show pages**

| Setting | Default |
|---|---|
| Add Jellyseerr titles to More Like This | On |

**Requests and Jellyfin web**

| Setting | Default |
|---|---|
| Let users without a Jellyseerr account request | Off. When on, unlinked users request as the API key owner |
| Offer 4K requests | Off. Adds the Standard / 4K choice; needs a 4K server in Jellyseerr |
| Request button with season picker | On. Web only; restart Jellyfin after changing it |
| Trending and Popular rows on the home page | On. Web only; restart Jellyfin after turning it on or off |
| Seasonal rows on the home page | On. Christmas, Halloween, Valentine's Day, Easter, New Year's Eve, spring and summer, each in its season |
| Jellyseerr library in the other apps | On. Swiftfin, Android TV… list a *Jellyseerr* library with a folder per row, and its titles on their home page; each seasonal list is a library of its own while it's on |
| Titles per row | 20. Trending, Popular and seasonal rows |
| Leave out titles that are already in the library | Off. When off, they show with a check mark and open the library item |
| Downloads row on the home page | On. Web only; restart Jellyfin after turning it on or off. Users see their own requests unless they can view all requests in Jellyseerr |

**Recommendations**

| Setting | Default |
|---|---|
| Recommended for you row on the home page | On. Web only; restart Jellyfin after turning it on or off if no other web feature is on |
| Recalculate after this many titles seen | 1 (after each one). Liking a title always recalculates |
| For TV, count as one title seen | Each episode. Or each finished season, or each finished show |
| Titles in the row | 20 |
| Only recommend titles that aren't in the library | Off |

**Downloads**

| Setting | Default |
|---|---|
| Show a download as not available yet after (hours) | 24 |
| Refresh download progress every (seconds) | 5 (2 to 60). Only while someone is looking at a download |

**Users**

| Setting | Default |
|---|---|
| Users the plugin is on for | Everyone. Untick a user to turn the plugin off for them: no Jellyseerr titles in their search, no home page rows, no Request button, and the plugin's API refuses their requests. Takes effect immediately, in every app |
| Child mode, per user | Adult. Pick an age ("Child, up to 12") to put a user in child mode |

**Child mode**

| Setting | Default |
|---|---|
| Age ratings from | United States. The stricter of this country's and the US rating is used; without either, the UK rating, then the strictest found anywhere |
| Refuse titles without an age rating | On |
| Jellyfin tags | `kids` |
| Radarr and Sonarr tags | Empty. Tags must already exist in Radarr/Sonarr |

### Child mode
A user in child mode only sees and requests titles whose TMDB age rating is at or below their age. Titles above it
are left out of their search results and of the seasonal, Recommended, Trending and Popular home page rows (as are unrated ones, unless
*Refuse titles without an age rating* is off). Jellyseerr results carry no rating, so the plugin looks each one up;
the first search for a term, or the first home page load, can take a few seconds longer. Titles whose rating isn't
known in time (4 seconds for search, 8 for home rows) are left out until the next try. Ratings are cached for 12 hours.

Titles a child requests are tagged automatically:
- **Radarr/Sonarr tags** are sent with the Jellyseerr request, on top of the server's default tags. If Jellyseerr
  refuses them (for example, because the account lacks the permissions to set them), the request goes through without them and the
  Jellyfin log explains why.
- **Jellyfin tags** are added to the movie or show once it's in the library (straight away if it already is), and
  added back if a metadata refresh removes them. To let a child see only what's tagged, open their user settings in
  Jellyfin, *Parental control*, and add the tag under *Allow items with tags*.

### Linking users
Jellyfin users are matched to Jellyseerr users by **Jellyfin user ID**, then by **username**. Anyone imported with
Jellyseerr's *Users → Import Jellyfin Users*, or who signed in to Jellyseerr with their Jellyfin account, is
linked automatically.

Unlinked users still see the titles. The overview tells them to ask an admin, and the heart returns an error.

## Client support

| Client | Titles in search | How to request |
|---|:---:|---|
| Jellyfin web, desktop apps | ✅ + home page rows | Heart, or the **Request** button and season picker |
| Swiftfin (Apple TV, iOS) | ✅ + Jellyseerr library | Heart |
| Android TV | ✅ + Jellyseerr library | Heart |
| Android, Jellyfin iOS app | ✅ | Heart |
| Infuse | ❌ | Infuse searches its own copy of your library instead of asking the server |

Pressing **Play** on a title that isn't in the library shows a "no media" error in native apps, because there's
nothing to play yet. Jellyfin web hides those buttons.

## Troubleshooting

<details>
<summary><b>Nothing shows up in search</b></summary>
<br>

1. Check that the plugin is *Active* in *Dashboard → Plugins*.
2. Run **Test connection** on the settings page.
3. Search *Dashboard → Logs* for `Jellyseerr Requester`.
4. Results only appear in *Movies* and *Shows* searches, for queries of at least 2 characters.
5. A title that's already in the library isn't listed again as a Jellyseerr title. When Jellyfin's own search misses it
   (it knows the title by another name), the library item is added to the results, except in a search inside one library.
6. Titles Jellyseerr says are available are hidden while *Leave out titles that are already fully available* is on. If
   Jellyfin has one without its TMDB id, searching it by another name than Jellyfin's finds nothing: give it its TMDB
   id in Jellyfin (*Identify*), or untick the setting.
7. When Jellyseerr takes more than 6 seconds, the log says `search took longer than 6s`: the results show up when you
   search again a moment later.

</details>

<details>
<summary><b>Posters or statuses look out of date</b></summary>
<br>

Apps cache images by tag. The tag changes with the status, so pull to refresh or reopen the page.

</details>

<details>
<summary><b>"Not linked" errors</b></summary>
<br>

Import the user in Jellyseerr (*Users → Import Jellyfin Users*), or turn on
*Let users without a Jellyseerr account request*.

</details>

<details>
<summary><b>No Trending or Popular rows on the home page</b></summary>
<br>

The rows need the [File Transformation](#install) plugin, *Trending and Popular rows on the home page* turned on, and a Jellyfin restart, then a page reload
that bypasses the browser cache. They're web only, and appear below Jellyfin's own home sections. The lists are
cached for 10 minutes on the server.

</details>

<details>
<summary><b>No seasonal row</b></summary>
<br>

Each row only shows in its season, on the Jellyfin server's date (see [Seasonal rows](#6-seasonal-rows)), with
*Seasonal rows on the home page* turned on. It needs Jellyseerr's Discover filters, in recent Jellyseerr, Overseerr
and Seerr versions. Search the Jellyfin log for `seasonal row`: it says when Jellyseerr didn't answer or a TMDB keyword wasn't
found. The lists are cached for 10 minutes on the server.

</details>

<details>
<summary><b>No Recommended for you row</b></summary>
<br>

Reload the page, bypassing the browser cache. If every title says *Popular right now*, the user hasn't watched or liked a
title that has a TMDB id in Jellyfin. Search the Jellyfin log for `recommendations for`: it says how many titles were
used, and how many were found.

</details>

<details>
<summary><b>Swiftfin: endless loading when going back to a movie or an episode</b></summary>
<br>

That's a bug in Swiftfin's default player (MPV), not in the plugin, which doesn't handle playback: Jellyfin streams the
video itself. After a long pause, or when the Apple TV or iPhone went to sleep, MPV doesn't download again the part of
the video that was cut off, and waits for it forever. It's reported as
[Swiftfin #2481](https://github.com/jellyfin/Swiftfin/issues/2481). Until it's fixed:

- Go back and press Play again, or close Swiftfin completely and reopen it.
- In Swiftfin, choose Apple's player instead of MPV: *Settings → Video Player → Player → AVPlayer*.
- Behind a reverse proxy, raise its timeouts: Caddy's `write_idle`, nginx's `send_timeout`, HAProxy's `timeout client`
  and `timeout server`. They cut a paused download after 30 to 60 seconds by default.

</details>

<details>
<summary><b>No Request button in Jellyfin web</b></summary>
<br>

The button needs the [File Transformation](#install) plugin, *Request button with season picker* turned on, and a
Jellyfin restart. Then reload the page
in the browser, bypassing its cache. The heart works either way.

</details>

## How it works

```mermaid
flowchart LR
    App["Any Jellyfin app"] -->|search, details, favorite| JF["Jellyfin server"]
    JF --> Plugin["Jellyseerr Requester"]
    Plugin -->|"search, status, request (as the user)"| JS["Jellyseerr"]
    Plugin -->|posters, backdrops| TMDB["TMDB images"]
```

- **Search and items.** An ASP.NET filter wraps Jellyfin's own API (`/Items?searchTerm=…`, `/Search/Hints`).
  It adds Jellyseerr results as *virtual* items with self-describing ids (`4a535252-…`), then answers every
  later call for those ids: details, images, seasons, user data and favorites. Other endpoints (similar items,
  theme media, playback info…) get empty answers instead of errors. Search results are cached for 2 minutes,
  and titles already in the library (matched by TMDB id) are left out.
- **Home page rows** come from Jellyseerr's `/api/v1/discover/trending`, `/discover/movies` and `/discover/tv`
  (the same in Seerr), are cached for 10 minutes, and are drawn by the web script with Jellyfin's own card styles.
  Cards use the same virtual ids as search results, so they open the same detail page and Request dialog.
- **Download progress** comes from Jellyseerr, which reads the Radarr and Sonarr queues once a minute. While someone is
  looking at a download, the plugin has it do so every few seconds (its *Download Sync* job), which also makes Radarr and
  Sonarr refresh their download client. It stops as soon as nobody is looking.
- **Recommendations** start from up to 15 titles the user liked or watched, recent ones counting more. Jellyseerr's
  `/recommendations` and `/similar` lists for each are combined, and ranked by how many of those titles lead to them,
  how well their genres match the user's, and their TMDB rating. Only TMDB ids are sent to Jellyseerr, never who
  watched them. Results are kept per user in the plugin's data folder. Library titles need a TMDB id to count.
- **Posters** come from TMDB. The badge is drawn with SkiaSharp, which Jellyfin already ships.
- **Web script** is loaded through the
  [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) plugin. Without it, the
  plugin tries to edit `jellyfin-web/index.html` at startup, which only works when Jellyfin can write to that folder,
  and which Jellyfin updates undo: don't rely on it.
- **Languages**: texts are in English in the code, with French in `Localization/Localizer.French.cs`, in `FRENCH` in the
  web script and in the settings page. The web script passes Jellyfin web's display language to the server in a cookie.

## Build

Needs the .NET 10 SDK, or Docker.

```sh
./build.sh   # dist/jellyseerr-requester_<version>_jf12.zip
```

Or only the DLL:

```sh
dotnet publish src/Jellyfin.Plugin.JellyseerrRequester -c Release
```

<details>
<summary><b>Project layout</b></summary>
<br>

```
src/Jellyfin.Plugin.JellyseerrRequester/
  Plugin.cs, PluginServiceRegistrator.cs   entry point, DI and MVC filter registration
  Configuration/                           settings and the dashboard page
  Jellyseerr/                              Jellyseerr REST client and JSON mapping
  Jellyseerr/DownloadAnalyzer.cs           download progress and stuck-download detection
  Virtual/VirtualItemFilter.cs             hooks Jellyfin's API (search, details, images, favorites…)
  Virtual/RequesterService.cs              title caches, user linking, requests, item DTOs
  Virtual/RequesterService.Search.cs       search: pages, the year, other spellings, library matches
  Virtual/SearchMatcher.cs                 accents, typos and years in search queries
  Virtual/VirtualLibrary.cs                the Jellyseerr library for Swiftfin and the other apps
  Virtual/PosterRenderer.cs                TMDB artwork and status badges
  Virtual/PosterBadge.cs                   which badge a title gets
  Recommendations/                         per-user recommendations: when to recalculate, ranking, storage
  Recommendations/SeasonalCalendar.cs      seasonal rows and their dates
  Virtual/VirtualId.cs                     self-describing virtual item ids
  Api/                                     endpoints used by the web script and the settings page
  Localization/                            French texts, and which language to use
  Injection/WebInjectionService.cs         web script injection
  Web/jellyseerr-requester.js              web Request button, season picker and home page rows
docs/                                      README images
```

</details>

## Credits

The screenshots show [Blender Studio](https://studio.blender.org/films/) open movies (Sintel, Big Buck Bunny, Elephants
Dream, Tears of Steel, Cosmos Laundromat, Charge, Sprite Fright; © Blender Foundation, CC BY) and films in the public
domain, with posters from [Wikimedia Commons](https://commons.wikimedia.org/).
