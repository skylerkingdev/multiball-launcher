# Multiball Launcher: architecture and version 1 plan (draft 1)

Status: **draft for review**, 2026-12-16. Follows [requirements.md](requirements.md) (draft 3);
requirement IDs (R-…) refer to it. Choices marked **(proposed)** need the user's OK; the UI toolkit is to be
proven with a prototype before committing to it.

## 1. Shape

Three processes, one install, one .NET solution:

```
 ┌──────────────── Multiball (one install, %LOCALAPPDATA%\Multiball) ───────────────┐
 │                                                                                   │
 │  multiball-watch   tiny supervisor: starts the app, heartbeat watchdog, crash     │
 │  (R-REC-2)         limit, rollback after a bad update, safe screen if all fails   │
 │        │ starts / restarts                                                        │
 │        ▼                                                                          │
 │  multiball         the app: wheel UI (cabinet or desktop), launcher, library,     │
 │                    health checks, updater, companion web server (same process)    │
 │        │ starts and watches                                                       │
 │        ▼                                                                          │
 │  games             VPX, Steam (FX…), any exe: separate processes, never in ours   │
 └───────────────────────────────────────────────────────────────────────────────────┘
        ▲ HTTPS + WebSocket on the home network          │ outbound only (pairing, news, alerts,
 companion (PWA in any browser: desktop, phone)          ▼ update notices, reports)
 — served by multiball, no install                 Multiball server + Discord bot (Docker on the NAS,
                                                   like PinBot's; optional for play)
```

The server is PinBot's model: pairing codes from a Discord command, per-machine credentials (DPAPI on Windows),
long-poll for instant notices, an outbox for messages queued while offline, and an updater container with
rollback for the server itself.

Why one app process for UI, launcher and web server: one source of truth for the library, no inter-process
protocol to keep in step, and the supervisor already covers crashes. The web server runs on its own threads, so a
busy UI never blocks the companion and vice versa.

## 2. Projects

| Project | Contents | Depends on |
| --- | --- | --- |
| `Multiball.Core` | Library model (games, lists, playlists, recipes, screens), placement rules, state store with schema version and migrations, safe file writes, logs, report | nothing platform-specific |
| `Multiball.Launch` | Recipe execution: start, watch, close, timeouts, failure counting, protected-file restore, curtain coordination | Core, Platform |
| `Multiball.Platform` | Interfaces + Windows implementation: monitors by EDID, restore positions/refresh rates, focus, curtain windows, USB device reset, power, autostart and auto-logon, Steam library paths | Core |
| `Multiball.Ui` | Wheel, menus, attract mode, cabinet screens and desktop window, media cache (pre-scaled stills, generated cards), capture | Core, Platform |
| `Multiball.Web` | Companion API (REST + WebSocket live updates), pairing, uploads (resumable, hashed), static PWA files | Core, Launch |
| `Multiball.Companion` | The PWA itself (static files built into the exe as resources) | — |
| `Multiball.Update` | (built as `Core\Updates.cs` + `App\Updater.cs`) signed release check, ring (stable/early/off), download, idle install, rollback record | Core |
| `Multiball.Watch` | Supervisor exe | Update, Platform |
| `Multiball.Tests` | Unit tests; recipe runner tests against fake games (a test exe that hangs, crashes, ignores Esc…) | all |

Code reused from PinBot (copied, not shared as a package, at least at first): self-install, single-instance mutex
and stop event, crash restart with circuit breaker, atomic file writes, rotating logs, report zip, update signing
and verification, below-normal background priority.

## 3. Key choices

| Area | Choice | Why |
| --- | --- | --- |
| Runtime | .NET 10, self-contained single-file exe (proposed) | Same as PinBot; no runtime install; cross-platform later |
| Wheel UI | **SDL3** through a thin C# binding, own 2D renderer (proposed, prototype first) | Several full-screen windows on chosen monitors, rotation, game-controller and keyboard input, GPU rendering, works on Windows/Linux/macOS; no UI framework layers to fight for focus and full screen. Alternative if the prototype disappoints: Avalonia |
| Images | SkiaSharp for decoding, scaling and generating cards; cached as GPU-ready textures | Fast, cross-platform, also renders text for generated cards |
| Video (optional media) | FFmpeg through a binding, decoded off the UI thread | Only used when the user adds video (stills are the default) |
| Companion server | ASP.NET Core (Kestrel) inside the app | Proven, cross-platform, WebSocket support |
| Companion UI | Plain web components or a small framework compiled to static files (proposed: Svelte) | Small, fast on phones, no server rendering |
| Security | Per-device pairing tokens; HTTPS with a self-signed cabinet certificate pinned at pairing; LAN only in v1 | Phones on the home network can't be trusted blindly |
| State | JSON files with a schema version (like PinBot, plus migrations); media and archives as plain files | Easy to inspect, back up and repair |
| Distribution | GitHub releases (the repo is public since 2026-12-17), signed with an ECDSA key as in PinBot | Same proven model |

## 4. How the hard parts work

**Launch (R-RUN-*):** select game → curtain on all screens (topmost black windows, created while we still own the
foreground) → protected files checked and restored → start command → wait for the watched process, then its main
window → hide wheel windows → lower curtain once the game window is visible → sleep on the process handle and
poll the Exit button state → on exit: curtain up, show wheel windows, take the foreground (verified, retried),
curtain down. Each step has a timeout and a recovery path that ends on the wheel. Games may run in exclusive full
screen: on return the wheel windows are put back on their screens and the renderers rebuilt if the GPU device was
reset by the mode change, before focus is taken and verified.

**Exit button while a game runs:** a low-level keyboard hook (Windows) sees the Exit key without stealing it;
short press does nothing extra (the game handles it), holding for N seconds runs the recipe's close sequence,
then force.

**Screens (R-SCR-*):** at setup, store each role's monitor identity (EDID manufacturer, product, serial) and mode.
At start and before each launch, compare with the live configuration; reapply positions and refresh rates with
the display configuration API when they drifted; report missing monitors.

**Updates (R-UPD-*):** the app downloads and verifies; when idle it writes "install version X" and exits; the
supervisor swaps the exe (keeping the previous one), starts it, and waits for a "healthy" signal (wheel drawn,
companion listening). No signal in 2 minutes, or 2 crashes → swap back, mark X refused, report on the Problems
page. The supervisor itself is updated by the app (it rarely changes).

**Recovery after boot (R-REC-*):** Windows auto-logon → autostart runs the supervisor → app shows a "starting"
screen while it checks screens, devices and the library → wheel. Any check that fails becomes a Problems entry;
only "no screen at all" stops the wheel.

**Programs that run alongside a game (helpers):** a list can name programs to run with every one of its games, and
a game can replace them with its own (or none), from the companion's Programs button. Each is started before the
game and, once the game ends, closed by its close command if it has one (else a close request to its windows) and
ended after CloseTimeout. A helper that was already running is left alone both ways, and KeepRunning leaves it open.
Nothing about any tool is built in: on the cabinet, the Pinball FX lists run DOFLinx (lights and SSF for FX) with
`DOFLinxMsg.exe QUIT` as its close command, so it never holds the feedback devices while VPX plays.

## 5. Version 1 milestones

Each milestone ends with something usable on the cabinet.

| # | Milestone | Done when |
| --- | --- | --- |
| 0 | **Prototype** (throwaway): SDL3 windows on all three screens, rotated wheel of 200 still images at 120 Hz, launch FX and VPX and come back with focus | Proves the UI toolkit and the focus/curtain approach on this cabinet |
| 1 | **Core + launcher**: library model, recipes, folder rules, launch/watch/close/return, curtain, failure hiding, logs | The cabinet can replace the VPX wheel for VPX and FX games, configured by a JSON file |
| 2 | **Cabinet UI**: lists → playlists → games, held-button menus (System, launch options), attract mode, generated cards, auto capture on first play | Looks finished with no media (media rules for existing folders came with it and were dropped in 0.7.0, see Pictures) |
| 3 | **Reliability**: supervisor, self-install, autostart + auto-logon, screen restore, protected files, USB device check, health check, report | Survives reboots, crashes and the known breakages without anyone touching it |
| 4 | **Companion**: pairing, library and playlists, hide/unhide, status, Problems page, actions (restart, shut down), live updates across devices | Managed from desktop and phone |
| 5 | **Game setup and file transfer**: new game from files, placement rules, browse/replace/archive, resumable uploads, test launch | A new VPX table goes from the desktop to the wheel without touching the cabinet |
| 6 | **Updates**: signed releases, stable/early rings, idle install, rollback, schema migrations, self-test | Updates itself safely; ready for friends to install |
| 7 | **Desktop mode**, first-run setup for other people's machines, and **Discord**: install and pairing from Discord, `#multiball-info` release news, problem alerts | Installable by anyone the PinBot way |

**Milestone 0 results (2026-12-16, on the cabinet):** the SDL3 prototype (`prototype/`) reads the existing
`Tables 10.9` library (282 games), picks the screens by size, and runs the rotated wheel at 120 fps on the playfield
with backglass and DMD art (only the playfield renderer uses vsync; vsync on the 60 Hz screens held the loop at
60). Automatic round trips (`--test`), each ending with a synthetic Right Shift that must move the wheel:

| Game | Game window | Close | Back on the wheel | Focus | Input after return |
| --- | --- | --- | --- | --- | --- |
| VPX 10.9 `-Play` 4 Queens (EM) | 2.1 s | forced (test) | 0.1 s | 1st attempt | passed |
| Pinball FX, A Charlie Brown Christmas | 2.2 s | Esc → WM_CLOSE to its windows, ended in 2 s | 2.4 s | 6th attempt (0.5 s) | passed |

Lessons: a synthetic Esc alone does not close Pinball FX (it ignored it for 15 s); the frontend must turn the Exit
press into WM_CLOSE to the game's windows (as the old ExternalApps plugin did), then force after a timeout. FX keeps
the foreground for ~0.5 s after exiting, so the focus retry loop is needed. FX cabinet mode stayed on.
Not yet tested: physical buttons, several rounds in a row, Steam cold start, a game that hangs.

**Milestone 1 results (2026-12-16):** Core (library, recipes, folder scan, stats, stores, protected files),
Platform (Windows), Launch (state machine) and the app on top; 23 tests including the launcher against a fake game
(close, ignored close then force, hang, crash, start timeout, a launcher process that starts the real one). On the
cabinet: VPX 4 Queens and FX A Charlie Brown Christmas launch, close on Exit and return with focus on the first
attempt (the prototype needed 6 after FX). Lesson: a test killed between a synthetic key-down and key-up leaves the
key down in Windows; the app now ignores a key already down at start.

**Milestone 2 results (2026-12-16):**

- Navigation: Exit opens "Lists and playlists" (built-ins Favorites, Recently played and Most played when not
  empty, then each list followed by its playlists, then cross-list playlists); the magna saves jump by letter on
  the wheel ("The" is ignored for sorting and letters) and between lists in the collection menu. Flippers repeat
  when held (faster after 1 and 2 s). Each collection remembers its game; returning from a game shows it again.
- Held buttons (0.8 s): Start opens the game menu (Play, the recipe's launch options, Favorites); Exit opens the
  System menu (reorganized in 0.9.38: Volume; Pictures; "Status and upkeep" showing the status itself, with Updates,
  Health check, the games hidden after failures and Make a report; Settings with Controls (its Buttons one level down),
  Pair a phone or computer and Mode; and
  "Power" with Restart, Shut down and Exit Multiball; each power action asks first; the upkeep item shows what needs a
  look). `--no-power` and the `PowerActions` setting turn the power actions into a message, for testing.
- Game profiles (0.9.11, Core `Profiles.cs`, App `ProfileUpdates.cs`; see the README): still no game in the code. A
  profile is data (recipe with %Field% values, list defaults, detect paths, optional code-table list). A list follows
  one by `profile`; `ProfileSync` adds missing tables by code (never removes or edits), and replaces the recipe only
  while its hash equals `profileRecipeHash` (what the profile last gave). Bundles: built in (`profiles\` next to the
  exe), or downloaded from the `profiles` pre-release, signed with the release key and accepted only with a higher
  serial; checked with the update check, applied on the wheel.
- Picture runs (0.9.10, System → Pictures, or the companion's Cabinet page for any game or playlist): for the wheel
  that is open, "Take missing pictures" or "Retake all pictures" starts each table in turn, takes its frames as an
  automatic capture would (whether or not the list has capture on; tables set to plain pictures are left out), closes
  it once the frames are taken (2 minutes at most) and goes on. Retaking overwrites a picture only with a good frame.
  A run is not play: no play counts, and failures are listed at the end instead of counting towards hiding a table.
  Exit stops it after the running table; updates and attract mode wait. "Reset pictures" removes the pictures of
  every table on that wheel, after asking.
- After 5 s without a button on the wheel (`wheelFadeSeconds`, 0 = never), the wheel, its text and the darkening fade
  out over a second so the playfield picture shows clear; any button brings them back (and does its usual job).
- Attract mode after 180 s idle (setting): a slow fade through the tables of the games (lists) with "In attract mode"
  on, plus playlists that opted in (0.9.5: a playlist only adds, never takes away; with nothing set, the wheel stays),
  dimmed; any button returns to the wheel on the game that was showing, and that press does nothing else.
- Generated cards for every screen and the wheel when a game has no media (colors from the title, a dot-matrix
  style on the DMD); collection cards on the backglass and DMD in the collection menu. Cached images have a GPU
  memory budget per screen (least recently drawn go first).
- Auto capture: when a game lacks a still for a screen (and its list allows capture), three frames are taken
  12, 15 and 18 s after the game window appears; the most detailed one that is not black or flat is turned
  upright and kept in `captures\`. On this cabinet only the VPX list
  captures (the user's choice). Tested with 4 Queens: playfield 2160x3840, backglass and DMD, all upright.
- **Exclusive full screen (user requirement):** games may use exclusive full screen. Multiball hides its windows
  when the game window appears (while the game is taking the foreground), so it never competes for the screen.
  On return it puts each window back at its screen's position and size, rebuilds its renderers and images if the
  GPU device was reset or lost (SDL render events), logs the display modes, and verifies focus as before.
  Tested with VPX `PlayfieldFullScreen = 2` (3840x2160 @ 120 Hz exclusive, in the `vpx-test` copy): wheel back in
  0.1 s, focus on the first attempt, input passed. Captures of a game in exclusive full screen are usually black
  and are then not kept.

**Milestone 3 results (2026-12-16):**

- Single instance (`Local\Multiball.app` mutex), a stop event (`Local\Multiball.stop`, honored when no game runs)
  and a heartbeat (shared memory, written every frame). Exit codes say why the app ended: 0 user exit, 1 setup
  problem, 3 already running, 10 restart/shut down, 11 stopped.
- **Supervisor** `multiball-watch.exe` (no SDL or Skia): starts the app, restarts it after a crash or after 45 s
  without a frame (90 s at start) with `--after-crash` (the wheel says "Multiball restarted after a problem"), ends
  with the app on a user exit or power action. 3 problems within 10 minutes stop the loop and show a safe screen
  on the backglass (Try again, Restart the cabinet, Windows desktop, Save a report; flippers move, Start chooses).
  Tested with `MULTIBALL_TEST_CRASH` (3 crashes → safe screen) and `MULTIBALL_TEST_HANG` (frozen → ended after
  45 s → restarted), and the stop event ending both.
- **Self-install**: `tools/Publish.ps1` builds a self-contained win-x64 folder (app + supervisor, no .NET needed).
  `multiball install [--no-autostart] [--no-start]` stops a running Multiball, copies itself to
  `<data>\app\<version>`, points the `app\current` junction at it, and adds Start menu and Startup shortcuts to
  `app\current\multiball-watch.exe`; `uninstall` removes them and keeps the data. Also `status`, `health`, `report`.
- **Screens by identity**: at the first start each role is recorded with its monitor's device path and EDID id
  plus position, size, refresh rate and rotation (`settings.json` `screens`). Every start, before each launch and
  after each game, a drifted monitor is set back with `ChangeDisplaySettingsEx` (`restoreScreens` turns this off);
  roles follow the monitor, not the Windows display number. Restore itself has not been exercised (no drift yet).
- **Cabinet devices**: known controller USB ids (LedWiz/Pinscape range, FTDI UM245R; editable in settings) are
  recorded at the first start (here Pinscape `FAFA:00F7` and the UM245R) and checked at every start; a device in an
  error state is restarted (needs admin), a missing one is reported with what to do.
- **Health check** at every start, from the System menu and `multiball health`: screens, devices, each list's
  recipe target, folders and protected files, missing games, auto-hidden games, disk space, auto-logon and the
  Startup shortcut. Results go to `health.json`; what needs the user counts in the wheel's problem badge.
- **Report**: System menu "Make a report", the safe screen or `multiball report` zips recent logs, settings, library,
  stats, health, crash times and system facts (Windows, GPU driver, displays) into `reports\` and the desktop.
- Lesson: the Claude desktop app runs commands in a packaged context, so `%LOCALAPPDATA%` writes from it land in
  the app's private copy, and process starts through the junction fail there. Tests use `MULTIBALL_HOME`
  outside AppData; the real install must run from a normal shell or Explorer.

- The supervisor waits (up to 25 minutes) until every recorded screen is on the desktop before starting the app, so
  a TV still waking up at sign-in does not put the wheel on the wrong screens.
- **On this cabinet:** installed with autostart (2026-12-16). At logon the "LGTV Backup Power On" task still runs
  `C:\vPinball\LGTV-Backup\wake.ps1` to wake the playfield TV; that script now skips starting the VPX 10.9
  frontend (the "VPX 10.9 Frontend" task) while Multiball's Startup shortcut exists, and starts it again if the
  shortcut is removed (backup `wake.ps1.bak-20261216`).

Not yet done on the cabinet: auto-logon (needs the user's Windows password,
set by the user), a real reboot, a real screen drift.

**Milestone 4 results (2026-12-16):**

- `Multiball.Web`: ASP.NET Core (Kestrel) inside the app, port 8642 (`companionPort`, 0 = off), all interfaces.
  Requests from its threads run on the wheel's main thread between frames (`MainThread`), so the library has one
  owner. The page is plain HTML/CSS/JS modules embedded in the exe (no build step; Svelte was not needed).
- **Pairing**: a 6-digit code shown on the cabinet (System menu "Pair a phone or computer", the unpaired page's
  "Show a code on the cabinet" button, or "Pair another device" in a paired companion), valid 10 minutes, once, and
  ended by 5 wrong tries. It is exchanged for a random per-device token: an HttpOnly SameSite=Strict cookie (or a
  Bearer header); `devices.json` keeps only its SHA-256. Devices can be renamed and removed (their live sockets
  close). Changes also need an `X-Multiball` header.
- **HTTP, not HTTPS, in version 1** (decision made while building): a self-signed certificate gives browser
  warnings and still does not make the page installable or allow a service worker, so it buys little on a home
  network. HTTPS comes with remote access (R-REM-6). "Add to Home screen" still works as a shortcut.
- Views: **Games** (per list, search, favorites/hidden/missing filters, wheel thumbnails made on the cabinet as
  WebP, star and hide on each row; a game page to edit name, maker, year, wheel/favorite/capture and its playlists),
  **Lists** (show/hide a list, capture per list; playlists: new, rename, delete, remove games), **Problems**
  (games hidden after failures with "Show on the wheel again", health items, "Check again"; opening it marks the
  problems seen, which clears the wheel's badge, R-UI-10), **Cabinet** (what runs, back to the wheel, restart
  Multiball, restart/shut down with confirmation, report download, paired devices).
- **Live updates**: one WebSocket per open page; the app and the API announce "library", "status", "problems",
  "devices" changes (coalesced for 150 ms) and the pages reload that part. Reconnects within 5 s.
- Restart and shut down from the companion close a running game first, then act once the wheel is back. "Restart
  Multiball" exits with code 12, which the supervisor restarts at once without counting it as a problem.
- Tested on the cabinet (browser pane as the device): pairing with the code read off the playfield, a favorite set
  in one page appearing in another and on disk, a playlist made, "Playing 4 Queens" shown during a game and "Back
  to the wheel" closing it in 0.35 s with focus on the first attempt, problems badge cleared, 403 without the
  header, 401 unpaired. The cabinet's Windows Firewall is off, so phones reach it without a rule; machines with
  the firewall on need an inbound rule for the port (to add in the installer, milestone 7).
- Not yet tested: a real phone on the Wi-Fi (needs the owner), power actions from the companion (tested with
  `--no-power`).

**Navigation change (2026-12-16, user's request):** the cabinet now has three levels: **what to play** (each
list, plus playlists across lists) → that kind's **playlists** ("All games", Favorites, Recently played, Most
played, then its own playlists; built-ins now count only that kind's games) → the **game wheel**. Exit goes up one
level (Exit on the top level returns to the wheel you came from), Start goes down; a kind with nothing but "All
games" opens its wheel directly; on the playlists level the magna saves switch kind. The wheel last used and its
game are saved in `wheel.json` and reopened at start.
All of it is set from the companion (Lists → "On the cabinet", stored as `wheel` in `library.json`): three levels or
one combined menu, what a list's own entry is called ("All games"), whether Favorites, Recently played and Most
played appear in each list, and starting on the last wheel or the first menu; lists and playlists are ordered with
arrows and lists renamed there. On this cabinet it was set up once to match the PinUP Popper menus (levels, "All
Games", no built-ins, Visual Pinball X → DMD, EM, SS, Originals; Pinball FX, FX Midnight, FX Classic). That was a
one-off done through the companion, not a Popper importer; Popper's 12 Originals were copied into
`Tables 10.9\VPX\Originals` (one folder each, with their DMD asset folders) for it.

**Own media folder (0.5.3, removed in 0.7.0):** pictures the user set in the companion, looked at before a list's
media rules; see the Pictures decision below. VPX tables keep the VPX 10.9 table layout (`Tables 10.9\VPX\...\medias`); Steam games are
only their Steam values. A game can be "playlists only" (left out of its list's "All games"). On this cabinet a
one-off script moved the FX games off the old 10.9-frontend placeholder folders, added the 40 FX Williams tables
(playlists only, in a Williams playlist) and dropped the Popper media rule. Exit on the wheel of a kind with nothing
to choose between goes straight to the kinds, and the magna saves skip such kinds on the playlists level.

**Milestone 5 results (2026-12-16):**

- **Placement rules** are data on each list (`placement`: file name patterns, `;`-separated, to a folder that may use
  `{GameFolder}`, `{Rom}`, `{Name}` and the game's values; an empty folder means "leave out"). The game file itself
  (the list's source pattern) always goes to its own folder `<chosen folder>\<file name>\`. A list whose recipe runs
  `VPinballX*` gets starting rules once: table extras (`*.directb2s`, `*.vbs`, `*.ini`, …) next to the table. The
  VPX profile files the rest in VPX 10.9's per-table layout (docs/FileLayout.md in the vpinball repo): `*.zip` to
  `{GameFolder}\pinmame\roms`, `*.nv` to `pinmame\nvram`, Serum colours (`*.cRZ`, `*.cROM`) to `serum\{Rom}`, other
  colour files to `pinmame\altcolor\{Rom}`. A file no rule covers is asked about once; the
  answer becomes a rule (editable on the Lists page).
- **New game from files**: name, maker and year come from the file name (`Name (Maker Year)`), the ROM from the
  table's script (`cGameName`, read from the `.vbs` or straight from the `.vpx`) or a single ROM zip. A zip that
  holds a table is unpacked and placed piece by piece; any other zip is one file (a ROM). One game at a time.
- **Uploads** (`Uploads`, `uploads\` in the data folder): 8 MB chunks, each with its SHA-256 (refused and resent
  when damaged), written at their offset, so a chunk resent after a drop just overwrites; the whole file's SHA-256 is
  checked before it can be placed. The page hashes in plain JS (WebCrypto needs https). A dropped connection is
  retried with backoff from where the cabinet got to; after a reload, choosing the same file carries on, and finished
  uploads not yet placed are offered again. Unfinished uploads are dropped after 3 days.
- **Placing** moves files with a rename on the same drive (a copy to a temporary name and a rename otherwise), so a
  table is never half written. Files it would replace are archived first. While a game runs nothing is moved: the
  job waits and runs when the wheel is back (Cabinet → Recent work).
- **Archive** (`archive\<date>-<id>\` with a manifest of where each file came from): replaced files, removed files and
  removed games (their folder, plus ROMs and other files placed for them unless another game uses them, and the
  game's library record). "Put back" restores files and the game as it was (what is there now is archived first);
  "Delete" is the only thing that deletes for good.
- **Files** page per game: its own folder when it is alone in it (else only its same-named files), plus files placed
  elsewhere; download (with resume) and remove any but the table itself; add files (new versions replace, archived).
- **Test launch** from the companion: starts the game, waits for its window, lets the first capture run, asks it to
  close, and shows "Started, window up after N s, closed cleanly" (or what went wrong) on every open page.
- Tested on the cabinet with a hidden "Upload test" list in the test data folder (its own tables and ROM folders, so
  the real `Tables 10.9` and PinMAME folders were not touched): Barracora's 222 MB table, 38 MB backglass and ROM
  went up, were named and placed by the rules (ROM `barra_l1` read from the table), an `.rtf` was asked about once;
  test launch: window up after 2.7 s, captured, closed cleanly, focus back on the first attempt. A 700 MB upload with
  Multiball restarted at 152 MB resumed and passed its checksum. A zip bundle placed while a game ran waited and was
  placed 4 s after the game ended. Replace, remove file, remove game and put back all round-tripped.
- Not done: dropping whole folders (files and zips only), upload progress on other open pages (only the uploading
  page shows it), a real phone, an upload over Wi-Fi.

**Milestone 6 results (2026-12-17, on the cabinet):**

- **Release key** (PinBot model, no paid certificate): ECDSA P-256; the public half is built into `UpdateSigning.PublicKey`
  (also `keys\update-signing.pub`), the private half `keys\update-signing.pem` is git-ignored and lives with the
  maintainer. `tools\Multiball.Sign` signs `multiball-release.json` (version, zip name, size, SHA-256; notes unsigned);
  `tools\Release.ps1` builds, zips, signs and publishes a GitHub Release `v<version>` (or a test folder feed).
- **Updater** (app): checks 2 minutes after start and every 6 hours, never while a game runs; `UpdateRing.Choose`
  picks the newest release newer than the running one and not refused ("stable" only once 48 hours old). The manifest
  must verify, the zip must match it; it is unpacked to `app\<version>` (via `.installing`). Install waits for an
  idle wheel (2 minutes without input, no game, menu, test launch, capture or waiting file work), records
  `updates\state.json` `pending` (version and previous), points `app\current` at the new folder and exits with
  `Restart`; the supervisor starts `app\current\multiball.exe` again.
- **Health and rollback**: after 60 s on the wheel the new version confirms itself only if it drew at least one picture
  (a crash-free build that draws nothing is not healthy: it exits with `UpdateFailed`); then older version folders go
  (the previous is kept). The supervisor, on a crash, freeze or `UpdateFailed` while an update is pending, points
  `app\current` back at the previous version, adds the version to `refused` and writes `lastProblem`, which the
  companion shows on Problems and Cabinet → Updates (ring buttons, Check now, state).
- Tested on the cabinet with a folder feed: 0.9.0 → 0.9.90 installed after 2 idle minutes, confirmed, removed 30 old
  version folders; a signed 0.9.93 without its graphics library installed, drew nothing, ended after 60 s and was
  rolled back to the previous version and refused. Unit tests: signatures (tampered version/size/hash/key), zip
  match, ring choice, tags, state.
- Not done yet: the first real GitHub release (publishing is the user's call); the supervisor itself only changes at
  the next sign-in (it keeps running from the folder it started in); data schema migrations beyond the existing
  schema versions.
Popper stays installed until milestone 3 has run on the cabinet for a while; then it is removed (user's decision).

## 6. Decisions (user, 2026-12-16)

| Question | Decision |
| --- | --- |
| Repository | GitHub repo `multiball-launcher`, private at first, **public since 2026-12-17**; the old VPX plugins repo was deleted on GitHub and its local folder archived (`C:\dev\_archive\vpx-cabinet-plugins-20261217.zip`) |
| Prototype | Milestone 0 prototype first, before committing to SDL3 |
| Build machine | Build and test on the cabinet (.NET SDK 10 already installed for PinBot) |
| Server and bot | Multiball gets **its own** server and Discord bot, independent of PinBot (same design, PinBot's code reused) |
| All games and playlists (2026-12-17, 0.7.1) | **All games is every table found** in the list's folder (as VPX 10.9's own frontend); hiding a game takes it out everywhere, and a game's "In All games" switch (off: only in the playlists it is in) keeps it out of All games only, as for the FX Williams tables also played in VPX. **Playlists are picked by hand** in the companion from All games: they add views, never take games away. Gone: tag playlists and game tags. The look is one dark theme everywhere (grey on near black, cabinet and companion); a playlist can have its own color (companion: Name and color), shown only on its wheel badges while it is open; All games and every list stay near black. Attract mode: each list has "In attract mode" (on by default); a playlist can follow it, always show its games or never show them (never wins). Adding files from the companion knows no game type: a zip is a bundle when it holds a list's game file or a file its rules place, and each list's rules (written by the library setup for VPX) say where files go; a new game's folder goes in the list's folder or a grouping folder, never in another game's. While a game runs Multiball stays in the background (below-normal priority, a 50 ms loop, memory given back once; measured ~0.2% of one core during play). A capture key (default the media "next track" key) takes the running table's pictures at a moment the player picks; back on the wheel a note says what it took (nothing is drawn over a running game). The companion says Games for what the code calls lists (VPX, Pinball FX…) and Tables for games. Captures keep a darker frame (color ≥ 25) only when no frame passes the usual check, for dark, muted tables. On the cabinet the VPX tables were flattened from `VPX\<era>\<table>\` to `VPX\<table>\` (one folder per table) by a one-off script that kept ids, stats, playlists and captures; the era playlists became picked playlists. The Start-hold menu has "Retake pictures" for a capture that caught a flipper up or a ball |
| Look (2026-12-17) | Generated look: badge wheels (near black, or the open playlist's color), the game's own captures on the other screens, a text-free playfield backdrop (the Look switch of 0.6 is gone, see Pictures). Capturing is a per-list setting, off by default (any kind of game; a game can opt out or set its own delay); the capture key takes pictures at any moment. Pinball FX captures keep FX's own on-screen button hints: accepted, no extra work |
| Pictures (2026-12-17, 0.7.0) | **No picture art at all.** Wheels are always the plain generated badge (no wheel images, no playfield crop: a crop looked off on tables laid out differently, a point of failure for little gain). The other screens show only what Multiball captured from the game, else the generated card or backdrop. Gone: the Look switch, wheel/media uploads, the media folder, list media rules (tables' `medias`, Popper's POPMedia). The companion shows the captures with a Retake button that deletes one so it is captured again next play |

## 7. Ideas for later

Dropped (user, 2026-12-17): a per-game capture offset (no picture art left to align) and extra work on Pinball FX
captures.

- **Controls remap from the settings.** Choose which key or joystick button is each wheel action (flippers, magnas,
  Start, Exit, Launch) from the cabinet's settings menu ("press the button for Left flipper") and the companion,
  instead of the built-in mapping.
