# Multiball Discord bot: plan (draft)

The bot is how people find, get and get help with Multiball Launcher. It follows PinBot's way of working
(C:\dev\PinBot), but it does far less: it never touches a cabinet's games or scores.

## What it does (v1)

Only two things (decided 2026-12-17: "a short way to install + update notifications"):

1. **Hands out the download.** `/multiball get` replies privately with GitHub's "latest" link to
   `MultiballLauncherSetup.exe`, its version, and three steps (run the setup, open it from the Start menu, add games in
   the companion). One place downloads come from; installed copies update themselves.
2. **Announces releases.** Each new `vX.Y.Z` release is posted once, with the bullets under "What changed", in the one
   channel it is given. At its first start it only remembers the newest release, so it never posts old ones.

Decided 2026-12-17: the bot joins the existing community Discord server; there is no Multiball server and no
Multiball channel. It answers its commands anywhere and posts only in the one channel it is given. No pinned guide.

## How it runs (built: src/Multiball.Bot, deploy/bot)

- `/multiball get` for everyone; `/multiball-admin channel` (Manage Server only, as PinBot's admin command) shows or
  sets the **info channel**, kept in the bot's state file.
- Posts in the info channel: each new release once (its "What changed" bullets), and **game profile news**: new games
  and the tables a game gained, read from the same signed profiles bundle cabinets download (unsigned news is ignored).
- No gateway connection and no Discord library: Discord POSTs commands to `/interactions`, checked with Ed25519.
- Runs next to PinBot as its own small Compose project (`deploy/bot`), its image built by GitHub Actions (ghcr.io/skylerkingdev/multiball-bot), with its own
  Tailscale Funnel address. No database: a JSON state file on a volume. Secrets only in `.env`.

## To set it up (the user)

1. Discord developer portal: new application, add a bot, copy the Application ID, Public Key and Bot Token.
2. On the NAS: copy `deploy/bot` there, fill `.env` from `.env.example`, `docker compose up -d` (Container Manager: Project → Create).
3. Portal: Interactions Endpoint URL = `https://multiball-bot.<tailnet>.ts.net/interactions`.
4. Invite it (scopes `bot` and `applications.commands`; View Channel and Send Messages), then
   `/multiball-admin channel info:#your-info-channel`.

## Pitfalls carried over from PinBot

- The Interactions Endpoint URL only saves in the Discord developer portal when the bot is reachable and answers
  Discord's signed ping with the right public key.
- Private (ephemeral) replies are fine; direct messages fail for people who block them.