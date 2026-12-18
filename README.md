# Multiball Launcher

A hands-off, self-repairing game launcher and frontend for pinball cabinets and desktops. It launches any game
(VPX tables, Pinball FX, Steam games, any program) from data-only recipes, comes back to the wheel every time,
updates and recovers itself, and is managed from a phone or desktop through a built-in web companion.

### [Download Multiball Launcher for Windows](https://github.com/skylerkingdev/multiball-launcher/releases/latest/download/MultiballLauncherSetup.exe)

Run it; it installs for your Windows user and keeps itself up to date. Open **Multiball Launcher (cabinet)** or **(desktop)** from the Start menu.
Windows may say it protected your PC (the download is not code-signed): **More info**, then **Run anyway**. More in
[Install](#install).

Status: **milestone 6** (self-updates) done: version 1 is feature complete and runs on the author's cabinet; see the results in the architecture doc. Releases: [GitHub Releases](https://github.com/skylerkingdev/multiball-launcher/releases).

- [docs/requirements.md](docs/requirements.md): what it must do, and the decisions made so far
- [docs/architecture.md](docs/architecture.md): how it is built, the version 1 milestones and their results
- `src/`: Multiball.Core (library, recipes, stores), Multiball.Platform (Windows), Multiball.Launch (launcher),
  Multiball.App (the wheel: `multiball.exe`), Multiball.Watch (the supervisor: `multiball-watch.exe`),
  Multiball.Web (the companion server and page)
- `tests/`: xunit tests and a fake game used by the launcher tests
- `tools/Publish.ps1`, `installer/multiball.iss`: self-contained build of app + supervisor into `publish\multiball`,
  and the setup `publish\MultiballLauncherSetup.exe`
- `tools/Release.ps1`, `tools/Multiball.Sign`: zip, sign and publish a release (see Updates and releases)
- `profiles/`, `tools/Release-Profiles.ps1`: game profiles and their publishing (see Game profiles)
- `keys/update-signing.pub`: the release key's public half (the private half is never committed)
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
`protected\`, `logs\`, `health.json`, `reports\`, `uploads\` (unplaced uploads), `archive\` (replaced and removed files), `updates\` (update state) and, once installed, `app\<version>` with the `app\current` junction.

## Companion

Open `http://<cabinet address>:8642` on a phone or computer on the home network and pair it with the code the
cabinet shows (System menu → Pair a phone or computer, or the button on the page). The page says **Games** for what
the code calls lists (Visual Pinball X, Pinball FX…) and **Tables** for games. From there: tables, games and
playlists, problems and the health check, what is running, back to the wheel, restarts, updates, reports and paired
devices. Games → "On the cabinet" sets how the cabinet's menus look (levels or one menu, built-in playlists, names, order).
A playlist's **Export** saves it as a file; **Import a playlist** on another cabinet matches its tables there (by table
file name, else name and year, else name) and says which tables that cabinet does not have. Every open page updates live. `companionPort` in `settings.json` changes the port (0 turns it off).

Tables → **Add a table**: choose a game, drop the table and its extras (or a zip of them). Big uploads resume after a
dropped connection and are checked before use. Each game's placement rules (Games → "Where added files go") say
where each kind of file goes; a file no rule covers is asked about once. Nothing is overwritten or deleted: replaced
and removed files go to the archive (Cabinet → Archive) and can be put back. A table's page has its Files, Add files,
Test launch and Remove game.

To update a table, open it and use **Add files** with the new version. A table file under another name (a new
version number in it, say) replaces the old one: the old file goes to the archive, the table's backglass and settings
files are renamed to match, and the table keeps its pictures, plays, favorites and playlists. Untick **Replace** to keep
both as separate tables.

## Install

Download `MultiballLauncherSetup.exe` from the [latest release](https://github.com/skylerkingdev/multiball-launcher/releases/latest)
and run it (no .NET needed, no admin). It asks only about a desktop icon and starting with Windows (in cabinet mode,
on by default on a PC with three screens), and installs for your Windows user:

- Start menu: **Multiball Launcher (cabinet)**, **Multiball Launcher (desktop)** and **Multiball Launcher
  companion** (the companion page on this PC); optionally a desktop icon, which opens it in the mode used last;
- an entry in Settings → Apps with Uninstall (the library, media and settings stay);
- self-updates (see below). Running a newer setup over it is fine too; games and settings are kept.

Or the **portable version**, `multiball-<version>.zip` on the same release (also what installed copies update from): unzip and run `multiball.exe`. Nothing is
installed and it does not update itself; its System menu (Status and upkeep → Updates) can still install it.

With no games yet the wheel shows the companion's address; add games there (Games → Add a game).

The setup (`installer\multiball.iss`, built by `tools\Publish.ps1` with [Inno Setup 7](https://jrsoftware.org/isdl.php))
only unpacks the build and runs its install command, which can also be run by hand:

```powershell
tools\Publish.ps1
publish\multiball\multiball.exe install --mode cabinet   # copies itself, shortcuts, Settings > Apps, starts it
```

`--mode cabinet|desktop` sets the mode, `--no-autostart` skips start with Windows, `--no-desktop-icon` the desktop
icon, `--no-start` does not start it. `multiball status`, `health`,
`report` and `uninstall` (keeps the data) are the other commands. Run them from a normal shell or Explorer, not
from a packaged app's shell (its AppData is private). Auto-logon is set by the owner (Sysinternals Autologon or
`netplwiz`); the health check reports it when it is off.

## Updates and releases

An installed Multiball Launcher updates itself from this repository's GitHub Releases. It checks every 6 hours (or
Cabinet → Updates → Check now), takes a release once it has been out for 2 days ("stable", the default; "early" takes
it at once, "off" never), checks the release key's signature and the download's SHA-256, unpacks it next to the
running version and switches over only when the wheel has been idle for 2 minutes. On the cabinet, System → Status and upkeep
→ Updates shows the same and can check now or install a ready version at once. The new version must show its
wheel within a minute; if it crashes, freezes or draws nothing, the supervisor switches back, never installs that
version again, and says so on the Problems page. Old versions are removed once a new one works (the previous one is
kept).

To release: bump `<Version>` in `Directory.Build.props`, commit and push, then

```powershell
tools\Release.ps1 -Notes "What changed", "Another change" -GitHub
```

It builds, zips and signs `dist\v<version>\` and publishes the release (tag `v<version>`). Signing needs the
release key `keys\update-signing.pem`, which is not in the repository: **keep a backup of it**. Without it no
cabinet accepts another update until each gets one manual install of a build with a new key. Delete a bad release on
GitHub within 2 days and stable cabinets never see it. `-Feed <folder>` writes a test feed instead (`updateFeed`
in `settings.json`).

## Game profiles

Anything without a profile (an arcade frontend, another emulator, any program) is added with Add a game → Something
else: the program, its arguments, and its entries: just the program, every file in a folder (`{File}`), or a typed
list of `Name = value` lines (`{Value}`).

`profiles/` holds a ready-made setup for each well-known game: `profile.json` (how to start it, with fields such as
the program's path filled in when it is added, and where its tables come from) and, for games whose tables are codes
rather than files (the Pinball FX family), `tables.json`. A game added from a profile in the companion (Games → Add a
game), or an existing one set to follow it (its Profile button), then keeps up with the profile:

- tables the profile gains are added (shown, or hidden until turned on: the game's choice) and marked new for 30
  days; tables it loses stay; changes made to a table on the cabinet are never touched;
- its launch setup follows the profile as long as it was not changed on the cabinet; after that the companion only
  offers the profile's.

Each release has the profiles of its day built in. To send profile changes to cabinets without a release: commit and
push them, then

```powershell
tools\Release-Profiles.ps1 -GitHub
```

It builds `multiball-profiles.json`, signs it with the release key and puts it on the `profiles` pre-release
(replaced each time). Cabinets check it with their update check. `-Feed <folder>` writes a test feed
(`profilesFeed` in `settings.json`).

## Controls

Keyboards (and the keyboard encoders most cabinets use), gamepads and other controllers all work at once: each button
takes any mix of keys and controller buttons, and whichever is pressed counts. The hints under the wheel follow what
was pressed last: the cabinet's buttons, key names in desktop mode, the gamepad's own labels (A or Cross, LB or L1),
or the mouse.

| Button | Keys | Gamepad | Wheel | Game and playlist menus, System menu |
| --- | --- | --- | --- | --- |
| Flippers | Left/Right Shift, arrows | D-pad left/right | previous / next game, held repeats | move |
| Up / Down | Up/Down arrows | D-pad up/down | previous / next letter | move |
| Magna saves | Left/Right Ctrl, Page Up/Down | LB / RB (L1 / R1) | previous / next letter | other game |
| Start | 1, Enter | A (Cross) | play; **hold**: options and Favorites | open, choose |
| Exit | Esc, Backspace | B (Circle), View | back; **hold**: System menu | back |
| Menu | | Menu (Options) | System menu | close the menus |

System → Controls → Buttons (or the companion's Cabinet → Controls) adds keys and buttons to any of these, removes them, or goes
back to the originals. Controller axes (sticks aside, nudge sensors and plungers) never move the wheel.

In desktop mode the mouse works too, on what it points at: menu rows light up under it and a click chooses one, a
click on the middle wheel entry plays it (hold: options) and on another moves the wheel there; clicks on empty space
do nothing. Scroll moves, right-click goes back (hold: System menu).

During a game, holding Exit (the Esc key) for a second asks the game to close (forced after the recipe's close
timeout); holding it 3 s more ends it at once. A tap of Exit goes to the game (Esc is often its menu), unless Controls →
**Exit closes games** is set to tap. Controllers are not read during games, so the game has them to itself, unless Controls → **Gamepad
closes games** is on: then holding the pad's View (Share) button 1.5 s closes the game the same way.

## Desktop and cabinet modes

**Cabinet mode** fills the playfield, backglass and DMD screens; **desktop mode** is the wheel in a window. Each has
its Start menu shortcut (`--cabinet`, `--desktop`), like Steam's Big Picture, and the mode holds through restarts
and updates. On its first start a PC with three screens gets cabinet mode, any other desktop mode (a two-screen cabinet uses the cabinet shortcut);
the shortcuts are the only switch. Both modes offer restart and shut down (of "this PC" in desktop mode).

Other options: `--no-power` (power actions only show a message), `--test "<game>" [--close-after s]` (launch, close
and return self-test). The System menu has Volume, Pictures (picture runs for the open wheel), Status and upkeep (version, companion
address, Updates, Health check, games hidden after failing, Make a report), Settings (Controls, Pair a phone or
computer, Mode) and Power (restart, shut down, exit Multiball).
