# Development

Requires Windows and the .NET 10 SDK. The setup is built with [Inno Setup](https://jrsoftware.org/isdl.php).

```powershell
dotnet build Multiball.sln -c Release
dotnet test tests/Multiball.Tests -c Release
```

## Layout

| Folder | What it is |
|---|---|
| `src/Multiball.App` | The wheel, `multiball.exe` (SDL3 and SkiaSharp) |
| `src/Multiball.Watch` | The supervisor, `multiball-watch.exe`: starts the wheel and restarts it after a crash |
| `src/Multiball.Core` | Library, recipes, playlists, profiles, file placement, the archive |
| `src/Multiball.Launch` | Starting and closing games |
| `src/Multiball.Platform` | Windows: displays, power, volume, focus, the program folder |
| `src/Multiball.Web` | The companion: web server and page |
| `src/Multiball.Bot` | The Discord bot ([how to run it](DISCORD-BOT.md)) |
| `profiles/` | Built-in game profiles: how to start each game and, for Pinball FX, its table list |
| `installer/` | The Inno Setup script |
| `tools/` | Build, release and signing scripts |
| `tests/` | Tests, and a fake game the launcher tests start |

## Running from a build

`multiball.exe` keeps its data in `%LOCALAPPDATA%\Multiball`. Set `MULTIBALL_HOME` to use another folder. A copy run
from a build folder does not update itself.

```powershell
tools\Publish.ps1                                         # publish\multiball and publish\MultiballLauncherSetup.exe
publish\multiball\multiball.exe install --mode desktop    # install from the build, as the setup does
```

Other commands: `multiball status`, `health`, `report`, `uninstall` (keeps the data). `install` also takes
`--mode cabinet|desktop`, `--no-autostart`, `--no-desktop-icon` and `--no-start`. The wheel takes `--desktop`,
`--cabinet`, `--no-power`, `--fps` and `--test "<table>"` (start, close and return, then exit).

## How updates work

Installed copies run from `app\current` and check this repository's GitHub releases every 6 hours. A release must be
signed with the release key. It is unpacked to `app\<version>`, and its files are copied into `app\current` when the
wheel has been idle for 2 minutes. The program always runs from the same folder, so Windows Firewall asks only
once. The new version must draw its wheel within a minute; otherwise the supervisor goes back to the previous version
and never installs that one again.

## Releasing

Bump `<Version>` in `Directory.Build.props`, commit and push, then:

```powershell
tools\Release.ps1 -GitHub -Notes 'First change', 'Second change'
```

The setup and the zip of a release are built on GitHub, not on your PC: the build workflow builds every commit on
`main` as a release (after the tests pass) and keeps the files for 30 days. `Release.ps1 -GitHub` takes the files
GitHub built from the pushed commit, checks them against the commit and their hashes, signs them into
`dist\v<version>\` and publishes them. If GitHub has not built the commit yet, or no longer keeps it, the script
starts the build and waits for it.

GitHub builds with the newest .NET 10 SDK of the day (the workflow asks for `10.0.x`), so a release can carry a newer
patch of the .NET runtime than a build on your PC does. Which one it is stands in the build's
`THIRD-PARTY-NOTICES.txt`, in the headings of the runtime's notice files.

The signature is always made on your PC. Signing needs `keys\update-signing.pem`, which is not in the repository and
is not given to GitHub. **Keep a backup of it.** Without it no installed copy accepts another update until it is
reinstalled by hand.

Other ways to run it:

```powershell
tools\Release.ps1 -GitHub -Build Local -Notes '...'   # build on this PC instead (needs Inno Setup 7)
tools\Release.ps1 -Feed C:\feed                       # a local test feed of a local build (`updateFeed` in `settings.json`)
tools\Release.ps1 -Feed C:\feed -Build CI             # the same, with the build GitHub made of the pushed commit
tools\Package.ps1                                     # only the release files, unsigned, into dist\v<version>\
```

## Licences of what is shipped

[NOTICE.md](../NOTICE.md) lists every package the download and the bot contain, with its version, licence and
copyright line, and names nothing else. When you add, remove or update a package, update it too: a test fails when a
package in a `packages.lock.json` of the app, the supervisor or the bot is not named there with its version.

A package can be restored without any of its files ending up in the build (one for another system, or one whose
file the .NET runtime replaces with a newer one). Such a package is not shipped, so `NOTICE.md` does not name it; the
test has the short list of them. `tools\Publish.ps1` checks both ways against the build it has just made, comparing
each package's files with the output: it stops when `NOTICE.md` leaves out a package that is in the build, or names
one that is not.

`tools\Publish.ps1` puts `LICENSE.txt` and `THIRD-PARTY-NOTICES.txt` in the build. The second is `NOTICE.md`
followed by the notice files that the packages in the build carry themselves (today: .NET, ASP.NET Core, SkiaSharp
and System.Management), unchanged.

## Game profiles

`profiles/<game>/profile.json` says how to start a game and where its tables come from; `tables.json` lists the
tables of games whose tables are codes rather than files (the Pinball FX family). Every release includes the
profiles of its day. To send profile changes without a release, commit and push them, then:

```powershell
tools\Release-Profiles.ps1 -GitHub
```

This signs `multiball-profiles.json` and puts it on the `profiles` pre-release. Installed copies pick it up with their
update check.

**Profile files only ever gain new optional properties.** Every installed version receives the new bundle, older
ones too. They skip a property they do not know, but a property that changes its type (a text that becomes a list,
say) makes the whole bundle unreadable to them. So never change or reuse an existing property; add a new one that
older versions can do without. Playlist files follow the same rule. A test reads the
bundle of the day with the classes of 0.9.55 (`LayoutTests.The_shipped_bundle_is_read_by_an_older_version`).

What a profile can say besides how to start the game:

- A field can name where to look for its value, in `"find"`, tried in order before `"default"`. A value counts when
  it is on the PC. The kinds of source:
  - a registry value: `{ "registry": "HKCU\\...", "value": "rompath" }`, read in the 64-bit and the 32-bit view.
    For a file, the value may be a command (`"C:\...\game.exe" -play "%1"`, as Windows keeps for opening a kind of
    file): its program is taken. `"names"` lists other names the program may have in that folder, tried when the one named is not there;
  - a path made from other fields: `{ "path": "%PinMame%\\roms" }`. `%Program:version%` is the version of the
    file that field names, as `10.9`;
  - a value in the game's own settings file: `{ "ini": "%Settings%", "section": "Frontend", "key": "TableFolders" }`.
    Several folders separated by `;` are tried in turn. This is how a game says where its tables are, so prefer it
    to a guess from where the program is;
  - a text that applies when something is there: `{ "ifExists": "%Program%\\..\\prefs\\VPinballX.ini", "text":
    "-PrefPath \"{Folder}\"" }`, for an argument the game needs when its settings are kept in a place of their own.
    `{Path}` is the path that exists, `{Folder}` the folder it is in;
  - what the game wrote in its own log: `{ "log": "%APPDATA%\\VPinballX\\*\\vpinball.log", "after": "Application
    path: ", "names": [ "VPinballX_BGFX64.exe" ] }`. The value is what follows `after` on a line near the top of the
    newest such log; one folder of the path may be `*`. For a file, `names` are the names it may have in the folder
    the log names.

  - a program Windows remembers having started: `{ "program": "DOFLinx.exe" }`, in whatever folder it is.

  The built-in Visual Pinball profile is for VPX 10.9 or newer: it names only what that VPX itself reads. An older
  VPX still starts from a game someone sets up by hand.

  A built-in profile should name no path of its own as a default (Steam's standard folders aside, which are moved to
  where Steam really is): what is not found stays empty, and the owner fills it in. An existing game keeps the
  values it has. A file or folder field that was not found before is looked for again, and so is one whose value
  was found (not filled in by the owner) when that file or folder is gone: it takes what is found now, or becomes
  empty, and the placement rules that used it go with it. Two exceptions: what the game is started with keeps its
  old value when nothing is found (the health check then names it), and the tables folder is never changed. A drive
  that is not connected does not count as gone. A found value also follows the game while the old place is still
  there (a newer version with its settings in another folder), but only by the sources that start from another
  field (`%Program%\..\prefs`, a value in `%Settings%`): when they lead to another place that exists, the value
  moves to it. A value from the registry or a log stays while its place is there, so a second install of the game
  never takes over. The default alone never moves a value, and the same place written another way (`/` for `\`,
  letter case) is the same value. An empty text field is the owner's choice; a text that was found
  (`-PrefPath` for a prefs folder next to the program) is found again when one of those values changed.
- `"helpers"` are programs that run with the game when they are on the PC, such as DOFLinx with Pinball FX. They are
  written like a list's own programs, with fields in them (`"target": "%DofLinx%"`). A list gets each one once, when its
  fields have a value and the list does not already run that program. One the owner removed does not come back, and
  one they set up themselves, for the game or for some of its tables, is left alone. When the program moves, the entry
  added here follows it.
- A placement rule can have `"ifExists"`: a path that must be there for the rule to count. The first rule whose
  pattern matches and whose condition holds wins. Older versions take the first rule whose pattern matches, so put
  the rules with a condition first and make sure the first one is what older versions should do. A rule into a field
  that has no value is left out, and the companion asks where such files go.
- A list follows its profile's placement rules until its owner changes them. `"placementWas"` lists rule sets
  published before, so that lists made by versions up to 0.9.55 (which kept no record of the rules they took) follow
  too. When you change published rules, add the old set there.

### Playlists that come with a game

A profile can bring playlists: `profiles/<game>/playlists/<id>.multiball-playlist.json`, in the format the companion
exports. The file name is the playlist's id (lower-case letters, digits and `-`); never rename a published one, or
cabinets get it a second time. The bundle carries them as the profile's `"playlists"`.

```json
{
  "multiballPlaylist": 1,
  "name": "Williams",
  "off": true,
  "games": [
    { "name": "Medieval Madness", "manufacturer": "Williams", "year": 1997 },
    { "name": "FunHouse", "manufacturer": "Williams", "year": 1990, "code": "3" }
  ]
}
```

- Where the game's tables are codes, name each table by its `"code"` (it must be in `tables.json`) and write its name
  too. Where they are files, give name, maker and year; a cabinet then gets the tables it has under those names.
- `"off": true` means a new game gets the playlist turned off. `"color"` and `"inAttract"` are how it starts out.
- On a cabinet it is an ordinary playlist with the id `profile:<list>:<id>`. Its name and tables follow the profile;
  on or off, colour, attract mode and start here are the owner's.
- A game made from the profile gets the playlists as the profile says. A game the cabinet already had gets new ones
  turned off, and not at all where it has a playlist of that name. Each is offered once: one the owner deleted does
  not come back.
- To change a playlist, change its file. Removing the file leaves the playlist on cabinets that have it.

### Tables and corrections

An installed copy adds the tables its list lacks and otherwise leaves a list's games alone. To correct an entry that
was published wrong, change it and add what it said before under `"was"`, with only the wrong values:

```json
{ "code": "201", "name": "Diner", "manufacturer": "Williams", "year": 1990, "was": [ { "code": "1201", "year": 2026 } ] }
```

A game that still has a wrong value takes the right one; a value its owner changed stays. A `"was"` maker of `""` or
year of `0` means there was none. Versions up to 0.9.53 do not know `"was"`: they ignore it, and add a table whose
code changed as a second one next to the old. A version that knows `"was"` makes the two one again, so publish a
changed code only once that version is out.
