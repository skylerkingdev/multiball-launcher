# Multiball Launcher: requirements (draft 3)

Working name: **Multiball Launcher** (user, 2026-12-16, "for now"). A cabinet and desktop game launcher and
frontend.

Status: **draft for review**, 2026-12-16. Draft 3 records the user's answers to the open questions (decisions in
section 14). Technology: .NET, keeping other platforms possible (section 15).

## 1. What it is

A cabinet frontend that is **as hands-off and reliable as possible**:

- It **supports any game because it doesn't know or care about games.** A VPX table, a Pinball FX table, a Steam
  game or a standalone program are all the same thing to it: something to start, watch and come back from.
- It **updates itself, recovers by itself, and puts back things that went wrong** without being asked.
- It has **game lists and playlists** inside them, and **hiding**.
- It is **managed remotely** from a simple companion (like VPin Studio, but much less complicated), not on the
  cabinet with a keyboard.
- It **restarts and shuts down** the machine.
- It has a **cabinet mode** (all screens, cabinet buttons) and a **desktop mode** (one window, keyboard, mouse or
  controller), so anyone can install it, not just this cabinet. Defaults assume nothing about a particular setup.
- It is **self-contained**: no hooks into other programs (TV control, DOF, PinBot) in the core.
- It has **Discord integration like PinBot**: installed and paired from Discord, release news in its own channel
  (`#multiball-info`), and the owner told about problems (section 11b). The cabinet works fully without Discord or
  the server; they add install, news and alerts, never a dependency for play.
- **No community add-ons or fluff**: no PUP packs, no theme marketplace. A plugin system may come later (DOF,
  PinBot), section 13.

### Why not the existing ones

| Frontend | Problem |
| --- | --- |
| PinUP Popper, others tried | Too much setup, not enough automation, not reliable enough |
| VPX 10.9 built-in wheel | Part of a fast-moving VPX: an update two weeks after our plugins were done broke their design; non-VPX games only as fake tables; no cabinet management |
| PinballY | Not tried. Its last release is 1.1 Beta 10 (November 2024), with occasional code changes since (last February 2026). It is game-agnostic in a similar way (systems defined by an exe and arguments), but has no auto-update, recovery or remote management |

## 2. Principles

1. **Fire it up and play.** Power on → wheel on all screens → play. No keyboard, mouse or Windows desktop in
   normal use.
2. **Agnostic core.** The frontend has no code for any particular game or emulator. Everything game-specific is
   data: a launch recipe (section 5), entered once in the companion or brought in by an import.
3. **Never a dead end.** Every launch, update, crash, reboot or Windows update ends back on a working wheel, or on
   a clear screen that says what is wrong and what fixes it. Never a black screen, a desktop or a hung game.
4. **Never cut a game short.** Updates and maintenance wait until nobody is playing.
5. **Repair, don't just report.** What the frontend can know is "right" (its own files, the screen layout, the
   files a game's recipe marks as protected, expected devices) is checked and put back automatically, and logged.
6. **Never destroy.** Files are changed by atomic swap with a backup; every change can be undone. Other
   programs' data (Popper) is read from copies.
7. **Little to learn.** A small number of concepts (game, list, playlist, recipe, screen) and few settings, all
   with working defaults.

Priorities: **M** = must for version 1, **S** = should, **L** = later.

## 3. Concepts

| Concept | Meaning |
| --- | --- |
| **Game** | One wheel entry: name, list, recipe, values for the recipe (e.g. table file, table id), media, tags, hidden flag, stats |
| **List** | A top-level collection on the wheel (e.g. VPX, Pinball FX, FX Classic, Midnight, Steam). A game belongs to one list. Usually one list per recipe, but not required |
| **Playlist** | A named selection inside a list (e.g. "VPX: DMD era", "FX: Williams") or across lists (Favorites). Manual or rule-based (tag, year, most played) |
| **Recipe** | How to start, watch and close a kind of game (section 5). Shared by all games of a kind; a game can override any field |
| **Screen** | A role (playfield, backglass, DMD/score) bound to a physical monitor |

## 4. Wheel and navigation

| ID | P | Requirement |
| --- | --- | --- |
| R-UI-1 | M | Cabinet mode: wheel on the playfield (any rotation), the selected game's media on the backglass and DMD screens. Desktop mode: **everything in one window** (wheel plus backglass and DMD panels). |
| R-UI-10 | M | When the Problems page has something new, the wheel shows a small icon; it goes away once the problems are seen or fixed in the companion. |
| R-UI-2 | M | Navigation: lists → playlists → games, all by cabinet buttons (flippers move, magna saves change playlist/list or jump by letter, Start plays, Exit goes back). Held flippers repeat. **Holding Exit opens the System menu**: exit the frontend, restart or shut down the machine (plus volume and status). In desktop mode the same actions are on keyboard, mouse and controller. |
| R-UI-3 | M | Hidden games and lists never appear on the wheel; they stay visible (greyed) in the companion. |
| R-UI-4 | M | Fast: input to screen under 100 ms; Windows up to wheel under 10 s. |
| R-UI-5 | M | Returning from a game shows that game again. |
| R-UI-6 | S | Launch options per recipe, defined as data in the recipe (e.g. FX modes: Classic, Pro, Practice, 2–4 players). **A short Start press plays with the default; holding Start opens the options.** |
| R-UI-7 | S | Built-in collections: Favorites, Recently played, Most played. |
| R-UI-8 | S | Idle: the frontend just keeps running and goes into **attract mode** (slow jukebox through games); any button returns to the wheel. No external hooks (no TV control). Possibly a tunable dimming setting later. |
| R-UI-9 | M | One built-in look, designed for the cabinet. No theme system in version 1. |

## 5. Launching any game (the agnostic core)

A **recipe** is pure data. Example fields:

| Field | Example (Pinball FX) |
| --- | --- |
| Start | `steam.exe -applaunch 2328760 -Table {Table} -GameMode {Mode}` (any exe, Steam URL or command) |
| Watch | process `PinballFX-Win64-Shipping.exe` (default: the started process) |
| Start timeout | 120 s |
| Close | press `Esc`, then close the window, then end the process after 4 s |
| Protected files | `...\Mods\Cabinet\Settings.ini` (see R-REC-4) |
| Options | Classic, Pro, Practice, 2–4 players → `{Mode}` |

| ID | P | Requirement |
| --- | --- | --- |
| R-RUN-1 | M | Starts anything Windows can start: exe, shortcut, Steam/URL, script. Values like `{Table}` come from the game. |
| R-RUN-2 | M | Watches every launch: the right process starting, its window appearing, the process ending. A launch that doesn't start in time, a game that hangs (not responding) or crashes is ended and reported, and the wheel comes back. |
| R-RUN-3 | M | A black curtain on all screens covers the change from wheel to game and back: no desktop, taskbar or launcher window is seen. |
| R-RUN-4 | M | Exit closes any game: the recipe's graceful close first, then force after a timeout. Holding Exit for several seconds always force-closes. |
| R-RUN-5 | M | After every game the wheel has the foreground and keyboard focus, verified and retried (lesson from the VPX/FX focus problem). |
| R-RUN-6 | M | While a game runs the frontend is hidden and nearly idle; it only watches the game and the Exit button. |
| R-RUN-7 | S | Recipe templates for common cases (VPX table, Steam game, Pinball FX table, plain program) to start from in the companion. Templates are data shipped with the frontend; the core still knows nothing about them. |
| R-RUN-8 | M | A game that fails three times in a row hides itself from the wheel. It appears on the companion's **Problems** page with the reason and log lines, where it can be fixed, retried or shown again. Other problems (health check, devices, failed updates, restored files) go on the same page. |

## 6. Library, discovery and media

| ID | P | Requirement |
| --- | --- | --- |
| R-LIB-1 | M | Adding games is mostly automatic, by generic rules on a list: "every file matching `*.vpx` under these folders is a game" (one folder per file or several per folder), "every installed Steam app" (from Steam's library files), or "added by hand". New and removed files are noticed by file watching. |
| R-LIB-2 | M | **No import tooling for other frontends** (no Popper importer). Existing collections come in through the generic rules: folder rules find the games, Playlists are made in the companion. (Media folders matched by name were built and then dropped in 0.7.0: pictures come only from captures.) |
| R-LIB-3 | M | Media per game: one still per configured screen (playfield, backglass, DMD), **captured from the game itself** (automatically on a play where the list has capture on, or with the capture key), else a generated card. Decided 2026-12-17: no wheel images or user picture art (wheels are generated badges); video and audio not planned. |
| R-LIB-4 | M | **Automatic capture** for every configured screen, generic for any game: the first time a game is played (or on request from the companion), each screen is captured after a set delay once the game is up, and the best frame (not black, not a loading screen) is kept as that screen's still. Captured stills never replace media the user added or imported. Capture can be redone or turned off per game. |
| R-LIB-7 | M | **Presentable without media**: a game with no media still looks finished. Each screen gets a generated card in the built-in look (title, manufacturer, year, list) sized for that screen, and the wheel gets a generated title image, so a new game is wheel-ready before it is ever played. |
| R-LIB-5 | M | Media never slows the wheel: pre-scaled per screen, decoded off the UI thread. |
| R-LIB-6 | S | Metadata (title, manufacturer, year) from the import, the file name, or typed in the companion. No online database lookups in version 1. |

## 7. Screens

| ID | P | Requirement |
| --- | --- | --- |
| R-SCR-1 | M | Screen roles are bound to monitors by identity (EDID name and serial), not Windows' order; suggested automatically from size and orientation. |
| R-SCR-2 | M | Checked at every start and before every launch: all screens present, positions and refresh rates as recorded (e.g. playfield 120 Hz). If Windows changed them (as after the 2026-12-03 restart), they are put back; a missing screen is reported on the remaining ones and the wheel keeps working. |

## 8. Machine control

| ID | P | Requirement |
| --- | --- | --- |
| R-PWR-1 | M | Restart and shut down from the System menu (held Exit) and the companion, behind a confirmation that needs a fresh press (a held button can't fire it twice). A running game is closed first. |
| R-PWR-2 | S | Master volume from the wheel menu. |
| R-PWR-3 | M | Expected USB devices (e.g. Pinscape, LedWiz, UM245R) are recorded at setup and checked after boot; a missing or dead one is reset automatically (USB device restart), else reported with what to do ("replug the Pinscape cable"). |

## 9. Automatic updates

| ID | P | Requirement |
| --- | --- | --- |
| R-UPD-1 | M | Updates itself (PinBot model): signed releases, never older or equal versions, downloaded in the background, installed only when no game runs. |
| R-UPD-2 | M | Rollback: the previous version is kept; if the new one doesn't reach a healthy wheel or crashes at start, the previous one comes back automatically and that release is skipped. |
| R-UPD-3 | M | **Stable by default** (like PinBot: waits a few days after a release, so early failures can be noticed and pulled). Opt in to "early" (installs at once) in the companion's settings. |
| R-UPD-4 | M | Saved data has a version and migrations; a rollback never reads data written by a newer version (keeps a copy). |
| R-INS-1 | M | **PinBot's install path**: in Discord, `/multiball install` (or similar) gives a download link and a one-line pairing code (single use, short expiry). Download `multiball.exe`, double-click, paste the line, press Enter to accept the machine name. It installs per user (no admin, no installer), pairs with the user's Discord account, sets up starting at boot, and starts. Running it again shows status or updates the installed copy. Installing without pairing (offline, no Discord) also works. |
| R-INS-2 | M | First run asks only what it can't find out, with pre-filled answers: cabinet or desktop mode, screen roles, buttons. In cabinet mode this is done with the cabinet buttons; the rest happens in the companion. |
| R-INS-3 | M | Uninstall puts back what it set up (starting at boot, auto-logon, shortcuts), refuses while a game runs, and leaves the library and media unless asked. |
| R-UPD-5 | L | Games and emulators are not updated by the frontend (agnostic). It only notices that a game's files changed (e.g. a Steam update) and re-checks the game's protected files before the next launch. |

## 10. Recovery and restoring

| ID | P | Requirement |
| --- | --- | --- |
| R-REC-1 | M | Starts after every boot **without anyone logging in** (auto-logon set up with the user's agreement; the frontend as the startup program). |
| R-REC-2 | M | Watchdog: a small supervisor restarts the frontend if it crashes or stops responding. After 3 crashes in 10 minutes it stops looping and shows a safe screen (Restart PC / Desktop / Send report), and tells the companion. |
| R-REC-3 | M | One copy only, with a clean stop signal for updates. |
| R-REC-4 | M | **Protected files**: a recipe or game can mark files (settings files of the game) to keep as they are. The frontend stores a known-good copy when the user marks them and puts it back before each launch if the file changed (e.g. FX switching `CabinetEnabled` off, a Steam update replacing settings). Each restore is logged and can be undone. This is the generic answer to "things that go wrong on their own". |
| R-REC-5 | M | After a Windows, driver or game update (detected from versions), runs the health check before the first game. |
| R-REC-6 | M | Health check: screens, devices, each list's recipe (target exists), protected files, disk space. One result page on the cabinet and in the companion: what's fine, what was repaired, what needs the user. |
| R-REC-7 | S | Windows Update restarts only when idle (active hours set to cover play time), with the user's agreement. |
| R-REC-8 | S | Self-test: launches and closes one game per list and checks curtain, focus and return times. Run after every frontend update. |

## 11. Remote management (the companion)

| ID | P | Requirement |
| --- | --- | --- |
| R-REM-1 | M | The companion is a **web page served by the frontend itself**, installable as an app from the browser ("Add to Home screen" / "Install app", a progressive web app). It ships inside the frontend and updates with it, so there is nothing separate to install, update or keep in step. Works on phone, tablet and PC **on the home network only** in version 1. Each device is paired once with a code shown on the cabinet, and can be removed on its own. **Any number of devices** (e.g. desktop PC and phone) can manage it, even at the same time: the cabinet holds the only copy of the data, and every open companion updates live when something changes elsewhere. A pairing code can also be shown on demand from the System menu or an already paired device. |
| R-REM-2 | M | Manage the library: lists, playlists, games, recipes, hide/unhide, favorites, media (upload, replace, capture now). |
| R-REM-7 | M | **Set up new games** from the companion (a "mini VPin Studio"): pick a list, drop in the files (or a zip), and the game is created with the list's recipe, its name and metadata pre-filled from the file names; media is captured on first play (R-LIB-4). |
| R-REM-8 | M | **File transfer**, kept agnostic: a list (or its recipe) declares where its files go, by type, as data. Example for VPX: `*.vpx`, `*.directb2s`, `*.vbs`, `*.ini` → the table's own folder; `*.zip` → the PinMAME `roms` folder; `*.cRZ`/`*.pac` → `altcolor\<rom>`. Files with no matching rule are asked about once and the answer is remembered as a new rule. |
| R-REM-9 | M | Browse a game's files (its folder and the files the rules placed for it), download any of them, replace or add files, and remove the game. Nothing is ever overwritten or deleted outright: replaced and removed files go to a dated archive on the cabinet that can be restored from the companion (and emptied on request). |
| R-REM-10 | M | Transfers suit big files and flaky Wi-Fi: uploads of several GB, resumable after a drop, verified by hash before the file is moved into place (atomic, never a half-written table). A transfer never touches a game that is running; it waits until the game ends. |
| R-REM-11 | S | Drag and drop on the desktop (files or folders); phone upload works too but is not the main way. Several uploads queue with progress shown on every open companion. |
| R-REM-12 | S | A test launch from the companion for a newly added game, with the result (started, window up, closed cleanly) shown there. |
| R-REM-3 | M | See status: what is running, health check, recent failures, version and update state; download a report. |
| R-REM-4 | M | Actions: back to wheel (close the game), restart the frontend, restart or shut down the PC, check for updates, run the self-test. |
| R-REM-5 | S | Simple by design: one page per concept, no settings that only matter to experts on the first screen. |
| R-REM-6 | L | Access from outside the home network, through the Multiball server the cabinet is paired with (section 11b). |

## 11b. Discord and server

Same model as PinBot, but **its own server and bot** (independent of PinBot): a small server (Docker, on the NAS)
with a Discord bot; cabinets connect out to it, so no
ports are opened at home.

| ID | P | Requirement |
| --- | --- | --- |
| R-DSC-1 | M | Install and pairing from Discord (R-INS-1); `/multiball status` shows the user's paired machines (version, online, last problem); unpair from Discord or the companion. |
| R-DSC-2 | M | Release news in `#multiball-info`: "updated / went back / skipped" per release, with player-facing notes from the release (PinBot's `ReleaseNotices`). |
| R-DSC-3 | S | Problems that need the owner (update rolled back, a game hidden after failures, a screen or device missing after boot, crash limit reached) are sent to the owner as a private Discord message, at most once per problem, with a link to the companion's Problems page. Each kind can be turned off. |
| R-DSC-4 | S | Updates are announced to cabinets through the server (instant, like PinBot's long-poll) and still checked directly against releases if the server is down. |
| R-DSC-5 | S | `/multiball report` asks a paired machine to upload its report (with the owner's OK) so problems can be looked at remotely. |
| R-DSC-6 | M | The cabinet keeps working with the server or Discord down: nothing on the wheel or in the local companion waits for them. |

## 12. Diagnostics

| ID | P | Requirement |
| --- | --- | --- |
| R-DIAG-1 | M | Rotating logs (daily, 14 days), one line per launch with timings and outcome. |
| R-DIAG-2 | M | One-click report (wheel menu or companion): logs, crash info, health check, versions of Windows, drivers and the frontend; no secrets. |

## 13. Not included

- PUP packs, community add-ons, themes, online media or metadata databases.
- Game-specific code of any kind (VPX, FX, DOF, PinMAME): those are recipes and protected files.
- Hooks into other programs from the core: DOF, PinBot, TV control (LGTV Companion).
- Editing tables, POV or emulator settings.
- Desktop configuration app (the companion replaces it).

**Later, maybe: a plugin system.** If it comes, DOF (cabinet lights on the wheel) and PinBot (competitions on the
wheel) would be plugins, and the core stays self-contained. Until then PinBot keeps running on its own, as now.
Not designed yet; the core should only avoid making it hard (clear events: game selected, launched, ended).

## 14. Decisions (user, 2026-12-16)

| Question | Decision |
| --- | --- |
| Lists → playlists → games | Yes; playlists such as Favorites can mix games from several lists |
| Auto-logon, frontend as startup program | Yes |
| Companion | Web page served by the frontend, installable as an app (R-REM-1); chosen as the most maintainable: one program, updated together |
| DOF / lights on the wheel | Not in the frontend; maybe a plugin later |
| PinBot | Stays on its own, or becomes a plugin later |
| Who uses it | Anyone: cabinet and desktop modes, defaults assume no particular setup |
| Popper | Removed once the frontend replaces it |
| Technology | .NET (as leaned), considering platforms other than Windows (section 15) |
| Exit on the wheel | Short press: back. Held: System menu (exit frontend, restart, shut down) |
| Launch options | Short Start: play. Held Start: options |
| Failing games | Hide after 3 failures in a row; shown on the companion's Problems page |
| Idle | Keep running in attract mode; no screen-off hooks; dimming setting maybe later |
| Update ring | Stable by default, early as an opt-in setting |
| Media capture | Per list, off by default; automatic on a play when a game has no capture for a screen; the capture key any time; Reset media from the Start-hold menu or the companion (removes the pictures; new ones come by themselves only where capture is on) |
| Desktop mode | Everything in one window (wheel, backglass and DMD panels) |
| Problems on the wheel | A small icon when something needs attention |
| Companion access | Home network only in version 1; each device paired with a code |
| Popper import | No import tooling for other frontends; generic folder and media rules only |
| Several companion devices | Yes, e.g. desktop and phone, at the same time |
| Game setup and file transfer | Yes: a "mini VPin Studio" in the companion, with file placement rules as data (R-REM-7 to R-REM-12) |
| Discord | Integration like PinBot, with PinBot's install path; channel `#multiball-info` exists (section 11b) |

## 15. Platforms and technology

- **.NET** (like PinBot), reusing PinBot's proven pieces: self-install, signed updates, single instance, crash
  restart, safe file writes, logs and reports.
- **Windows first, other platforms possible.** .NET runs on Windows, Linux and macOS. The core (library, recipes,
  updates, companion web server, wheel UI) uses only cross-platform parts; a cross-platform GPU UI toolkit is
  chosen accordingly (to be compared: e.g. Avalonia, or an SDL-based renderer).
- **Platform layer** for what differs per OS, Windows implemented first: starting at boot and auto-logon, window
  focus and the launch curtain, screen identification and restoring positions/refresh rates, USB device reset,
  restart/shutdown, Steam library location.
- Linux cabinets (e.g. VPX standalone) are the likely second platform; not in version 1.

## 16. Remaining questions

The name **Multiball Launcher** is a working name; availability not checked yet.

None. (Decided: Multiball has its own server and Discord bot, independent of PinBot.)
