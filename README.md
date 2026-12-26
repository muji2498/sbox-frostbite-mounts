# frostbite-mounts

> **Disclaimer:** heavy AI usage in this project.

s&box game mounts for **Frostbite** engine games, in the style of [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts):
one project per engine, sharing the format code, with a small mount class per game.

Mounts let s&box load content from games you own and have installed, converting their models, textures, maps, weapons,
sounds and more into s&box resources at runtime. No game assets are exported or shipped.

## Getting started

1. Install Battlefield 4, STAR WARS Battlefront II (2017) or Plants vs. Zombies Garden Warfare 2 through Steam. Each game
   is optional: a mount only turns on for a game that's installed.
2. Open `Frostbite/frostbite.sbproj` in the s&box editor. Its parent package is `facepunch.sandbox`, which the weapons,
   NPCs and menus build on.
3. Mount the game. Its maps show in the map picker, and its weapons, props and NPCs in the spawn menu.

A map can be played once what's around its spawn is in. The rest comes in meanwhile, with the progress on screen: what's
nearest and biggest first, then the shaders, which are compiled the first time and reused by later loads.

The first time a game is mounted, and each map opened, takes longer: what's found in the game's files is kept in the
engine's cache, about 25 MB for a game and 10 MB for a map. It can be cleared at any time, and is written again.

While a map is loaded, the menu bar has menus for what it offers: **Game Mode** (loads the map for another of its modes),
**Stage** (the mode's stages), **Flags** (capture points) and the map's events (**Levolution** in Battlefield 4). They're
for the host and admins. `frostbite_hud 0` turns off the games' own HUD and minimap.

## Supported games

✅ supported · ⚠️ partial · ❌ not supported

| Game | Ident | Maps | NPCs | Weapons | Models | Skeletons / Ragdolls | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [STAR WARS Battlefront II](https://store.steampowered.com/app/1237950) | `swbf2` | ⚠️ | ❌ | ✅ | ✅ | ✅ | ⚠️ | ⚠️ | ⚠️ |
| [Battlefield 4](https://store.steampowered.com/app/1238860) | `bf4` | ⚠️ | ✅ | ✅ | ✅ | ✅ | ⚠️ | ⚠️ | ⚠️ |
| [Plants vs. Zombies Garden Warfare 2](https://store.steampowered.com/app/1922560) | `pvzgw2` | ⚠️ | ❌ | ❌ | ✅ | ⚠️ | ❌ | ⚠️ | ⚠️ |

- **swbf2** - 15k models, 17k textures, 40 maps, 12k lines of speech, and 79 blasters as Sandbox weapons with the game's
  first person animation, sounds, HUD, soldier movement and combat roll. Materials come from the game's shader blocks.
- **bf4** - base game, the expansions (`Update/Xpack*`) and the patch: 41 maps, 3.4k lines of speech, each army's kits as
  NPCs, and 128 Sandbox weapons - 112 guns, 12 launchers, the M67 and V40 grenades, C4 and claymores (stats from the
  game: fire rate and modes, magazine, reload and deploy times, damage, the launchers' rounds).
- **pvzgw2** - 12k models, 29k textures, 6.8k sounds, 1.1k lines of speech and 21 maps: the Backyard Battleground, and
  those of Garden Ops, Turf Takeover and Herbal Assault. A character comes as the parts the game puts it together from,
  its body, head, arms and hats each a model of its own.

## Features

### Maps

**Battlefield 4** has its 11 multiplayer and 7 campaign levels, and the expansions' 23. **Battlefront II** has its
multiplayer maps, space battles and the seasons' maps. **Garden Warfare 2** has the Backyard Battleground and two more
hubs, and the maps of its modes, by day. A level opens in its preferred game mode, with its other modes listed below it.

- **Materials** - the game's own pixel shaders, translated and compiled for s&box
- **Lighting** - the level's sun, sky, fog, exposure, colour grading and lamps, interiors with their own, and indirect light
  that needs no bake: BF4's and Garden Warfare 2's own lightmaps and light probes, and BF4's reflections
- **Ground** - BF4's and Garden Warfare 2's terrain with all its layers, the roads, markings, tracks and rivers over it,
  and the grass, plants and stones scattered on it. BF4's steps and impacts sound like what it's made of
- **Collision** - BF4's and Garden Warfare 2's objects collide as the games' own shapes, each of BF4's made of its own
  material
- **Effects** - water, particles, ambient sound by area, wind, sun flares and the movies on screens
- **Destruction** - props break into their parts, glass shatters, barrels burn and explode, BF4's buildings come apart wall
  by wall, and its levolution can be set off and reset
- **Things to use** - lifts, prompts, automatic doors and ladders
- **Game modes** - capture points with their flags, and spawn points

How levels are read: [docs/maps.md](docs/maps.md).

### Weapons

**Battlefield 4** guns use the game's own first person clips, sounds, recoil, spread, fire modes and aiming, and the battle
pickups come with their scopes. The launchers are the M32 MGL, M136 CS, Starstreak, RPG-7V2, MK153 SMAW, MBT LAW, FGM-148
Javelin, FGM-172 SRAW, M320 HE, XM25 Airburst, FIM-92 Stinger and SA-18 IGLA. Their rounds, and the grenades, C4 and
claymores, arm and explode by the game's data.

How weapons are built: [docs/weapons.md](docs/weapons.md).

### Battlefront II blasters

**SWBF2** view models are the game's 1p hands and gun on its 1p skeleton, with the clips its animation choosers pick for
the weapon: deploy, idle, sprint, aiming, firing and overheating. Blasters overheat instead of reloading, so cooling down
takes the reload's place, and they fire glowing bolts.

While a blaster is held the player moves as the game's soldiers do (`FrostbiteMovement`): walk, sprint and crouch speeds
and jump height come from the soldier's physics asset, and the combat roll, on the walk key or a double tap of crouch,
from the evade ability's, with its charges and recharge time.

In third person the camera stands over the shoulder (`FrostbiteShoulderCamera`), as far up, out and behind as the game's
does. **J** swaps shoulders (`frostbite_shoulder_key` changes the key), and the choice is kept (`frostbite_left_shoulder`).
Aiming zooms there too, and shots go from the muzzle to what the crosshair is on.

### HUD

With a mounted weapon in hand, `FrostbiteHud` draws the game's own HUD in place of the sandbox's. It's built from the
game's UI assets (`Formats/Ui`): widgets, text in the game's fonts, atlas bitmaps, vector shapes and SVG icons, filled with
the player's and weapon's state. Battlefield 4's levels also show their minimap, with the combat area, flags and
objectives of the game mode.

### NPCs

**Battlefield 4**'s soldiers are the US, RU and CN assault, engineer, support and recon kits. Each is the sandbox's combat
NPC wearing the kit's own body, rigged onto the citizen skeleton (`Mounts/Bf4/CitizenRig.cs`).

### Speech

Every line the games' characters say is a sound at the game's own path, such as
`mount://bf4/sound/vo/sp/sp_naval/{line}.vsnd`. Many lines were recorded more than once: the line plays its first take, and
each take is below it by number (`{line}.vsnd/1.vsnd`, `{line}.vsnd/2.vsnd` and on).

## Known limitations

- **Maps** - the baked lighting of Battlefront II's maps isn't read, and vehicles can't be driven.
  Battlefront II's terrain isn't blended by its layer masks, and its campaign isn't loaded. Garden Warfare 2's water isn't
  drawn, and what its hubs show for one mission or another is all there at once.
- **NPCs** - Battlefield 4 only. Garden Warfare 2's characters aren't put together from their parts.
- **Materials** - ones whose textures the game's data doesn't give are matched by name, and can pick the wrong texture.
- **Anims** - of the games' third person body animation only Battlefront II's combat rolls are used.
- **Weapons** - Garden Warfare 2 has none to hold, only their models. Guns only have the optics they come with, and
  aiming doesn't slow the player. Guided missiles fly straight, the XM25 has no airburst, and the M320 only fires HE.
- **Sounds** - speech is in English only, without its subtitles, and the NPCs don't say theirs. Guns have no distance or
  indoor variants.

## Layout

```
Frostbite/                     s&box project (open frostbite.sbproj in the editor)
  Assets/shaders/frostbite/    the mounts' shaders
  Code/
    Formats/                   engine-independent Frostbite reader (no s&box dependency)
    Resource/                  s&box loaders: models, textures, materials, ragdolls
    Mounts/                    the shared base mount and components, and a folder for each game
  Editor/                      frees a level's resources once its last tab closes; an optional lightmap baker
Tools/FrostbiteExplorer/       console tool using the same Formats code, for exploring game data outside s&box
docs/                          how the formats, maps and weapons work
```

[docs/file-formats.md](docs/file-formats.md) goes through `Formats/` folder by folder.

## Adding a Frostbite game

1. Pick its generation's formats: games with a `layout.toc` manifest and install-chunk catalogs (SWBF2, BFV, Squadrons)
   start from `Fb2017Formats.Default`; games with `Win32/*.toc` + `*.sb` superbundles from `Fb2013Formats.Default` (BF4, BF
   Hardline, PvZ GW) or, with the later physically based materials, from `Fb2014Formats.Default` (PvZ GW2).
2. Where one of its formats differs, write a reader for it in its generation's folder (derive from `MeshSetReader` /
   `TextureReader` and override the part that changed) and swap it in: `Fb2013Formats.Default with { Texture = ... }`.
   Keep game and version checks out of the shared code.
3. Add `Code/Mounts/<Game>/Mount.cs` deriving from `FrostbiteGameMount` with the ident, title, Steam app id, formats and a
   `RequiredFile` that shows the game is there, and list the ident under `Mounts` in `frostbite.sbproj`. That alone
   registers its models and textures.
4. Put the paths, names and limits its files don't state in a `GameConventions` (`Mounts/<Game>/Formats/`), returned from
   `Conventions`. Shared code reads those and never tests which game it's running for.
5. Override `RegisterGameContent` to register its levels (`RegisterLevels`), speech (`RegisterSpeech`), weapons and sounds.

Compression types handled: ZStd (0x0F), LZ4 (0x09), uncompressed. Oodle (later games) and ZLib aren't implemented.

## FrostbiteExplorer

```
cd Tools/FrostbiteExplorer
dotnet run -c Release -- --game bf4 find t90           # search ebx/res names
dotnet run -c Release -- --game bf4 dump <ebx name>    # dump an EBX partition
dotnet run -c Release -- --game bf4 meshall 500        # validate 500 random meshes
dotnet run -c Release -- --game swbf2 weapons          # list SWBF2 weapon stats (also works with --game bf4)
dotnet run -c Release -- --game bf4 levellist          # every level with its name id and loading screens
```

It targets .NET 11. [docs/file-formats.md](docs/file-formats.md#frostbiteexplorer-commands) describes more commands, and
`Tests.cs` lists them all.

`--game` is `swbf2` (default), `bf4` or `pvzgw2`. Set `SWBF2_PATH` / `BF4_PATH` / `PVZGW2_PATH` if a game isn't in the
default Steam folder.

## Credits

Knowledge of Frostbite's file formats comes from [FrostyToolsuite](https://github.com/CadeEvs/FrostyToolsuite), and of
Battlefield 4's terrain, baked light and Vbr-compressed animation from [Rime](https://github.com/ModdersLink/Rime).

Its sound decoders build on [minimp3](https://github.com/lieff/minimp3), [Speex](https://github.com/xiph/speex) and
[vgmstream](https://github.com/vgmstream/vgmstream).

## License

Copyright (C) 2026 Muj. Licensed under the [GNU General Public License, version 3](LICENSE): anything built on this code and
distributed has to come with its source, under the same license. Code from other projects is listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The games' own content isn't covered: it belongs to its owners.
