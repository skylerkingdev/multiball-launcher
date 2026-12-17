# Multiball Launcher

A hands-off, self-repairing game launcher and frontend for pinball cabinets and desktops. It launches any game
(VPX tables, Pinball FX, Steam games, any program) from data-only recipes, comes back to the wheel every time,
updates and recovers itself, and is managed from a phone or desktop through a built-in web companion.

Status: **planning + prototype** (milestone 0). Private.

- [docs/requirements.md](docs/requirements.md): what it must do, and the decisions made so far
- [docs/architecture.md](docs/architecture.md): how it is built, and the version 1 milestones
- `prototype/`: milestone 0, a throwaway SDL3 prototype to prove the wheel UI and launch/return on the cabinet

## Build (prototype)

Requires the .NET 10 SDK.

```
dotnet run --project prototype/Multiball.Prototype -c Release
```
