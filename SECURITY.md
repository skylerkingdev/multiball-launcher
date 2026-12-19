# Security

## Reporting a problem

Please don't open a public issue for a security problem. Report it privately through GitHub:
**Security → Report a vulnerability** on this repository. Include what you found, how to reproduce it, and what an
attacker could do with it. Fixes go out as a new signed release.

Only the latest release is supported. Installed copies update themselves to it, unless updates are turned off.

## What matters most

- **Self-updates.** An installed copy installs a release only when its signature (ECDSA P-256) matches the public key
  built into the copy it already has. The signature covers the version, the size and the SHA-256 of the download. A
  release that fails the check is refused for good, older versions are never installed over newer ones, and a test
  feed set in `settings.json` needs the same signature. Anything that gets an installed copy to install or run code
  that is not signed with the release key is critical.
- **Game profiles.** A profile says which program starts a game and where its files go. Profiles that arrive without
  a release are signed with the same key and checked the same way. Anything that gets an unsigned profile used is
  critical.
- **The companion.** The page for phones and computers is served by the cabinet itself, over plain HTTP. The Windows
  Firewall rule that the setup or **Let phones connect** adds lets in devices on the local subnet only. A device
  must be paired first: a 6-digit code shown on the cabinet, good for 10 minutes, one use and 5 wrong tries, with a
  growing wait before a device that is not paired can ask for another code. The cabinet keeps only a hash of each
  device's token and forgets devices not seen for 90 days. Requests from other websites are refused (a required header, a same-site cookie, and a check of the address
  the request names). Critical: anything that lets a device that is not paired change something or read the library,
  or lets a web page act through a paired device's browser.
- **Files sent to the cabinet.** Nothing in a zip is unpacked outside the folder it is unpacked in, and files that
  are replaced or removed go to the archive instead of being deleted. Anything that makes the cabinet delete files
  for good without being asked is in scope.
- **The Discord bot.** It answers only requests that carry Discord's Ed25519 signature, less than 5 minutes old, from
  the one server it is set up for; the admin command needs Manage Server. Anything that gets it to post or change its
  channel without that is in scope.

## What is not a vulnerability

- **What a paired device can do.** Pairing a device is like handing it the cabinet's keyboard: it can add any program
  as a game and start it, send files to any folder the Windows user can write to, and restart or shut down the PC.
  Pair only devices you trust, and remove the others under Cabinet → Paired devices.
- **Someone already on your network reading the companion's traffic.** It is plain HTTP, made for a home network.
  Don't forward its port to the internet.
- **Someone who can already run programs as your Windows user.**
- **The Windows warning at install.** The setup is not code-signed, and the README says so.

## Privacy

Multiball Launcher has no telemetry. It contacts GitHub to look for updates and game profiles, and nothing else.
A problem report is a zip saved on the cabinet (and its desktop) that you choose to attach to an issue; nothing is
sent by itself. Reports leave out your Windows user name in paths, home-network IP addresses, the PC's name and the
names of paired devices (a very short or everyday name stays), and never include device tokens. They do include your
table names and settings: look through one before you post it.

## Releases (maintainer)

- The release key signs every release and every profiles update. Its private half (`keys\update-signing.pem`) stays
  with the maintainer. It has never been committed (git ignores it) and is not given to GitHub: the repository has
  no Actions secrets, GitHub builds the release files without it, and `tools\Release.ps1` checks those files and
  signs them on the maintainer's PC.
- Whoever has that key can push code to every installed copy. If it may have leaked, a new key means one manual
  reinstall of every copy. If it is lost, the same.
- Keep two-factor authentication on for the GitHub account: releases are published and built from it.
- Workflow actions are pinned by commit; Dependabot proposes their updates as pull requests.
- A bad release can be stopped for copies on the stable ring by deleting it on GitHub within 48 hours of publishing.
  Copies on the early ring, and anyone who presses **Check now**, take a release at once. Never reuse a version
  number: a copy that refused a version does not try it again.
