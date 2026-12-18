# Multiball Launcher

A frontend for virtual pinball games.

Pick a table on the wheel and play. When you quit the game you are back on the wheel. Tables, playlists and settings
are managed from your phone or any computer on your network.

- **Any game:** Visual Pinball X, Pinball FX, Pinball FX Classic and Pinball FX Midnight are built in. Anything else
  (another emulator, a Steam game, any program) can be added too.
- **Managed from your phone or computer:** add and update tables, make playlists, see what is running. Pair a device
  by scanning a code on the cabinet.

### [Download Multiball Launcher for Windows](https://github.com/skylerkingdev/multiball-launcher/releases/latest/download/MultiballLauncherSetup.exe)

## Why

It was built for a home cabinet. The frontends out there each handled some of this, but none handled all of it, and
most were built around one emulator and assumed a dedicated cabinet. Multiball Launcher works with any game, on a
cabinet or a desktop PC, and gets rid of what kept getting in the way:

- **Setup that takes a weekend.** Databases, scripts and media packs to configure before anything works. Here you add
  a game, drop in tables and play.
- **Windows in the wrong place.** Games opening behind the frontend, the mouse pointer on screen, a backglass left up
  after a game. Each game starts in front, the pointer stays hidden, and the wheel comes back when the game closes.
- **Hunting for media.** Wheel images and backglass and DMD videos to find for every table. Multiball Launcher takes
  its own pictures from the table while you play.
- **Copying files by hand.** Tables, ROMs and backglasses each in their own folder. The companion puts each file where
  its game expects it, and keeps replaced files in an archive.
- **Upkeep.** Updates to install, and screens and settings that change after a Windows update. It updates itself
  while the wheel is idle, its health check puts screens and settings back, and it restarts itself if it crashes.
- **A frontend that slows games down.** While a game runs it uses no CPU or graphics memory.

## Install

1. Run `MultiballLauncherSetup.exe`. If Windows warns about it (*Windows protected your PC*), choose
   **More info → Run anyway**. No admin rights are needed.
2. Open **Multiball Launcher (cabinet)** or **Multiball Launcher (desktop)** from the Start menu. Cabinet fills the
   playfield, backglass and DMD screens; desktop is a window.
3. With no games yet, the wheel shows an address. Open it on a phone or computer on the same network, pair with the
   code shown on the cabinet, and add your games.

To uninstall, use **Settings → Apps** in Windows. Your tables, pictures and settings are kept.

## Using it

| Button | Keyboard | Gamepad | On the wheel |
|---|---|---|---|
| Flippers | Left/Right Shift | D-pad left/right | previous / next table |
| Magna saves | Left/Right Ctrl | LB / RB | previous / next letter |
| Start | Enter, 1 | A | play; **hold**: options and favorites |
| Exit | Esc | B | back; **hold**: System menu |

- **Closing a game:** hold Exit (Esc) for a second.
- **Pictures:** press the Take pictures key during a game (media *next track* until you set your own in Controls).
- **Your own buttons:** System → Controls, or Cabinet → Controls in the companion.

More: [Using Multiball Launcher](docs/USING.md) (the companion, adding and updating tables, updates, all controls).

## Requirements

- Windows 10 or 11, 64-bit.
- The games themselves (Visual Pinball X, Pinball FX…), installed as usual.
- For the companion: a phone or computer on the same home network.

## Development

Requires Windows and the .NET 10 SDK. See [Development](docs/DEVELOPMENT.md) and
[The Discord bot](docs/DISCORD-BOT.md). Issues and pull requests are welcome.

## License

MIT.
