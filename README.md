# REPOTweaks

Co-op quality-of-life tweaks for R.E.P.O., in one mod with no mod dependencies
(only the BepInEx loader).

**Host-only.** Only the host needs the mod. Everything runs on the host and
reaches the other players through messages the unmodded game already accepts
from the host. Players who also have it installed are unaffected; it does
nothing unless they are hosting.

## Features

Each feature can be turned on or off on its own.

1. **Shared health.** A health pack heals every living teammate, not just the
   player who used it. In `Full` mode each hurt teammate gets the pack's whole
   amount; in `Split` mode the amount is divided between them. A pack is only
   rejected when the whole team is at full health.
2. **Shared upgrades.** When anyone uses an upgrade, the whole team gets it.
   Players who join later, or who were away when an upgrade was used, are
   brought up to the team's levels. Upgrades from other mods are shared too, as
   long as they store their levels the way the game does.
3. **Late joining.** The lobby reopens while the team is in the shop, so friends
   can join a run in progress. It stays closed during missions; anyone invited
   then gets in at the next shop.
4. **Mission retry.** If the whole team dies, the same mission restarts with a
   fresh layout instead of sending you to the arena and ending the run. Money
   extracted during the failed attempt is taken back, and everyone starts at
   full health (both can be turned off). You can limit how many retries a
   mission gets.
5. **Valuable safety net.** If the valuables left in a level are worth less
   than what the remaining extraction points need (because things broke or were
   lost), new valuables are spawned at random spots away from players, worth just
   the shortfall plus a small margin.
6. **Shop prices.** Set an upgrade price multiplier, how much an upgrade's price
   grows each time it is bought, whether upgrades get the vanilla per-player
   discount, and a health pack price multiplier. The defaults match vanilla.
7. **Map vote.** While the team is in the shop or the truck, the truck screen
   lists the maps and players vote in normal chat: `vote 2`, or part of the
   name like `vote manor`. `vote` on its own shows the list again and
   `vote random` takes your vote back. The most-voted map is played next; ties
   are broken at random, and with no votes the map is random as usual. Each
   player's latest vote counts. Multiplayer only, since singleplayer has no chat.
8. **Player health.** Dead players come back with 25 health instead of 1,
   whether revived during a mission or brought back at the next level (the
   amount can be set). You can also have everyone start each mission at full
   health; this is off by default.

## Configuration

Settings are in `BepInEx/config/Gamepro5.REPOTweaks.cfg`, created on first
launch. You can change them before or during a match: the mod reloads the file
as soon as it is saved, and it reads every option when the option is used. Edit
it from your mod manager's config editor, or with an in-game config menu mod if
you use one.

| Section | Option | Default |
| --- | --- | --- |
| 1. Shared Health | `Enabled` | `true` |
| | `Mode` (`Full` / `Split`) | `Full` |
| 2. Shared Upgrades | `Enabled` | `true` |
| | `IncludeLateJoiners` | `true` |
| 3. Late Join | `AllowInShop` | `true` |
| 4. Mission Retry | `Enabled` | `true` |
| | `RetriesPerMission` (0 = unlimited) | `0` |
| | `RestoreHaulOnRetry` | `true` |
| | `RefillHealthOnRetry` | `true` |
| 5. Valuable Safety Net | `Enabled` | `true` |
| | `SpareMarginPercent` | `10` |
| | `CheckIntervalSeconds` | `5` |
| | `MaxValuablesPerTopUp` | `5` |
| 6. Shop Prices | `Enabled` | `true` |
| | `UpgradeCostMultiplier` | `1.0` |
| | `UpgradePriceIncreasePerPurchase` | `0.5` |
| | `UpgradePlayerCountDiscount` | `true` |
| | `HealthPackCostMultiplier` | `1.0` |
| 7. Testing | `EnableTestCommands` | `false` |
| 8. Map Vote | `Enabled` | `true` |
| 9. Player Health | `RespawnHealth` (vanilla = 1) | `25` |
| | `FullHealAtMissionStart` | `false` |

## Test commands

With `EnableTestCommands = true`, the host can type these in chat:

- `/tweaks destroyvaluables [percent]` breaks that share of the mission's
  valuables (all of them by default). The safety net should spawn replacements
  within about ten seconds, and the host sees an "extra valuables spawned"
  message.
- `/tweaks haul` shows the value left in the level against what the remaining
  extraction points still need.

R.E.P.O. only has chat in multiplayer, so host a lobby to use them (you can host
one alone). Turn them off again for real runs.

## Known limits

- A player who joins in the shop gets the team's upgrades about ten seconds after
  they spawn.

## Installing

In Modifile, search for REPOTweaks in R.E.P.O.'s mod search. Otherwise,
download `Gamepro5-REPOTweaks-<version>.zip` from the
[releases](https://github.com/Gamepro5/REPO-Tweaks/releases) and import it into
your mod manager (r2modman, Gale) as a local mod. To install by hand, put
`REPOTweaks.dll` in `BepInEx/plugins`.

## Building

You need the .NET SDK (6 or newer) and a R.E.P.O. install. If the game is not in
the default Steam library, copy `local.props.example` to `local.props` and set
`REPODir`. Then run:

```
dotnet build REPOTweaks/REPOTweaks.csproj -c Release
```

This writes the mod-manager package to `dist/` and refreshes
`prebuilt/REPOTweaks.dll`.

## Releasing

GitHub's build machines have no copy of R.E.P.O. to compile against, so
releases are built locally and published by GitHub Actions:

1. Set the new version in `REPOTweaks/REPOTweaks.csproj`,
   `REPOTweaks/Plugin.cs` and `thunderstore/manifest.json`, and add a
   `## <version>` section to `CHANGELOG.md`.
2. Build in Release (above) and commit, including `prebuilt/REPOTweaks.dll`.
3. Tag the commit with the version and push the tag:
   `git tag 1.2.0 && git push origin 1.2.0`.

The release workflow checks that every version matches, packages the zip and
publishes the release, using that changelog section as the release notes.

## License

MIT. See [LICENSE](LICENSE).
