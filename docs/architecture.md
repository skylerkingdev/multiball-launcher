# Multiball Launcher: architecture and version 1 plan (draft 1)

Status: **draft for review**, 2026-12-16. Follows [requirements.md](requirements.md) (draft 3);
requirement IDs (R-â€¦) refer to it. Choices marked **(proposed)** need the user's OK; the UI toolkit is to be
proven with a prototype before committing to it.

## 1. Shape

Three processes, one install, one .NET solution:

```
 â”Œâ”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€ Multiball (one install, %LOCALAPPDATA%\Multiball) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”
 â”‚                                                                                   â”‚
 â”‚  multiball-watch   tiny supervisor: starts the app, heartbeat watchdog, crash     â”‚
 â”‚  (R-REC-2)         limit, rollback after a bad update, safe screen if all fails   â”‚
 â”‚        â”‚ starts / restarts                                                        â”‚
 â”‚        â–¼                                                                          â”‚
 â”‚  multiball         the app: wheel UI (cabinet or desktop), launcher, library,     â”‚
 â”‚                    health checks, updater, companion web server (same process)    â”‚
 â”‚        â”‚ starts and watches                                                       â”‚
 â”‚        â–¼                                                                          â”‚
 â”‚  games             VPX, Steam (FXâ€¦), any exe: separate processes, never in ours   â”‚
 â””â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”˜
        â–² HTTPS + WebSocket on the home network          â”‚ outbound only (pairing, news, alerts,
 companion (PWA in any browser: desktop, phone)          â–¼ update notices, reports)
 â€” served by multiball, no install                 Multiball server + Discord bot (Docker on the NAS,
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
| `Multiball.Companion` | The PWA itself (static files built into the exe as resources) | â€” |
| `Multiball.Update` | Signed release check, ring (stable/early), download, idle install, rollback record | Core |
| `Multiball.Watch` | Supervisor exe | Update, Platform |
| `Multiball.Tests` | Unit tests; recipe runner tests against fake games (a test exe that hangs, crashes, ignores Escâ€¦) | all |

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
| Distribution | GitHub releases (private repo at first), signed with an ECDSA key as in PinBot | Same proven model |

## 4. How the hard parts work

**Launch (R-RUN-*):** select game â†’ curtain on all screens (topmost black windows, created while we still own the
foreground) â†’ protected files checked and restored â†’ start command â†’ wait for the watched process, then its main
window â†’ hide wheel windows â†’ lower curtain once the game window is visible â†’ sleep on the process handle and
poll the Exit button state â†’ on exit: curtain up, show wheel windows, take the foreground (verified, retried),
curtain down. Each step has a timeout and a recovery path that ends on the wheel.

**Exit button while a game runs:** a low-level keyboard hook (Windows) sees the Exit key without stealing it;
short press does nothing extra (the game handles it), holding for N seconds runs the recipe's close sequence,
then force.

**Screens (R-SCR-*):** at setup, store each role's monitor identity (EDID manufacturer, product, serial) and mode.
At start and before each launch, compare with the live configuration; reapply positions and refresh rates with
the display configuration API when they drifted; report missing monitors.

**Updates (R-UPD-*):** the app downloads and verifies; when idle it writes "install version X" and exits; the
supervisor swaps the exe (keeping the previous one), starts it, and waits for a "healthy" signal (wheel drawn,
companion listening). No signal in 2 minutes, or 2 crashes â†’ swap back, mark X refused, report on the Problems
page. The supervisor itself is updated by the app (it rarely changes).

**Recovery after boot (R-REC-*):** Windows auto-logon â†’ autostart runs the supervisor â†’ app shows a "starting"
screen while it checks screens, devices and the library â†’ wheel. Any check that fails becomes a Problems entry;
only "no screen at all" stops the wheel.

## 5. Version 1 milestones

Each milestone ends with something usable on the cabinet.

| # | Milestone | Done when |
| --- | --- | --- |
| 0 | **Prototype** (throwaway): SDL3 windows on all three screens, rotated wheel of 200 still images at 120 Hz, launch FX and VPX and come back with focus | Proves the UI toolkit and the focus/curtain approach on this cabinet |
| 1 | **Core + launcher**: library model, recipes, folder rules, launch/watch/close/return, curtain, failure hiding, logs | The cabinet can replace the VPX wheel for VPX and FX games, configured by a JSON file |
| 2 | **Cabinet UI**: lists â†’ playlists â†’ games, held-button menus (System, launch options), attract mode, generated cards, auto capture on first play | Looks finished with no media; Popper's media folders used through media rules |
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

Popper stays installed until milestone 3 has run on the cabinet for a while; then it is removed (user's decision).

## 6. Decisions (user, 2026-12-16)

| Question | Decision |
| --- | --- |
| Repository | New private GitHub repo `multiball-launcher`; the VPX plugins repo stays as it is |
| Prototype | Milestone 0 prototype first, before committing to SDL3 |
| Build machine | Build and test on the cabinet (.NET SDK 10 already installed for PinBot) |
| Server and bot | Multiball gets **its own** server and Discord bot, independent of PinBot (same design, PinBot's code reused) |
