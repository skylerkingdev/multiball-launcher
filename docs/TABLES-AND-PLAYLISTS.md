# Tables and playlists: design

Status (2026-12-20): items 1 and 2 are built (`Library.Enumerate` and `Library.Apply`, `Rescan.cs`, `RescanTests.cs`),
items 5 and 6 (`Placement.cs`, `ProfileSync` in `Profiles.cs`, `profiles/vpx`, `LayoutTests.cs`), item 3
(`Library.Playlists.cs`, `PlaylistTransfer.cs`, `PlaylistFileTests.cs`) and item 4 (`ProfileSync.SyncPlaylists`,
`profiles/*/playlists`, `ProfilePlaylistTests.cs`). Everything here is built. Reviewed against the code once; the review's findings are worked in.
For players, see [Using Multiball Launcher](USING.md).

Six refinements to how Multiball Launcher finds tables, keeps track of them and shares playlists. Each one has to
make Multiball more reliable or easier to use in the long run. They come before, and stand without, a private table
sync between friends' cabinets that is planned as a PinBot feature. Multiball does not know about that sync: it only
notices files that appear, change or move, whoever put them there.

## Rules

- **Multiball does not care how a cabinet is set up.** Any folder layout of the owner's choosing works. The built-in
  Visual Pinball profile is for VPX 10.9 or newer. Game profiles describe a game; the core code knows nothing about
  any one game.
- **It sets itself up.** Built-in profiles find their game as far as they can. A setting only overrides what was
  found, and the companion shows what was found.
- **It follows what is there.** Where a table's files go, and whether a new table gets a folder of its own, follow
  how the owner's existing tables are laid out, never one fixed layout.
- **Nothing that works today breaks.** Existing libraries, playlists and exported playlist files keep working without
  a migration. Installed older versions also receive new profile bundles and reject a bundle they cannot parse
  (`ProfileUpdates.cs`): they skip properties they don't know, but a property that changes its type breaks them. So
  **profile and playlist files only ever gain new optional properties**; `target`, `detect` and every other existing
  property keep their type, and `multiballPlaylist` stays 1.

## 1. Find tables again when the wheel comes back

Today the tables folders are scanned at startup and after changes made from the companion. A table copied in by hand,
or by any other program, while the wheel runs shows only after a restart.

- Scan again **when a game ends and the wheel comes back**, and when the wheel has been idle for two minutes (the
  idle moment updates use). No folder watching.
- **Listing the files runs on a worker thread** (plain file IO, as staging uploads already does); the result is
  applied on the main thread, where all library access already happens. The return to the wheel never waits for a
  slow or sleeping drive. The library is saved and the menus rebuilt only when something was added, went missing or
  came back.
- Look games up in a dictionary by id (today about files × games comparisons), built with `TryAdd`.
- **Not while** a picture run (`_batch`), a test launch or file work from the companion is under way.
- **A file still being written is left for the next scan**: one modified in the last 10 seconds is skipped, so a
  half-copied table never becomes a game that fails to start.
- **A tables folder that cannot be reached marks nothing Missing.** Today every game in it would be marked; with
  scans during a session that would happen whenever a drive sleeps.
- Ids ignore case everywhere, as Windows paths do: `GetGame`, playlist membership, the stats dictionary and the
  companion's lookups (today the scan ignores case and those don't).

As built:

- The idle scan repeats: while the wheel shows and nobody uses it, the folders are listed again every two minutes, so
  tables another program copies in keep appearing on an untouched wheel. (It first ran once per quiet spell, to leave
  a sleeping drive asleep; the owner chose repeating.) Not while a game runs, a menu is open or the wheel is hidden.
  Multiball does not know whether the screens are off or asleep, so it scans then too. A scan that finds nothing
  saves and redraws nothing.
- A scan Multiball makes itself right after placing files (file transfer, the archive) does not skip new files.
- While a new file is still being written, the list's tables are not marked Missing either: that file may be where
  one of them went (item 2), and the next scan decides.
- A listing is thrown away when the library or its files changed while it was made (a scan from the companion, file
  work, a game started). The next return to the wheel looks again.

## 2. Follow tables that move

A game's id is its list and its table file's full path. A table renamed or moved outside Multiball today becomes a new
game, and the old one is marked Missing with its plays, favorites, playlist places and pictures.
`Library.MoveToFile` already carries all of those to a new file, but only file transfer calls it.

After a scan, a game that **went missing in this scan** is paired with a game **created by this scan** in the same
list, and moved with `MoveToFile`, when exactly one pairing fits:

1. the same table file name in another folder (a folder renamed or moved, or the whole tables folder moved to
   another drive); or
2. the only table that left a folder and the only one that arrived in that folder, **with the same name** as
   `Placement.ParseName` reads it, letters and digits only (a new version under another file name). Without the name,
   deleting one table from a flat folder and adding an unrelated one would hand the new table the old one's plays.

- A game that came back from Missing is never a target: `MoveToFile` removes the game that holds the new id.
  (As built, pairing happens before the new files become games, so there is never a game to remove.)
- Rule 2 counts every table that left the folder, also one that rule 1 follows elsewhere. A table that fits both
  rules with different files is left alone.
- Anything else is left as today (one new game, one Missing), never guessed.
- A game that moved keeps its place on the wheel: the ids the wheel remembers (last game, last game per menu) follow.
- This also covers moving a whole tables folder, which is why game ids stay full paths (see
  [Left out](#left-out)).

## 3. Playlist files in the tables folder

A playlist can already be exported to a `.multiball-playlist.json` file (`PlaylistTransfer.cs`). The file names each
table by file name, name, maker and year, never by this cabinet's ids or paths, and import matches it to the
cabinet's own tables. That is what a shared playlist needs.

- **A playlist file found in a list's folder is a playlist of that list on the wheel.** The list is the one whose
  folder holds the file (not the profile named inside it). It is matched to the tables at every scan with the matching
  import uses, except that a name-only match must not contradict a year. Tables the cabinet doesn't have are skipped.
  A file that arrives, changes or goes away shows the next time the wheel comes back.
- **In the library it is an ordinary playlist with a marker** saying which file it comes from. Its tables are
  re-matched at every scan; **On the cabinet**, **Start here** and colour are the cabinet's own and stay as set. It
  cannot be edited; **Make a copy** (today's import) makes one that can.
- **The file carries an id**, a GUID written when it is saved, so a renamed playlist or file keeps its place and
  settings. A file without one (exported by an older version) is known by its list and file name. An id never comes
  from the playlist's name, so two cabinets' "Williams" stay apart.
- **Making one:** a playlist's **Save to the tables folder** writes its file into the list's first folder, with the
  playlist's id. The cabinet that saved it keeps its own playlist and doesn't show the file as a second one. After
  changing the playlist, saving again updates the file. A folder that cannot be written is a message, not an error.
  (A switch that keeps the file up to date by itself is left out: it would have to write on every edit, rename and
  removal, and switching it off would delete a file other cabinets rely on.)
- **Import and export stay as they are.** Games without a tables folder (the Pinball FX family) and playlists across
  games have no folder to hold a file, so import is their way in.
- Playlists made on the cabinet stay in the library and are never written anywhere unless saved as above.

As built:

- The marker is the playlist's id. A playlist from a file has the id `file:<the file's id>`, or
  `file:<list>:<file name>` for a file without one, so an older version that saves the library cannot lose it. The
  file's path is kept next to it (`file`), and found again at every scan.
- A playlist made here that was saved or exported keeps the id written into its file (`fileId`) and, when saved,
  where the file is (`file`). A file with that id is not shown as a second playlist. Saving again goes over the same
  file, also after the playlist was renamed. If an older version saves the library in between, `fileId` is lost and
  the file shows as a second playlist until the playlist is saved again.
- Deleting a playlist that was saved leaves its file, which then shows as a playlist from a file; the companion says
  so before deleting. A playlist from a file cannot be deleted in the companion, only turned off.
- Attract mode is the cabinet's own too, like on the cabinet, start here and colour. Colour and attract mode start as
  the file has them.
- A folder that two lists share: the file is a playlist of one of them. It stays with the list it has; a new file
  goes to the list that has most of its tables, then to the one that follows the profile the file names.
- A file that is still being written (changed in the last 10 seconds), is damaged or is not a playlist file changes
  nothing; the playlist it made before stays. Two files with the same id are one playlist (the first by path).
- The files are looked for in the same pass as the tables, so not in folders the list leaves out.
- Export writes an id into its file as well, so a file exported by a version from now on keeps its place when it is
  put in a tables folder and renamed.

## 4. Playlists that come with a game profile

Profiles can't carry playlists today. Built-in playlists make a new cabinet useful from the first start.

- A profile can hold playlist files (`profiles/<game>/playlists/*.multiball-playlist.json`), in the same format, read
  by the same code as item 3. `tools` fold them into the signed profile bundle as a new optional property, and they
  update with the profiles like the Pinball FX table lists.
- Entries can name a table by its **code** (Pinball FX family) next to its name, maker and year; the name is always
  written too.
- In the library each is an ordinary playlist with the id `profile:<game>:<id>`, so whatever the owner sets (on or
  off, colour, Start here) simply stays through later updates. Removing one turns it off; it does not come back.
- **On a game added after this ships**, a profile's playlists are on or off as the profile says. **On a game a
  cabinet already has**, they arrive off, and not at all where the owner already has a playlist of that name: an
  update never changes what a cabinet's menus show.
- To start with, taken from the maintainer's cabinet as it is today (playlists made later are never shipped):

  | Game | Playlists | On the cabinet |
  |---|---|---|
  | Pinball FX | Originals, Williams | on |
  | Pinball FX Classic | Originals, Williams, Exclusives | on |
  | Pinball FX Midnight | none: it opens straight to its tables | |
  | Visual Pinball X | DMD, EM, SS | off |

  The VPX ones match by name, maker and year read from file names, so on another cabinet they hold the tables that
  cabinet has under the usual names, and may miss some.

As built:

- The id is `profile:<list>:<id>`, with the list's id rather than the profile's, so two games made from one profile
  each have their own. On most cabinets the two ids are the same.
- Their name and tables follow the profile and cannot be changed in the companion, like a playlist from a file; a
  copy can. Otherwise a profile update and the owner's changes to the tables would have to be merged. The tables are
  matched again after every scan and every profile update.
- Removing one really removes it. The list keeps the ids of the profile playlists it was offered
  (`profilePlaylists`), and none is offered twice. That list is also what tells a game the cabinet already had from
  a new one. If an older version saves the library in between, the list is lost, and a removed playlist comes back
  once, turned off.
- "A playlist of that name" means one of the same game, any letter case. A playlist across all games does not count:
  it is in another menu.
- A profile playlist cannot say Start here. On the maintainer's cabinet two of them are marked so; a new cabinet
  starts on All tables as before.
- An entry with a code matches by its code only. A playlist the profile no longer has stays on the cabinets that
  have it.
- A playlist file in the tables folder takes the place of the profile's playlist of the same name (same game, any
  letter case), whenever the file arrives: when the game is added or at any later scan. While the game has a
  playlist of that name from a file, the profile's is not added. One that is already there goes, if it is still as
  it arrived: turned off, and not the one the game starts on. One the owner turned on stays, next to the file's.
  When the file goes away, the profile's playlist comes back at the next profile sync (the next start or profile
  update), turned off, as on a new setup. One the owner deleted does not come back, and a playlist the owner made is
  never touched.

## 5. VPX without a fixed layout

Nothing in the core code assumes a layout; the VPX profile did: fixed default folders (gone since: the program and
the tables folder are found on the PC, never assumed) and placement
into `{GameFolder}\pinmame\roms|nvram|altcolor`. File transfer always gave a new table a folder of its own, and for
tables that share one folder `{GameFolder}` is that shared folder, so a ROM landed in `Tables\pinmame\roms`, where
nothing looks for it.

- **A placement rule can have a condition**: a new optional `ifExists` path. The first rule whose pattern matches and
  whose condition holds wins. Older versions ignore it and behave as today. For VPX: ROM, NVRAM and colour files go to
  the table's own `pinmame` folder if it has one, else to the PinMAME folder all tables share (item 6), else the
  owner is asked, as for any file without a rule.
- **A table's own files go next to the table** (`.directb2s`, `.vbs`, `.ini`...), as today.
- **A new table gets a folder of its own when most of the list's tables have one** (or the list is empty, as today);
  otherwise it goes next to the others.
- **A folder is a game's own only if it holds no other game of any list and no playlist file.** Removing a game
  archives its own folder whole (`RemoveGame`); with flat folders and several lists that check must be strict, and
  ignore case. In a shared folder only files named exactly like the table are the table's.
- **Existing lists follow the profile's placement rules while the owner hasn't changed them** (a hash, as recipes
  already do), and get new profile fields with their found values. Today rules are copied once, when a game is added,
  so existing cabinets would never see any of this.

As built:

- A table with a folder of its own that has no `pinmame` folder (a new table whose folder is not made yet, or one
  whose ROM comes later) is filed like the list's other tables with their own folder: when one of them has a
  `pinmame` folder, the condition holds. Without this every new table's ROM would go to the shared PinMAME folder.
- A rule into a profile field with no value (PinMAME's folder was not found) is left out of the list's rules, so
  the file has no rule and the owner is asked. An empty target would mean "leave out".
- Older versions take the first rule whose pattern matches. The VPX rules with a condition come first, so for them
  nothing changes.
- Lists made before this kept no hash of their rules. They follow the profile when their rules are a set the profile
  published before (`placementWas`, new and optional). The 0.9.11 rules, which point into a VPinMAME folder the
  owner filled in, are not in it: those lists keep their rules.
- A game's folder is also not its own when it is, or holds, a tables folder of any list.
- **Go with the profile** in the companion is left out: rules changed by hand stay the owner's, as with the launch
  setup before **Use the profile's** existed.

## 6. Find the game by itself

Today a profile's defaults are fixed paths, rebased into a Steam library for Steam games, and checked against a fixed
`detect` list. The reliable part of how PinBot's agent finds VPX becomes two kinds of **sources a profile field can
name**, in a new optional property, tried in order before the default:

| Source | Example for VPX |
|---|---|
| a registry value, read in both the 64-bit and 32-bit views | PinMAME's `rompath` and `nvram_directory` (`HKCU\Software\Freeware\Visual PinMame\globals`), which VPX uses when its settings name no PinMAME folder |
| a path relative to another field | `roms` in the PinMAME folder VPX's settings name |

- The companion shows where each value came from, and the owner can point it anywhere else.
- The VPX profile gets a ROM folder, an NVRAM folder and a colour folder field for item 5. The Pinball FX profiles
  keep using Steam.
- Not taken from PinBot: reading Start menu shortcuts and searching every drive.

As built:

- The property is `find` on a field. A found value must be on the PC (the file or folder exists); a registry value
  that lists several folders gives the first that is.
- An existing list gets the fields its profile gained, and a folder field that was not found is looked for again at
  every start. Values the list already has are never replaced.
- PinMAME has no setting for its colour folder, so that field is `altcolor` next to the ROM folder.
- Further source kinds came later: a value in the game's own settings file, the program Windows opens the game's
  files with, and the game's own log (`DEVELOPMENT.md` lists them). The VPX profile reads what VPX 10.9 or newer
  itself reads: its tables folders and its PinMAME folder from its settings file. Sources that only an older VPX
  used are gone.

## Order of work

Each step ships on its own, with its tests:

1. Item 1. Tests: an unreachable folder, a file still being written, ids that differ in case.
2. Item 2. Tests: each pairing rule, the ambiguous cases, a flat folder where one table replaces another.
3. Items 5 and 6. Tests: a bundle with the new properties parsed by the previous version's reader; placement with and
   without a `pinmame` folder; a folder that is and isn't a game's own.
4. Item 3. Tests: ids, two lists sharing a folder, a file without an id. Companion: a file playlist shown as
   read-only, **Make a copy**, **Save to the tables folder**.
5. Item 4, with the playlists above. Tests: a cabinet that already has a playlist of the same name; a removed one
   stays removed.

The library gains only optional fields, without a schema change; an older version that saves the library drops them,
and the next scan puts them back.

## Left out

- **Game ids relative to the tables folder.** Item 2 already follows moves, renames and a moved tables folder, while
  relative ids would need a one-time conversion of every cabinet's library, stats and picture folders.
- **A "New tables" playlist.** Nice, not needed for reliability.
- **A switch that keeps a playlist's file up to date by itself**, and playlist files sent through file transfer (item
  3 says why).
