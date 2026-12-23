# Multiball Launcher

A virtual pinball frontend for Windows. It starts Visual Pinball X (VPX), Pinball FX and any other game, on a cabinet
or a desktop PC.

Pick a table and play. Quit the game and you are back on the wheel.

### [Download Multiball Launcher for Windows](https://github.com/skylerkingdev/multiball-launcher/releases/latest/download/MultiballLauncherSetup.exe)

![The three screens of a cabinet: the wheel over the selected table's playfield picture, and that table's backglass and score display pictures](docs/images/cabinet.jpg)

*A cabinet's three screens: the wheel on the playfield, the selected table's backglass and score display on the other two.
Shown: Attack from Mars (Bally, 1995) in Visual Pinball X.*

## Why

Most pinball frontends are built around one emulator and take a weekend of databases, scripts and media packs before
the first game. Multiball Launcher is the opposite: install it, add a game, play. It does a few things and does them
reliably.

- **Fast.** The wheel is up seconds after Windows signs in, and the game starts the moment you pick a table.
- **Out of the way.** While you play, it frees its graphics memory and sleeps. Games in exclusive full screen get
  their screens to themselves; when the game closes, the wheel, backglass and score display come back where they were.
- **Cabinet controls.** Flippers, magna saves, Start and Exit run everything, from a keyboard encoder or a gamepad.
  Restart or shut down the cabinet from the wheel.
- **Any game.** Visual Pinball X, Pinball FX, Pinball FX Classic and Pinball FX Midnight are built in. Anything else
  (another emulator, a Steam game, any program) can be added.
- **Playlists that fill themselves.** Every game gets Favorites, Recently played and Most played, kept up to date as
  you play. Make your own playlists too.
- **Managed from your phone or computer.** Add games, hide tables, arrange the cabinet's menus and see what is
  running, from any browser on your network.
- **File transfer built in.** Send a table, its ROM and backglass, or a zip of all of them, from your phone or
  computer. Each file goes where its game expects it; updating a table keeps its plays and playlists, and replaced
  files go to an archive you can restore from.
- **Pictures taken for you.** It takes each table's playfield, backglass and score display pictures while you play.
- **Looks after itself.** It updates while the wheel is idle and goes back if an update fails, puts the screens back
  when Windows moves them, and restarts after a crash. Anything it cannot fix is listed under Problems.

## Install

1. Run `MultiballLauncherSetup.exe`. If Windows warns about it (*Windows protected your PC*), choose
   **More info → Run anyway**. Windows then asks once whether phones and other computers may connect: say yes.

   On Windows 11 with **Smart App Control** on, the setup is blocked instead and there is no *Run anyway*: Multiball
   Launcher is a free hobby project and is not code-signed. It runs only with Smart App Control off (**Windows
   Security → App & browser control → Smart App Control settings**). On some versions of Windows 11 it cannot be
   turned back on without reinstalling Windows, so decide before you switch it off.
2. Open **Multiball Launcher (cabinet)** or **Multiball Launcher (desktop)** from the Start menu. Cabinet fills the
   playfield, backglass and score display screens and can start with Windows; desktop is a window.
3. The wheel shows an address. Open it on a phone or computer on the same network (in desktop mode, click it), pair
   with the code from **System → Pair a phone or computer**, and add your games.

To uninstall, use **Settings → Apps** in Windows. Your tables, pictures and settings are kept.

## Controls

| Button | Keyboard | Gamepad | On the wheel |
|---|---|---|---|
| Flippers | Left/Right Shift | LT / RT, D-pad | previous / next table |
| Magna saves | Left/Right Ctrl | LB / RB | previous / next letter |
| Start | Enter, 1 | A, Start | play; **hold**: options and favorites |
| Exit | Esc | B, Back | back; **hold**: System menu |

Hold Exit for a second to close a game (Back on a gamepad, a little longer). Change any button in
System → Settings → Controls, or in the companion.

More: [Using Multiball Launcher](docs/USING.md).

## Competitions with friends

[PinBot](https://github.com/skylerkingdev/PinBot) runs high-score competitions in your Discord server and reads the
scores from your Visual Pinball X tables by itself. When it is set up on the same PC, the wheel shows it:

![The wheel with PinBot, three times: a weekly competition's standings over the table's picture, starting a challenge from a table's options, and the final standings after a challenge has ended](docs/images/competitions.jpg)

- **See how you stand.** Tables with a competition have PinBot's face on their wheel and their own playlist. The
  picture shows the best scores, your place and the time left, and your new place after each game.
- **Start a challenge from the wheel.** Hold Start on a table and pick how long it runs. PinBot posts it in Discord, and
  everyone can play.
- **See who won.** The final standings stay on the table for a day.

There is nothing to turn on. PinBot is a separate project, and neither one needs the other: without it, none of this
appears. More: [Competitions](docs/USING.md#competitions-pinbot).

## Requirements

- Windows 10 or 11, 64-bit.
- The games themselves, installed as usual. Visual Pinball X needs version 10.9 or later.
- For the companion: a phone or computer on the same network.

## Development

Requires Windows and the .NET 10 SDK. See [Development](docs/DEVELOPMENT.md) and
[The Discord bot](docs/DISCORD-BOT.md). Issues and pull requests are welcome.

## License

MIT: see [LICENSE](LICENSE). The download also contains other software (the .NET runtime, SkiaSharp, SDL and more),
each part under its own licence: see [Third-party notices](NOTICE.md). An installed copy has both as `LICENSE.txt` and
`THIRD-PARTY-NOTICES.txt` in its program folder.
