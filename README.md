# Multiball Launcher

A hands-off, self-repairing game launcher and frontend for pinball cabinets and desktops. It launches any game
(VPX tables, Pinball FX, Steam games, any program) from data-only recipes, comes back to the wheel every time,
updates and recovers itself, and is managed from a phone or desktop through a built-in web companion.

Status: **milestone 5** (game setup and file transfer) done; see the results in the architecture doc. Private.

- [docs/requirements.md](docs/requirements.md): what it must do, and the decisions made so far
- [docs/architecture.md](docs/architecture.md): how it is built, the version 1 milestones and their results
- `src/`: Multiball.Core (library, recipes, stores), Multiball.Platform (Windows), Multiball.Launch (launcher),
  Multiball.App (the wheel: `multiball.exe`), Multiball.Watch (the supervisor: `multiball-watch.exe`),
  Multiball.Web (the companion server and page)
- `tests/`: xunit tests and a fake game used by the launcher tests
- `tools/Publish.ps1`: self-contained build of app + supervisor into `publish\multiball`
- `tools/New-CabinetLibrary.ps1`: developer seed for the author's cabinet (not a product importer)
- `prototype/`: milestone 0, the throwaway SDL3 prototype

## Build and test

Requires the .NET 10 SDK.

```
dotnet build Multiball.sln -c Release
dotnet test tests/Multiball.Tests -c Release
```

## Run

`multiball.exe` keeps its data in `%LOCALAPPDATA%\Multiball` (or `MULTIBALL_HOME`): `library.json` (recipes,
lists, games, playlists), `stats.json`, `settings.json` (screens, keys, hold times, attract mode), `captures\`,
`protected\`, `logs\`, `health.json`, `reports\`, `uploads\` (unplaced uploads), `archive\` (replaced and removed files) and, once installed, `app\<version>` with the `app\current` junction.

## Companion

Open `http://<cabinet address>:8642` on a phone or computer on the home network and pair it with the code the
cabinet shows (System menu → Pair a phone or computer, or the button on the page). From there: games, lists and
playlists, problems and the health check, what is running, back to the wheel, restarts, reports and paired devices.
Lists → "On the cabinet" sets how the cabinet's menus look (levels or one menu, built-in playlists, names, order). Every open page updates live. `companionPort` in `settings.json` changes the port (0 turns it off).

Games → **Add a game**: choose a list, drop the table and its extras (or a zip of them). Big uploads resume after a
dropped connection and are checked before use. Each list's placement rules (Lists → "Where added files go") say
where each kind of file goes; a file no rule covers is asked about once. Nothing is overwritten or deleted: replaced
and removed files go to the archive (Cabinet → Archive) and can be put back. A game's page has its Files, Add files,
Test launch and Remove game.

## Install

```powershell
tools\Publish.ps1
publish\multiball\multiball.exe install            # copies itself, Start menu + Startup shortcuts, starts the supervisor
```n
`--no-autostart` skips the Startup shortcut, `--no-start` does not start it. `multiball status`, `health`,
`report` and `uninstall` (keeps the data) are the other commands. Run them from a normal shell or Explorer, not
from a packaged app's shell (its AppData is private). Auto-logon is set by the owner (Sysinternals Autologon or
`netplwiz`); the health check reports it when it is off.

| Button (default keys) | Wheel | Lists and playlists | Menus |
| --- | --- | --- | --- |
| Flippers (Shift) | previous / next game, held repeats | move | move |
| Magna saves (Ctrl) | previous / next letter | previous / next list | |
| Start (1, Enter) | play; **hold**: options and Favorites | open | choose |
| Exit (Esc) | lists and playlists; **hold**: System menu | back | back |

During a game, Exit asks the game to close (forced after the recipe's close timeout); holding it 3 s ends it at
once. Options: `--desktop` (one window), `--no-power` (System menu power actions only show a message),
`--test "<game>" [--close-after s]` (launch, close and return self-test). The System menu also has Health check
and Make a report.
