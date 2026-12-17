# Multiball Discord bot: plan (draft)

The bot is how people find, get and get help with Multiball Launcher. It follows PinBot's way of working
(C:\dev\PinBot), but it does far less: it never touches a cabinet's games or scores.

## What it does (v1)

1. **Hands out the download.** `/multiball get` replies privately with the link to the latest
   `MultiballLauncher.exe` (GitHub release asset), its version, and the three steps: run it, add a game in the
   companion, System → Updates → Install on this PC. The bot hands out GitHub's link, so there is one place downloads
   come from and the signed self-update keeps working.
2. **Announces releases.** When a new `vX.Y.Z` release is published, it posts the release notes once, in one existing
   channel chosen in its settings, as PinBot's ReleaseNotices does. Profile updates (new tables for Pinball FX and
   others) can be announced too: "Pinball FX: 2 new tables".
3. **Takes problem reports.** `/multiball help` explains how to make a report (System → Utilities → Make a report, or
   the companion's Download a report) and opens a thread in that same channel where the zip can be attached.
   Later, the cabinet could send its report straight to the bot (see Later).

Decided 2026-12-17: the bot joins the existing community Discord server; there is no Multiball server and no
Multiball channel. It answers its commands anywhere and posts only in the one channel it is given. No pinned guide.

## How it runs (proposed)

- **No gateway connection and no Discord library**, as in PinBot: Discord POSTs slash commands to an HTTPS endpoint,
  which checks Ed25519 signatures; outgoing posts go through a small REST client (reuse PinBot's
  `Discord/Interactions.cs`, `Discord/DiscordApi.cs` and its fake for tests).
- **Hosted next to PinBot**, on the same always-on machine (the NAS, Docker Compose), with a public HTTPS address
  through Tailscale as PinBot has. A second small container, not a part of PinBot: they update separately.
- **No database for v1**: what it must remember (the releases already announced, the pinned message's id) fits in a
  small JSON file on a volume.
- **Releases are read from GitHub** (public API, checked every 15 minutes, or a GitHub webhook later).
- **Secrets** (bot token, application public key) go in the container's `.env`, never in the repo, which is public.
- **Code**: C# / .NET 10, a new `src/Multiball.Bot` project in this repo, its own Dockerfile, built and released with
  the app.

## To decide

- **Which channel** it posts releases and help threads in.
- **Host**: the same NAS as PinBot (proposed), or somewhere else?
- **Who may use it**: everyone in the server (proposed: commands are harmless), or a role.

## Later

- **Reports straight from the cabinet**: System → Make a report → "Send to the Multiball Discord", with a one-time code
  from `/multiball report` (PinBot's pair-and-redeem pattern). Needs the bot to accept uploads: size limits, and
  making sure reports carry no secrets (they already leave out pairing tokens).
- **Profile requests**: `/multiball profile` collects "please add game X" with its launch details, for a maintainer
  to turn into a profile in `profiles/`.
- **Code signing**: skipped for now (decided 2026-12-17); the release notes say how to get past SmartScreen.

## Pitfalls carried over from PinBot

- The Interactions Endpoint URL only saves in the Discord developer portal when the bot is reachable and answers
  Discord's signed ping with the right public key.
- Private (ephemeral) replies are fine; direct messages fail for people who block them.
- Creating threads needs the Create Public Threads permission in the channel it posts in.
