# REPOTweaks

A R.E.P.O. mod that makes co-op less punishing, with an FOV slider and mic noise cancellation too. Only the host needs it for the co-op stuff.

## What it does

If you're the host:

- Health packs heal the whole team
- Upgrades go to the whole team, including people who join later
- Friends can join mid-run while you're in the shop
- If everyone dies, you retry the mission instead of losing the run
- More valuables spawn if too many broke to finish the level
- Everyone starts missions at full health, and dead players come back with 25 health instead of 1
- Players vote for the next map in chat, in the shop or truck (`vote 2` or `vote manor`)
- You can change upgrade and health pack prices

For you, even when you aren't hosting:

- FOV slider from 50 to 110 (vanilla is 70)
- Noise cancellation on your mic, so your friends don't hear your keyboard. It's on by default.

## Settings

Go to Settings > REPOTweaks in the game. Everything can be changed or turned off there, even in the middle of a match.

If you'd rather edit a file, it's `BepInEx/config/Gamepro5.REPOTweaks.cfg`.

## Installing

In Modifile, search for REPOTweaks. For r2modman or Gale, download the zip from [releases](https://github.com/Gamepro5/REPO-Tweaks/releases) and import it as a local mod.

To install it by hand, get BepInEx and put `REPOTweaks.dll` in `BepInEx/plugins`.

## Building

You need the .NET SDK and the game. If the game isn't in the default Steam folder, copy `local.props.example` to `local.props` and set `REPODir`.

```
dotnet build REPOTweaks/REPOTweaks.csproj -c Release
```

The zip ends up in `dist/`.

## License

MIT. Noise cancellation is a C# port of [RNNoise](https://github.com/xiph/rnnoise), which has [its own license](https://github.com/Gamepro5/REPO-Tweaks/blob/main/REPOTweaks/Rnnoise/COPYING).
