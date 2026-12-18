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
4. Invite the bot with the `bot` and `applications.commands` scopes and the View Channel and Send Messages
   permissions, then run `/multiball-admin channel` in your server.

To update the bot: `docker compose pull`, then `docker compose up -d` (on Synology: stop the project, then Build).
