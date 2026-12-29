# Using Multiball Launcher

## The wheel

Choose a game (Visual Pinball X, Pinball FX…), then a playlist, then a table. A game with nothing to choose opens its
wheel directly. After a while without input the wheel fades away and leaves the table's playfield picture; any button
brings it back. With nothing pressed for longer, attract mode shows the tables one after another; a menu left open
closes first.

Hold **Start** on a table for its options: other ways to play it (if its game has any), favorite, reset its pictures.
A table with a competition also has the challenge options below.
Hold **Exit** for the System menu:

- **Volume**
- **Pictures:** take pictures for every table on the open wheel, one after another. Exit stops the run; tables that
  got no pictures are listed under Problems.
- **Status and upkeep:** version, the companion's address, updates, the health check, a report to send when
  something is wrong.
- **Settings:** **Screens** (cabinet mode), **Controls** (which keys and buttons do what, how games are closed, the
  Take pictures key), and **Let phones connect** when the Windows Firewall is blocking the companion.
- **Pair a phone or computer:** shows a code and a QR code to scan. **Open in browser** opens the companion on this PC.
- **Power:** restart or shut down the PC, restart Multiball Launcher, or exit it.

## Competitions (PinBot)

[PinBot](https://github.com/skylerkingdev/PinBot) runs high-score competitions in a Discord server. When it is set up on
the same PC, the wheel shows them. Without it, none of this appears. There is nothing to turn on.

- **Competitions** is a playlist under Visual Pinball X with every table that has a competition now. It goes away when
  none is running.
- Those tables have PinBot's face on their wheel. Their picture shows how long is left and everyone's best score. Yours are
  highlighted, and a long list scrolls by itself. After a game it shows your new place, a few seconds after the wheel
  is back.
- When a competition is over, the picture shows its final standings for a day.
- The companion has a **PinBot** page with the same standings, to look at from your phone.
- Tables you can start a challenge on say **Competition eligible** under their wheel. Hold **Start** on one and choose
  **Start a challenge**, for an hour up to a week. PinBot posts it in
  Discord, and everyone can play. **End your challenge** ends one you started.
- If PinBot is not running when the wheel opens, it is started. So you can keep it from starting with Windows (Task
  Manager → Startup apps) and still have your scores count.

## Controls

Keyboards, the keyboard encoders most cabinets use and gamepads all work at the same time. The hints at the bottom of
the screen follow whatever you pressed last.

| Button | Keyboard | Gamepad | Wheel | Menus |
|---|---|---|---|---|
| Flippers | Left/Right Shift, Left/Right arrows | LT / RT, D-pad left/right | previous / next table | move |
| Up / Down | Up/Down arrows | D-pad up/down | previous / next letter | move |
| Magna saves | Left/Right Ctrl, Page Up/Down | LB / RB | previous / next letter | other game |
| Start | Enter, 1 | A, Start | play; **hold**: options | choose |
| Exit | Esc, Backspace | B, Back | back; **hold**: System menu | back |
| Menu | | | System menu | close the menus |

System → Settings → Controls adds or removes keys and buttons for each one, or puts the originals back.

**Closing a game:** hold Exit (Esc, or a key you added to Exit) for a second; the game is asked to close. Hold it 3
more seconds to end it at once. A short tap goes to the game, since many games use Esc for their own menu. Controls
can change this to a tap. Backspace backs out of menus but does not close games. Exit also works while a game is
still starting, to cancel it.

To close a game with a gamepad or a controller board, hold Back for 1.5 seconds (newer Xbox controllers call it View), or
the button you added to Exit. B is left to the game. **Gamepad closes games** in Controls turns this off.

**Mouse (desktop mode):** click a menu row to choose it. Click the middle table to play it (hold for its options),
or another table to move to it. Scroll to move, right-click to go back, hold right-click for the System menu.

## Screens

In cabinet mode the biggest screen is the playfield, the next the backglass, then the score display. Multiball Launcher
remembers each screen by its monitor, so the roles stay put when Windows renumbers or moves them. To change them,
open System → Settings → **Screens** (or Cabinet → Screens in the companion):

- Choose the monitor for each role. Picking one that another role uses swaps the two. Multiball Launcher restarts.
- **Turn the wheel** until it reads upright on the playfield.
- **Show which screen is which** puts each screen's name on it for a few seconds.
- **Put back resolution and refresh rate** (on by default): when Windows or a game changes a screen, it is set back.
  Turn it off if you change them yourself, or use **Remember the screens' settings** after changing them.
- **Find the screens again** starts over from the biggest screen.

At startup Multiball Launcher waits up to a minute for screens that are still off (a TV waking up, for example),
then starts on the screens it has. When a missing screen turns on, it restarts and uses it.

## The companion

Open the address shown in Status and upkeep (for example `http://192.168.1.20:8642`) on a phone or computer on the
same network, and pair it with the code from System → Pair a phone or computer. Pair as many devices as you like;
remove them under Cabinet → Paired devices. A device that is not used for 90 days the cabinet is on drops off the
list by itself, and pairs again with a new code.

If phones cannot connect, the Windows Firewall is likely blocking it: System → Settings → **Let phones connect** asks
Windows to allow it. If port 8642 is taken by another program, the companion uses the next free one and the address
changes; Problems says so.

In the companion, **Games** are the programs (Visual Pinball X, Pinball FX…) and **Tables** are what you play in them.

- **Tables:** search, favorite, hide, test launch. For a Visual Pinball table, **About this table** shows the version,
  authors and date in the file you have, and what the Virtual Pinball Spreadsheet lists for that game when it is
  found there. Look there before you update a table. When a higher version than yours is listed, the
  table is marked **maybe newer**, and a filter above the tables shows only those. Authors do not always change the number in the file, so you may
  have it already: open the table and press **I have this one**, and it stays away until another version is listed.
  Nothing is downloaded or changed for you.
- **Playlists:** make playlists, change them and put them in order. A playlist can be exported to a file and imported on
  another cabinet. Turn on **Start here** on a playlist to have its game's menu open with that playlist selected, in
  place of All games. Turn **On the cabinet** off to keep a playlist without showing it on the cabinet.
- **Games:** add a game, how each game starts, and **On the cabinet**: how the menus on the cabinet look.
- **PinBot:** the competitions that run now, how long is left and the standings. It is only there when PinBot is on the
  same PC.
- **Problems:** the health check and anything that needs a look. Each problem says what to do next. When table files
  are missing (you took them out of the tables folder), it names the tables, and you can look at them or remove them
  from the library from there. A table you only move or rename is followed, with its plays, playlists and pictures.
- **Cabinet:** what is running, pictures, controls, starting with Windows, updates, paired devices, the archive.

## Sharing playlists

A playlist can live as a file in a game's tables folder. Every cabinet that has that folder (a shared drive, or a
copy of it) then shows the playlist, with the tables it has.

- **Save to the tables folder** (Playlists → a playlist) writes the playlist's file there. After changing the playlist,
  save it again to update the file.
- A playlist file found in a tables folder shows as a playlist of that game the next time a game ends, or within two
  minutes while the wheel is showing and not in use. Tables the cabinet does not have are left out. When the file changes,
  the playlist follows; when the file is removed, the playlist goes.
- Such a playlist cannot be changed in the companion, because its name and tables come from the file. You can still
  turn it off, give it a color, add it to attract mode or make it the one its game starts on. **Make a copy** gives
  you one of your own to change.
- Some playlists **come with a game**: Originals and Williams for Pinball FX, and Originals, Williams and Exclusives
  for Pinball FX Classic. Visual Pinball X brings DMD, EM and SS, turned off until you turn them on under Settings;
  they hold the tables you have under their usual names. On a cabinet that had the game before these arrived, they
  all start turned off, and one is left out where you already have a playlist of that name. Their name and tables
  are kept up to date for you, so they cannot be changed; **Make a copy** to get one you can change. If you delete
  one, it does not come back. A playlist file of the same name in the tables folder takes the place of one of these
  that is still turned off, so you do not see the same playlist twice.
- **Export** and **Import a playlist** still work for everything else: games without a tables folder (the Pinball FX
  versions) and playlists across games.

## Adding a game

On a new cabinet, the companion's Tables page shows the games it found on this PC, each with an **Add** button, and
**Add all** when there are several. Add a game offers **Add all** too. A game that was not found is added one at a
time, by telling where it is.

Games → **Add a game**. Pick Visual Pinball X or a Pinball FX version, and Multiball Launcher fills in the rest. For
anything else, choose **Something else**: the program, its arguments, and its entries (just the program, every file
in a folder, or a list you type).

- **Visual Pinball X** is set up for you from version 10.9 on. Tables can be in folders of their own or all in one
  folder. Its program, tables folder and PinMAME's folders are looked up for you; the form says where each was
  found, and you can point any of them somewhere else. The program is found from the program Windows opens `.vpx`
  files with, or from VPX's own log once VPX has run. Only when neither is there does the form ask you where it is.
- A folder that was found for you is looked for again if it is ever removed or moved. A folder you chose yourself is
  left as you set it.
- The tables folder is the one VPX itself is set to (Table folders in VPX's settings), read from VPX's own
  settings file. If VPX's settings names several folders, the first one is taken. Before you add it, the page says
  how many tables that folder holds.
- A PinMAME folder that all tables share is the one VPX is set to (PinMAME Folder in VPX's settings). When VPX names
  none, the folders of an installed PinMAME are used, as VPX does.
- If there is a `prefs` folder with a `VPinballX.ini` next to the VPX program, Multiball Launcher reads that one and
  starts VPX with it (`-PrefPath`), so tables start with the same settings. Clear Extra arguments if VPX should use
  its usual settings instead.
- **Pinball FX** versions are found in any Steam library folder. Every table is listed, including ones you do not
  own; hide those in Tables.
- **DOFLinx** (lights and solenoids in Pinball FX) is found if you have it, and starts and closes with Pinball FX,
  Pinball FX Classic and Pinball FX Midnight. If you already set it up there yourself, nothing changes. To stop it,
  clear it under Games → the game → **Programs**. DOFLinx's own settings stay yours. For Pinball FX Classic it must be
  version 9.15 or newer, with `Pinball FX Classic` on the `PROCESSES=` line of its `DOFLinx.ini`.
- **Something else** started through a link, a shortcut or a batch file (`steam://…`, `.lnk`, `.url`, `.bat`) needs
  the name of the program it starts, in **Process to watch**. Otherwise Multiball Launcher cannot tell when the game
  ends.

## Adding and updating tables

Tables → **Add a table**: choose the game, then drop the table and its extras (backglass, ROM, sounds), or a zip with
all of them. Each file goes where that game keeps it. Big uploads pick up where they left off if the connection drops.

A new table is filed the way your other tables are. When most tables of the game have a folder of their own, it gets
one too; otherwise it goes next to the others. For Visual Pinball X, a ROM, its saves and its colors go in the table's
own `pinmame` folder when your tables have one, else in PinMAME's folders. When neither is there, the companion asks
once where they go.

To update a table, open it and use **Add files** with the new version:

- The old table file goes to the archive, and the table keeps its plays, favorites and playlists. Its backglass
  and other files with its name get the new name; the ones with the old name go to the archive too.
- A script beside the table (`.vbs`) goes to the archive with the old version. Visual Pinball would run it instead of
  the script inside the new one. If you changed that script yourself, make the change again in the new version.
- **Take new pictures** (on by default) retakes its pictures the next time it is played. The old pictures go to the
  archive.
- When the new file has another name, **Replace** (on by default) can be turned off. The new version then becomes a
  table of its own, and the old one stays.

Nothing is deleted outright: replaced and removed files go to the archive (Cabinet → Archive) and can be put back.
The archive only gets smaller when you delete from it or empty it there.
Removing a table takes its whole folder only when nothing else is in it: no other table and no playlist file. In a
folder it shares, only the files named exactly like the table go.

You can also copy tables into a game's tables folder yourself, while Multiball Launcher runs:

- New tables show on the wheel the next time a game ends. While the wheel is showing and nobody uses it, it also
  looks for new tables every two minutes, so tables copied in from another PC appear by themselves.
- A table you move to another folder keeps its plays, favorites, playlists and pictures. So does a new version you
  put in the same folder in place of the old one, when its file name starts with the same table name.
- When it is not clear which table a file is, nothing is guessed: the old table is kept as missing, and the file
  shows as a new table.
- Tables on a drive that is off or asleep are left as they are.

## Pictures

Multiball Launcher can take pictures of each table's playfield, backglass and score display while it is played, and shows them
on the wheel. Turn this on per game in the companion's Games tab. Pictures are taken in cabinet mode only.

To take them yourself, hold the **Take pictures** button for 3 seconds during a game, at a moment the table looks right.
You hear a camera shutter when the pictures are taken, or two low tones when the screens had nothing to keep. It is the
coin button (the 5 key) until you choose another key or controller button in Controls (on the cabinet or in the
companion). A short press is still just a coin, and a long one may add a credit. Do not pick Start: holding it restarts
many games.

Tables without pictures show a plain card with their name.

## Updates

Multiball Launcher checks for updates every few hours and installs them while the wheel sits idle. A new version is
installed only after it has been out for 2 days, unless you choose **Early** in the companion (Cabinet → Starting and
updates). If a new version does not start properly, it goes back to the one before by itself.

Game profiles (new Pinball FX tables, for example) update the same way.

## Cabinet and desktop mode

The Start menu has a shortcut for each. Cabinet mode fills the playfield, backglass and score display screens and can start with
Windows. Desktop mode is a window. Both can restart or shut down the PC from the Power menu.

## Where things are kept

Everything is in `%LOCALAPPDATA%\Multiball`: the program in `app\`, table pictures in `captures\`, the archive in
`archive\`, logs in `logs\`, and the library and settings beside them. Uninstalling (Settings → Apps) removes `app\`
and the shortcuts and says where the rest is. A new install picks it up; delete the folder to remove it too.

To move to a new PC, copy that folder to the same place there (without `app\`) and install Multiball Launcher. If
the tables are in another folder on the new PC, set it in the companion (Games → the game → How it starts). Tables
are matched by file name, so plays, favorites, playlists and pictures stay with them.

## When something goes wrong

- Anything that needs you shows as **!** on the wheel, is listed under **Problems** in the companion, and the first one
  is shown once at startup: a missing screen, a game program that moved, a settings file that could not be read (it
  is set aside and its last good copy used), a full disk.
- System → Status and upkeep → **Health check** runs the checks again.
- A game that fails to start 3 times in a row is hidden; Status and upkeep lists it.
- **Make a report** saves a zip of the logs and settings to the desktop. The companion has it too (Cabinet →
  Download a report). Attach it to an issue at <https://github.com/skylerkingdev/multiball-launcher/issues>.
