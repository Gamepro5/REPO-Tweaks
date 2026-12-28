# Changelog

## 1.3.0

- You can change every option in the game now, in Settings > REPOTweaks.
- Added an FOV slider (50 to 110, vanilla is 70).
- Added noise cancellation for your mic. It's on by default.
- FOV and noise cancellation work even if you aren't the host.
- Fixed config file edits sometimes being ignored during a match.

## 1.2.1

- Player health: everyone now starts missions at full health by default. The
  option is now called `StartMissionsAtFullHealth` (was
  `FullHealAtMissionStart`), so existing config files pick up the new default.
- Fixed the full heal, and `RespawnHealth` at the next level, only reaching the
  host and not the other players.

## 1.2.0

- Player health: dead players come back with 25 health instead of 1
  (`RespawnHealth`), and an optional full heal at the start of every mission
  (`FullHealAtMissionStart`, off by default).
- Valuable safety net: now also works while the host is dead and spectating;
  before, it stopped until the host was revived.

## 1.1.0

- Map vote: in the shop and the truck, players vote for the next map in chat
  (`vote 2` or `vote manor`). The ballot and votes show on the truck screen.

## 1.0.0

- Shared health: health packs heal every living teammate.
- Shared upgrades: upgrades apply to the whole team, including late joiners.
- Late joining: players can join a run in progress while the team is in the shop.
- Mission retry: a team wipe restarts the mission instead of ending the run.
- Valuable safety net: spawns valuables when too few are left to finish a mission.
- Shop prices: configurable upgrade and health pack prices.
- Host-only test commands (`/tweaks`) for trying features out, off by default.
- Options reload live when the config file is saved.
