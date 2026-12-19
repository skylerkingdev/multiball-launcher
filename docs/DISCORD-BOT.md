# The Discord bot

A small bot for a Discord server where Multiball Launcher is shared:

- `/multiball get` replies with the download link and how to install.
- It posts each new release once, with what changed, in one info channel.
- It posts new games and tables from the game profiles in the same channel.

Server managers set the channel with `/multiball-admin channel`.

The bot has no gateway connection or database: Discord calls its `/interactions` address, and it keeps a small state
file. It runs in Docker next to a Tailscale container that gives it a public HTTPS address without opening router
ports. The image is built by GitHub Actions (`ghcr.io/skylerkingdev/multiball-bot`).

## Set it up

1. In the [Discord developer portal](https://discord.com/developers/applications), create an application and add a
   bot. Note the Application ID, the Public Key and the bot token.
2. On a NAS or any always-on Docker host, copy `deploy/bot`, copy `.env.example` to `.env` and fill it in. Then
   `docker compose up -d` (on Synology: Container Manager → Project → Create).
3. In the developer portal, set the **Interactions Endpoint URL** to
   `https://multiball-bot.<your tailnet>.ts.net/interactions`. It saves only once the bot is running and reachable.
4. Invite the bot with the `bot` and `applications.commands` scopes and the View Channel, Send Messages and Read
   Message History permissions, then run `/multiball-admin channel` in your server.

The first time a channel is chosen, the bot posts a "How Multiball Launcher works" card there. It keeps that one
message up to date: when a new version of the bot words the card differently, it edits the message instead of
posting again. A card it cannot find (deleted, or posted by an older bot in a channel where it lacks Read Message
History) is posted once more; delete the old one by hand then.

**Updates are automatic.** The project's `updater` container checks the bot's image every 15 minutes
(`BOT_UPDATE_INTERVAL_MINUTES` in `.env`, at least 5). GitHub builds a new image on each change to the bot on `main`,
so a change reaches the bot within about 15 minutes of that build. When the image changed, the updater removes the bot
container and creates it again from the new image (a few seconds offline), then removes the bot's older unused images;
Tailscale keeps running. It removes and creates rather than recreating in place so that Synology's Container Manager
does not keep a stale container name (below). A bot you stopped yourself is
left stopped. Its log: Container Manager → Container → `<project>-updater-1` → Log (or `docker compose logs updater`).
The updater runs with the Docker socket, so it can change any container on the host; it only ever touches this
project's bot.

To update by hand (or after changing `docker-compose.yml`): `docker compose pull`, then `docker compose up -d` (on
Synology: stop the project, then Build).

If Synology's Stop fails ("Stop project 'multiball' failed." in Container Manager → Log, and the containers keep
running), look at Container Manager → Container for a name with a hash prefix, such as
`ec916c89a828_multiball-bot-1`, often with "-" for CPU and RAM. Container Manager keeps the temporary name Compose
gives a container while it recreates it in place, after the container itself is gone, and the project's Stop then
fails on it. To clear it, restart Container Manager in Package Center (Stop, then Run): this restarts every container on
the NAS, not only the bot's. Then stop the project and Build again. A Build can leave a new stale name behind, so check
the names afterwards and restart Container Manager once more if one is there.
