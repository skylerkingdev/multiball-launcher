# Tables and playlists: design

Status (2026-12-20): design only, nothing built. For players, see [Using Multiball Launcher](USING.md) once it ships.

Seven refinements to how Multiball Launcher finds tables, keeps track of them and shares playlists. Each one has to
make Multiball more reliable or easier to use in the long run. They come before, and stand without, a private table
sync between friends' cabinets that is planned as a PinBot feature. Multiball does not know about that sync: it only
notices files that appear, change or move, whoever put them there.

## Rules

- **Multiball does not care how a cabinet is set up.** VPX 10.8, 10.9 or any folder layout of the owner's choosing
  all work. Game profiles describe a game; the core code knows nothing about any one game.
- **It sets itself up.** Built-in profiles find their game as far as they can, the way PinBot's agent finds VPX. A
  setting only overrides what was found, and the companion shows what was found.
- **It follows what is there.** Where a table's files go, and whether a new table gets a folder of its own, follow
  how the owner's existing tables are laid out, never one fixed layout.
- **Nothing that works today breaks.** Existing libraries, playlists and exported playlist files keep working without
  a migration.

## 1. Find tables again when the wheel comes back

Today the tables folders are scanned at startup and after changes made from the companion (Program.cs, Companion.cs,
Setup.cs). A table copied in by hand, or by any other program, while the wheel runs shows only after a restart.

- Scan again **when a game ends and the wheel comes back** (`OnLaunchEnded`, which already calls `Refresh`), and when
  the wheel has been idle for a while (the same idle moment updates use). No folder watching and no background thread.
- Make the scan cheap enough to run that often: look up games in a dictionary by id instead of searching the whole
  list for every file (today about files × games comparisons), and rebuild the menus only when something was added,
  went missing or came back.
- `GetGame` compares ids case-sensitively while the scan ignores case: make both ignore case, as Windows paths do.

## 2. Follow tables that move

A game's id is its list and its table file's full path. A table renamed or moved outside Multiball today becomes a new
game, and the old one is marked Missing with its plays, favorites, playlist places and pictures.
`Library.MoveToFile` already carries all of those to a new file, but only file transfer calls it.

- After a scan, pair each game that went missing with a game that just appeared in the same list, and move it with
  `MoveToFile`, when exactly one pairing fits:
  1. the same table file name in another folder (a folder renamed or moved, or the whole tables folder moved to
     another drive); or
  2. the only table that left a folder and the only one that arrived in it (a file renamed, e.g. a new version).
- Anything ambiguous is left as today (one new game, one Missing), never guessed.
- This also covers moving a whole tables folder, which is why game ids stay full paths (see
  [Left out](#left-out)).

## 3. Playlist files in the tables folder

A playlist can already be exported to a `.multiball-playlist.json` file (PlaylistTransfer.cs). The file names each
table by file name, name, maker and year, never by this cabinet's ids or paths, and import matches it to the
cabinet's own tables. That is exactly what a shared playlist needs.

- **A playlist file found in a list's folder is a playlist on the wheel**, matched to the tables each time it is read,
  with the matching import already uses (file name, else name and year, else name). Tables the cabinet doesn't have
  are skipped. The scan of item 1 finds the files, so a file that arrives, changes or goes away shows on the wheel
  the next time the wheel comes back.
- **It is read-only on the cabinet.** Its own settings stay the cabinet's: **On the cabinet**, **Start here** and
  colour are kept per cabinet in the library by the playlist's id. **Make a copy** turns it into an ordinary playlist
  to edit.
- **The file gets an id** (optional, so older files still read), so a renamed playlist keeps its place and settings
  instead of showing as a new one. A file without one takes its id from the file name.
- **Making one:** a playlist's **Put in the tables folder** switch writes its file into the list's first folder, and
  keeps it up to date as the playlist changes; switching it off removes the file. That cabinet keeps editing it as an
  ordinary playlist and doesn't show the file a second time (same id).
- **Import becomes file transfer:** sending a playlist file from the companion places it in the tables folder like
  any other file (a placement rule), where item 3 picks it up. The separate import step, and its "(imported)" copies,
  go away. Export as a download stays.
- Playlists made on the cabinet stay where they are, in the library, and are never written anywhere unless the switch
  is on.

## 4. Playlists that come with a game profile

Profiles can't carry playlists today. Built-in playlists make a new cabinet useful from the first start.

- A profile can hold playlist files (`profiles/<game>/playlists/*.multiball-playlist.json`), in the same format, read
  by the same code as item 3. They are signed and delivered with the profiles, and updated with them (by id), the same
  way as the Pinball FX table lists.
- Entries can name a table by its **code** (Pinball FX family) as well as by name, maker and year.
- A file can say it starts **off**: present in the companion, not on the cabinet until turned on. Whatever the owner
  turns on or off stays as they set it through later updates.
- To start with, taken from the maintainer's cabinet as it is today (playlists made later are never shipped):

  | Game | Playlists | On the cabinet |
  |---|---|---|
  | Pinball FX | Originals, Williams | on |
  | Pinball FX Classic | Originals, Williams, Exclusives | on |
  | Pinball FX Midnight | none: it opens straight to its tables | |
  | Visual Pinball X | DMD, EM, SS | off |

## 5. VPX without a fixed layout

Nothing in the core code assumes VPX 10.9; the VPX profile does: `C:\vPinball\VisualPinball` defaults, a fixed list of
program paths, and placement into `{GameFolder}\pinmame\roms|nvram|altcolor`. File transfer also always gives a new
table a folder of its own (Setup.cs), and `{GameFolder}` is empty for a table that sits in a shared folder, as on 10.8.

- **A table's own files go next to the table** (`.directb2s`, `.vbs`, `.ini`...), whatever folder that is.
- **A new table gets a folder of its own only if the list's tables already have one each**; in a flat folder it goes
  next to the others.
- **ROM, NVRAM and colour files go where that table's PinMAME looks for them**: a placement target becomes a list of
  candidates, the first that applies wins. For VPX: the table's own `pinmame\roms` if that table has a `pinmame`
  folder (10.9), else the ROM folder PinMAME is set to use (found as in item 6), else the owner is asked.
- The profile's description stops naming 10.9.

## 6. Find the game by itself

Today a profile's defaults are fixed paths, rebased into a Steam library when the game is a Steam game (Profiles.cs,
Steam.cs), and checked against a fixed `detect` list. PinBot's agent finds VPX far more reliably
(PinBot `Discovery/Installations.cs`, `VpxSetups.cs`); its ways become **data a profile can use**, not VPX code in
Multiball:

| Source in a profile | Finds | PinBot does it in |
|---|---|---|
| a COM class's server (`VPinMAME.Controller`) | VPinMAME's folder, and VPX beside it | Installations.cs |
| a registry value (`Visual PinMame\globals` `rompath`, `nvram_directory`) | PinMAME's ROM and NVRAM folders | Installations.cs, VpxSetups.cs |
| a registry value or ini key (`VP10\RecentDir` `LoadDir`, `VPinballX.ini`) | the folder VPX last opened tables from | Installations.cs |
| Start menu and desktop shortcuts to a program | the program, with its arguments (`-PrefPath`) | VpxSetups.cs |
| fixed paths (today's `detect`), on every fixed drive | a last guess | Installations.cs |

- Each field tries its sources in order and takes the first that exists. The companion shows where each value came
  from ("found in VPinMAME's settings"), and the owner can point it anywhere else.
- The VPX profile uses these for the program, the tables folder and a new ROM folder field used by item 5. The
  Pinball FX profiles keep using Steam.
- PinBot and Multiball should find the same folders on the same cabinet: the cases they must agree on are written
  down once and tested in both.

## 7. Order of work

Each step ships on its own:

1. Item 1 (scan when the wheel comes back, the faster scan, the case fix).
2. Item 2 (follow moves).
3. Items 5 and 6 (VPX without a fixed layout, detection).
4. Item 3 (playlist files in the tables folder).
5. Item 4 (profile playlists), with the defaults for the three Pinball FX games and the VPX starter set.

Profile and playlist files gain only optional fields, so an older Multiball ignores what it doesn't know. The library
gains per-cabinet settings for file playlists as optional fields, without a schema change.

## Left out

- **Game ids relative to the tables folder.** They would keep a game when its folder moves, but item 2 already does
  that for moves, renames and a moved tables folder, while relative ids would need a one-time conversion of every
  cabinet's library, stats and picture folders. Reconsider only if item 2 turns out not to be enough.
- **A "New tables" playlist.** Nice, not needed for reliability. Reconsider once tables arrive by sync and owners ask
  what's new.

## Open questions

- How long should the wheel be idle before it scans (item 1)? Two minutes, as for updates, is the starting point.
