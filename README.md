# Multiball Launcher

A frontend for virtual pinball cabinets and desktop PCs.

Pick a table on the wheel and play. When you quit the game you are back on the wheel. Tables, playlists and settings
are managed from your phone or any computer on your network.

- **Any game:** Visual Pinball X, Pinball FX, Pinball FX Classic and Pinball FX Midnight are built in. Anything else
  (another emulator, a Steam game, any program) can be added too.
- **Managed from your phone or computer:** add and update tables, make playlists, see what is running. Pair a device
  by scanning a code on the cabinet.
- **Pictures:** it can take its own pictures of each table's playfield, backglass and DMD while you play.
- **Updates:** it updates itself while the wheel sits idle. Nothing to do.
- **Stays out of the way:** it uses no CPU or graphics memory while a game runs, and restarts itself if anything
  goes wrong.

### [Download Multiball Launcher for Windows](https://github.com/skylerkingdev/multiball-launcher/releases/latest/download/MultiballLauncherSetup.exe)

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
