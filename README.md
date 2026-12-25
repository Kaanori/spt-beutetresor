# Beutetresor (loot safe)

**Dog tags, keys and money go into your secure container by themselves.** During the raid the mod moves them there as soon as they show up in your backpack, rig or pockets. No key to press, nothing to set up.

## Features

| Feature | What it does |
|---|---|
| **Dog tags** | Tags of killed enemies go into the secure container |
| **Keys** | Keys and keycards, including those added by other mods |
| **Money** | Roubles, dollars, euros and GP coins |
| **Uses your cases** | Finds go into the matching case (dog tag case, key tool, wallet) instead of lying loose |
| **KM Case (Keymaster)** | Keys go there first when one is in your secure container |
| **Tidies up** | Loose finds in the secure container are sorted into the matching case |

If there is no room, the item stays where it is and is tried again on the next pass.

## Settings

F12 menu. Everything is on by default except **Write log**.

| Section | Settings |
|---|---|
| **1. General** | Enabled, Sort into cases in the container, Use cases in the backpack, Tidy up the secure container |
| **2. What** | Dogtags, Keys, Money |
| **3. Sources** | Backpack, Rig, Pockets |
| **4. Timing** | Check interval (0.25-10 s, default 1 s) |
| **5. Display** | In-game message, Write log |

---

## How this mod was made (AI disclosure)

This mod was **programmed by Claude**, an AI assistant made by Anthropic.
**Kaan was the tester**: Kaan has no programming background, played with the mod
on SPT 5.0.0, reported what went wrong, and Claude fixed it. No human programmer
has reviewed the code. It is open source so anyone can check it — if you find a
bug, please open an [issue](https://github.com/Kaanori/spt-beutetresor/issues).

## Requirements

- SPT 5.0.0 (EFT 1.3.5.1). This version does not run on SPT 4.1 - see the older releases for that. BepInEx ships with SPT.

## Installation

1. Download `Beutetresor-2.0.0.zip` from the [Releases](https://github.com/Kaanori/spt-beutetresor/releases) page.
2. Extract it **into your SPT game folder** (the folder that contains `EscapeFromTarkov.exe`).
   The ZIP already has the right layout; the mod ends up in `BepInEx/plugins/`.
   On Windows, make sure "Extract All" does not add an extra subfolder.
3. Restart the game.

## Uninstall

Delete the mod's files from `BepInEx/plugins/` (settings: `BepInEx/config/` for client mods) and restart the game.

---

## Good to know

- **Items are recognised by what they are,** not by a list (`DogtagComponent` and `KeyComponent`). That way keys from mods and future additions are covered without maintenance.
- **The Quest Case of [Aufgaben-Gepaeck](https://github.com/Kaanori/spt-aufgabengepaeck) is never used as a target.** Whatever you put there stays; only keys are moved out.
- **If the KM Case is full,** the usual order applies: matching case in the secure container, matching case in the backpack, then loose in the secure container.
- **Difference to "Transfer loot into a container automatically" (CactusPie):** that mod works with Ctrl+click and needs a container marked with `@loot` in the safe. Here it happens by itself.

## Building from source

Needs the .NET 10 SDK. The game references come from NuGet (see `nuget.config`).

```bash
./build.sh             # Linux: build only
./build.sh --install   # build and copy into the game folder
```
```powershell
.\build.ps1            # Windows
.\build.ps1 -Install
```

The game folder is set in `Directory.Build.props` (Windows default `C:/SPT`)
or via the environment variable `SPT_DIR`.

## Support

Bugs and questions: [GitHub issues](https://github.com/Kaanori/spt-beutetresor/issues).

## License

MIT — see [LICENSE](https://github.com/Kaanori/spt-beutetresor/blob/main/LICENSE).
