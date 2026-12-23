# DISCLAIMER: heavy ai usage in this project

# frostbite-mounts

s&box game mounts for **Frostbite** engine games, in the style of [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts):
one project per engine, sharing the format code, with a small mount class per game.

Mounts let s&box load content from games you own and have installed, converting their models, textures, maps, weapons,
sounds and more into s&box resources at runtime. No game assets are exported or shipped.

## Getting started

1. Install Battlefield 4 or STAR WARS Battlefront II (2017) through Steam. Each game is optional: a mount only turns on
   for a game that's installed.
2. Open `Frostbite/frostbite.sbproj` in the s&box editor. Its parent package is `facepunch.sandbox`, which the weapons,
   NPCs and menus build on.
3. Mount the game. Its maps show in the map picker, and its weapons, props and NPCs in the spawn menu.

The first time a map loads, its shaders are compiled, with the progress on screen; the map can be played meanwhile, and
later loads reuse them.

While a map is loaded, the menu bar has menus for what it offers: **Game Mode** (loads the map for another of its modes),
**Stage** (the mode's stages), **Flags** (capture points) and the map's events (**Levolution** in Battlefield 4). They're
for the host and admins. `frostbite_hud 0` turns off the games' own HUD and minimap.

## Supported games

✅ supported · ⚠️ partial · ❌ not supported

| Game | Ident | Maps | NPCs | Weapons | Models | Skeletons / Ragdolls | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [STAR WARS Battlefront II](https://store.steampowered.com/app/1237950) | `swbf2` | ⚠️ | ❌ | ✅ | ✅ | ✅ | ⚠️ | ⚠️ | ✅ |
| [Battlefield 4](https://store.steampowered.com/app/1238860) | `bf4` | ⚠️ | ✅ | ✅ | ✅ | ✅ | ⚠️ | ⚠️ | ⚠️ |

- **swbf2** - 15k models, 17k textures, 40 maps, and 79 blasters as Sandbox weapons with the game's first person
  animation, sounds, HUD, soldier movement and combat roll. Materials come from the game's shader blocks.
- **bf4** - base game, the expansions (`Update/Xpack*`) and the patch: 41 maps, each army's kits as NPCs, and 128 Sandbox
  weapons - 112 guns, 12 launchers, the M67 and V40 grenades, C4 and claymores (stats from the game: fire rate and modes,
  magazine, reload and deploy times, damage, the launchers' rounds). BF4 binds textures through compiled shader databases, so they are matched to meshes by
  name and folder (works for most props, vehicles and soldiers). Weapons take theirs from their bundles' mesh variation
  databases (`win32/weapons/{x}_bpb/meshvariationdb_win32`: each mesh material's `Diffuse` and `Normal`), and level
  meshes from the levels' (`levels/.../meshvariationdb_win32`, layered shaders' `Curb_Diffuse`, `TextureDiffuse`...), which name
  the shared ones too - every gun's cartridges and the M32's grenades are BF4's ammunition atlas
  (`gameplay/weapons/textures/bulletgrenade_d`); sections they don't cover (glass, tape) fall back to name matching.
  Level meshes without a variation entry take theirs from the level's compiled shaders (see Levels below).

  **Delta-patched bundles** - the patch keeps most of the expansions' bundles in non-cas superbundles as deltas
  against their earlier copies (`Formats/FileSystem/PatchedBundle.cs`). The patch toc marks the entry `delta`; it is
  u32be 1, u32be 0, u32be header section size, u32be data section size, then:
  - the header section: u32be the new header's size, then edits over the base bundle's header (after its size word),
    each a u32be whose top two bits are the edit and the rest a byte count - 0 copy that many base bytes, 1 skip them,
    2 insert the next that many. The result is an ordinary binary bundle header.
  - the data section: a CAS delta stream over the base bundle's data blocks (0 copy base blocks, 1 splice delta blocks
    into one, 2 edit one byte by byte, 3 new blocks, 4 drop base blocks; base blocks left after the last op carry
    over), decoding to the entries' data back to back, ebx then res then chunks.

  A bundle new in the patch is a delta against nothing (the expansions' weapons, XP3's knives). Headers are rebuilt
  while indexing (1365 bundles, ~3 s); data is decoded per entry, each op's output sized from block headers so an
  entry only decodes its own blocks. A bundle can carry part of a chunk (a texture's smallest mips, `logicalOffset`
  set) while the whole chunk lives in a chunks superbundle: the whole copy wins.

### Weapon animation

**Battlefield 4** guns use the game's own first person data. Each view model is the soldier's 1p arms plus the 1p gun
(receiver and the parts its blueprint sockets fit by default: barrel, magazine, iron sights, fire selector) on the 1p
skeleton, with the gun's clips decoded from its ANT bank: Deploy, Undeploy, IdlePose, SprintPose, Fire,
BoltAction, ReloadClipFull / ReloadClipEmpty (or ReloadFull / ReloadEmpty / Reload). `FrostbiteWeaponModel` plays them
off the weapon's events, stretching reloads to the game's reload time, with spring recoil, sway and walk bob on top.
Bolt and pump guns chain Fire into BoltAction, clips blend into each other, and the sprint pose plays while running.
The gun's parts (magazine, slide, bolt, trigger) are bones, so they move with every clip. Fire clips come from
the game's own animation graph (the level's animation set): each gun's `WeaponAsset` gives its weapon class and identity,
and the hip fire choosers for that class pick its clips the way the game does. Pistols, snipers and shotguns play a fire
clip; rifles and LMGs layer an additive loop while the trigger's held, the gun's own (SCAR, Galil, PDR...) or a shared
one from the level's gameplay bank (`SlideMoveFireLoop` works the AKs' bolts, `Rifle_DeltaFireLoop` only shakes the
arms of the M4, M416, P90...). Sandbox plays one clip per shot, so a loop becomes one shot's worth of it.
Sprinting works the same way: the graph's sprint chooser lays its additive loops for the gun's class over the gun's
`SprintPose` (`Rifle_SprintDelta` + `Rifle_SprintNoise` for long guns, `Pistol_SprintDelta` for sidearms), held while
the player runs forward on the ground faster than halfway from walk to run speed.

Recoil and spread come from each gun's gun sway asset (`{x}_gunsway`): every shot climbs the view by the gun's
`RecoilAmplitudeIncPerShot` and pushes it sideways within its horizontal range (the first shot of a burst scaled by
`FirstShotRecoilMultiplier`), and the bullet cone is the gun's hip cone (`Stand.NoZoom`, 3 degrees on most rifles).

The fire mode button steps through the modes the gun's data lists (automatic, burst, single). Beside cover, the gun hints
which way it can be peeked past, and aiming leans out from it.

Holding the secondary attack aims down sights (`FrostbiteCombatWeapon`), from the gun's aiming controller
(`SoldierWeaponData.AimingController`, e.g. `aim_default_ironsight`): its zoom levels give the hip and aimed field of view
(55 -> 42 degrees for iron sights, applied as a ratio of view tangents to the player's own FOV), the look speed (halved)
and the pose and FOV transition times. The view model plays the gun's `zoomInOut` clip up onto the sights (cut where the
gun arrives and fitted to the zoom time), holds its `ZoomPose`, fires with the hip fire laid over that pose (the bank's
`zoomFire` where it decodes), works a sniper's bolt with `ZoomBoltAction`, and drops with `ZoomOut`. The cone shrinks to
the gun sway's aimed cone (`Stand.Zoom`) and the crosshair hides. Reloading drops the aim. Not modelled: the aimed move
speed, optics other than what a gun comes with (guns come with their iron sights), and the pistols' zoom clips
(Vbr-compressed; they crossfade into their `ZoomPose` instead).

What a gun comes with is keyed to its own unlock asset (`{folder}/u_{x}`, matched by instance guid): its blueprint's
`WeaponModifierData` for that unlock apply as issued. That's how the battle pickup snipers get their scopes: the
M82A3's swaps its aiming controller for `aim_slow_40x` (1.8 degrees) and the AMR-2's for `aim_slow_20x`, and the
USAS-12's EOTech brings `aim_fastmove_eotech`. What's only seen aimed in comes from the gun's first person bundle
(`win32/weapons/{x}_1p_bpb`): sockets with a `Used1pZoom` mesh and no `Used1p` one, and its mesh variation database, which
gives a reticle quad its reticle texture (`Reticule_Texture_Gen4`):
- a scope only looked through has a scope view mesh (`sniper_hudzoom`) with its reticle quad (the M82A3's
  `reticles/40x/40xsniper`). BF4 draws those with its own first person FOV; s&box's view model shares the zoomed camera,
  so once the FOV has zoomed all the way in the gun is put away and the reticle (in the texture's alpha) is drawn over the
  view, filling the screen's height, dark around it.
- a sight's reticle alone (the EOTech's circle, horns and dot) is fitted in the sight's window at its socket and drawn
  by `frostbite_reticle.shader`, glowing red, only while the sights are up.

The pickup and the gun in the holder's hand are the 3p gun skinned to the weapon skeleton, resting in its third person
stand pose. The gun's origin is its `Wep_Root`, at the back of the receiver, so the held copy is shifted to put the
pistol grip (just behind and below the stand pose's `Wep_Trigger` bone) in the holder's `hold_r` hand. Their reload is the
gun's own 3p `Reload_NoAddon_Stand` clip: the magazine comes out and goes back in. The 3p bolt clips
(`BoltAction_NoAddon_Stand`) only move the soldier's hand target, not the bolt, so the held gun doesn't cycle.

ANT support (`Formats/Ant`): GenericData banks (reflection + data sections), the level animation set that maps clips to
skeleton channels (including the root motion delta layout third person hierarchies start with), and the Frame, Raw,
DCT and Curve codecs, full and additive. Vbr-compressed clips (rare) aren't decoded; those fall back to procedural
motion. Of the games' third person body animation only Battlefront II's combat rolls are used, and the rest of BF4's state
machine (sprint transitions, stances) isn't, so **Anims** is ⚠️.

### Launchers

The launchers the maps hand out as battle pickups (M32 MGL, M136 CS, Starstreak) and the soldier kits' launchers
(RPG-7V2, MK153 SMAW, MBT LAW, FGM-148 Javelin, FGM-172 SRAW, M320 HE, XM25 Airburst, FIM-92 Stinger, SA-18 IGLA) are gadget blueprints
(`gameplay/gadgets/{x}/{x}`) with the same `SoldierWeaponData` as the guns: their 1p rig, clips (`antanimations/gameplay/gadgets/{x}`),
zoom and stats are read the same way. A gadget counts as a weapon when its shot's `ProjectileData` is one of:

- a fired round: a `BulletEntityData` with an explosion (40mm and 25mm grenades) or a `MissileEntityData` (rockets)
- a thrown grenade (`GrenadeEntityData`) with a fuse and a bounce. Those whose work is their effect (flash, fire, smoke)
  are left out.
- an explosive pack (`ExplosionPackEntityData`) set off by its thrower's detonator (C4) or by someone walking in front of
  it (claymores). Those only a vehicle sets off are left out.

The M320's firing lives in its own asset,
which the blueprint points to.

`FrostbiteProjectile` flies the round on the host from that data: the shot's launch speed, a rocket's engine pushing it
to its `MaxSpeed` (the RPG-7: 30 -> 80 m/s at 40 m/s²), its `Gravity` (the 40mm: -7.2 m/s²), `TimeToLive`, and its
arming time: a round that hits sooner is a dud. On a hit it deals its direct damage and, armed, explodes with its
explosion's `BlastDamage` and `BlastRadius` (the engine's medium explosion). The round in flight is the game's own mesh.
The USAS-12 battle pickup fires its default FRAG slugs the same way.

Their zoom levels aim through the weapon's own mesh (`UseWeaponMeshZoom1p`), so the sight glass matters: weapon sections
named for glass (the launchers' `Glass`, `Scope_Glass`, `Solid_glass`, `Glass_Base`, and the scopes the battle pickup
guns come with - the AMR-2's rifle scope, the M82A3's ballistic scope, the USAS-12's EOTech) are mapped onto BF4's shared lens mask
(`gameplay/weapons/textures/scopeglassround_d`: the clear aperture in blue, smudges and scratches in red), not the gun's
colour map. `frostbite_lens.shader` draws them as thin dark see-through glass that darkens and dulls towards the rim and
where it's dirty. The M32's `Shadow` section (a shadow caster proxy) and the EOTech's `ZoomShadow` (its aimed-in occluder)
aren't drawn, nor are a flashlight's or laser's beam meshes (sockets the game hides with the light, `HideByLightToggle`:
the guns have no light to switch on). The scoped guns aim with their scope's zoom (see above).

A launcher's round is a bone of its 1p gun (the RPG-7's warhead is `Wep_Grenade1`). The game keeps it out of sight
while the tube is empty: the empty reload (`ReloadClipEmpty`) opens with it parked metres away and brings it to the
muzzle. Bones the empty reload's first frame holds more than a metre from their idle pose get "Empty" twins of the
resting, aiming, fire and deploy clips with the bone held there, which the view model plays from the shot that empties
the tube until the reload. Not modelled: lock-on and guidance (the guided missiles fly straight; the anti-air missiles'
upward gravity only applies while homing, so it isn't used), the inner blast radius, the XM25's airburst, the M320's
other ammo, and the spent warhead on the 3p model.

### Battlefront II blasters

**SWBF2** view models are the game's 1p hands and gun on its 1p skeleton, with the clips its animation choosers pick for
the weapon: deploy, idle, sprint, aiming, firing and overheating. Blasters overheat instead of reloading, so cooling down
takes the reload's place, and they fire glowing bolts.

While a blaster is held the player moves as the game's soldiers do (`FrostbiteMovement`): walk, sprint and crouch speeds
and jump height come from the soldier's physics asset, and the combat roll, on the walk key or a double tap of crouch,
from the evade ability's, with its charges and recharge time.

### Shared by both games

A gun whose own rig can't be built gets a procedurally animated view model: deploy swing, spring recoil scaled per weapon
type, bolt and pump cycling, magazine and shell-by-shell reloads timed to the game's reload times, idle breathing, walk
bob and camera lag.

In third person the holder's animgraph animates the body from the weapon's hold type (rifle, shotgun, pistol) and events.

### HUD

With a mounted weapon in hand, `FrostbiteHud` draws the game's own HUD in place of the sandbox's. It's built from the
game's UI assets (`Formats/Ui`): widgets, text in the game's fonts, atlas bitmaps, vector shapes and SVG icons, filled with
the player's and weapon's state. Battlefield 4's levels also show their minimap, with the combat area, flags and
objectives of the game mode.

### NPCs

**Battlefield 4**'s soldiers are the US, RU and CN assault, engineer, support and recon kits. Each is the sandbox's combat
NPC wearing the kit's own body, rigged onto the citizen skeleton (`Mounts/Bf4/CitizenRig.cs`).

### Weapon sounds

**Battlefield 4** guns play the game's own sounds (`Formats/Audio`). Each gun's firing function names a sound patch
configuration (`weapon_{class}_{x}_spc`) that fills a shared source patch (an audio graph) with the gun's waves and
numbers. The graph is evaluated for a listener at the gun in the open: every sampler's wave, variation, gain and pitch
come through its parameters, distance crossfaders, environment selectors and transforms (random generators and LFOs
at their middle). The shot is all the layers audible there (the gun's own close and hi-fi takes, the patch's close noise,
reflections and shell casings), mixed into one sound; looping takes play their first shot and their tail. Deploy and
dry fire come from the patch's foley switcher.

Reload, bolt and pump sounds are cued the way the game does it: the clip's sequence in the level's animation graph
carries tags (`Wep_Reload_AK12_Magout` at 0%, `..._Magin` at 46%...), and each tag plays the take the gun's reload patch
triggers by that name (its trigger parameter is the cue's name hash, or the take is named after it). The view model
plays them with the clip, timed to the gun's reload time.

**SWBF2** blasters play their fire sound through the same patch reader, with the game's deploy, aiming, dry fire and cooling
sounds.

Waves are EA SNR/SNS streams; PCM16 and EA-XAS are decoded, other codecs (EALayer3) aren't.
Not modelled: the subwoofer feed, magazine rattle loops, the distance and indoor variants (others hear the close shot,
attenuated by s&box), and the sniper bolt and pump sounds, which aren't cued from the bolt clip's sequence.

### Maps

**Battlefield 4**'s 41 levels are scenes (`mount://bf4/levels/mp/mp_siege/mp_siege.scene`): the 11 multiplayer and
7 campaign ones, and the expansions' 23 (China Rising to Community Operations and the Night Operations event, under
`xp{n}/levels/{folder}/{file}`, e.g. `xp1/levels/xp1_001/xp1_001` is Silk Road). **Battlefront II**'s 40 are its multiplayer maps, space battles and the
seasons' (`s{n}/...`, e.g. `s1/levels/crait_01/crait_01`); its campaign isn't loaded. A level's scene holds its preferred
game mode, and each other mode is a scene below it (`{level}.scene/{mode}.scene`).

They are built from the level's data (`Formats/Levels/LevelReader.cs`):

- **Static meshes** - the level (`LevelData`) loads its PC sub levels (`SubWorldReferenceObjectData`: CONTENT,
  Gen4_content), each made of layers (`WorldPartData`) of reference objects: object blueprints (static models, trees,
  cable proxies) and prefabs, placed by their blueprint transforms. Most props are batched in each world's static model
  group: members without collision list their instance transforms; the rest leave them to the group's havok asset
  (`StaticModelGroup_Physics_Win32`), a static compound shape whose 64 byte instances hold a qs transform (position,
  quaternion, scale) and user data `firstPart | partCount << 24` - the member's `PhysicsPartRange`. Siege of Shanghai
  is 12.5k meshes of ~970 models; meshes over ~1m collide with their own surface instead of a hull (a hull seals a
  wall's doorway).
- **Textures from the shader database** - most level materials name a `ShaderGraph` whose ebx is empty: its textures
  were compiled into the level's shaders (`{level}/{file}/shaderdb`, res type `36F3F2C0`, see
  `Formats/Fb2013/ShaderDatabase.cs`). The res is a u32 count of databases, each with sized parameter blocks
  (u64 size, u64 array offsets; textures from 0x40 to the third offset, 152 bytes each: u64 register, char[136] name as
  authored, u32 hash, u32 0), then u32 n, n 80 byte solutions (u64 at 72: the parameter block), u32 n and n 32 byte
  lookups (u32 at 0: the shader graph's name hash, `h = 5381; h = h * 33 ^ c` over its lowercase name). A material's
  shader graph hash gives the textures its passes sample; overlays most of the level's shaders share (snow, frost,
  destruction masks) are dropped. Operation Locker: 333 shader graphs, read in 0.3 s.
- **The game's own pixel shaders** - each level material's compiled pixel shader is read from the shader database and
  translated, so it samples the textures it names with the game's own channel packing and maths (`Formats/Dxbc/
  Sm4Expressions.cs`, `GBufferProgram.cs`). The SM4/5 bytecode is run symbolically into scalar expressions; the
  G-buffer pass's targets give albedo (target 1 squared), normal (target 0, x2-1, Frostbite's world axes) and
  smoothness (target 0 alpha), and a decal pass (two targets, coverage in alpha) gives a film drawn over what's under
  it (water in a drain). The pass that adds a surface's glow is translated with it (a ticker's text scrolling behind its
  screen's pixels), as a factor of the colour the material's parameters give it, so an object's variation or the level's
  logic can still change that. Its inputs carry no semantics, so they are told apart by what they do: the world position is
  the one that, moved with the camera, leaves the output as it was; UVs are what texture reads are made of; the tangent
  frame is what turns the normal maps' mean into the surface normal; the vertex colour is what's left. A preset graph's
  block names no textures: `texture_Diffuse` is the mesh variation's `Diffuse`. While the level loads, materials are
  drawn as name matching gives them; once it's up, `FrostbiteShaderPrograms` translates them off the main thread,
  writes each as straight-line HLSL, compiles them up to 128 to a copy of the material's shader (`Shader.CompileAsync`,
  which caches what it built), and moves each material to its copy, with the progress on screen. What only shows once a
  prop breaks is compiled with the rest.
- **SWBF2's pixel shaders** - the same translator, fed by SWBF2's own database (`{level}/rvmdatabase_dx11rvmdatabase`, see
  `Formats/Fb2017/RvmDatabase.cs` and `LevelRenderDatabase.cs`): a mesh's shader block depot names each section's surface
  shader, whose passes say which material parameter each register reads. What its inputs are is read from the vertex
  shader that fills them (`Dxbc/SurfaceInputs.cs`), picked by the mesh's vertex layout. Its G-buffer (`Fb2017GBuffer.cs`) holds the
  normal as a cube face and a place on it, linear albedo, smoothness, metalness, occlusion and emission, which is
  brought to the scene's scale as the level's lights are. What's blended over it is read from its own passes: a decal
  or a stain from the pass that blends it into the G-buffer, and glass, foam and glowing planes from the ones that light
  themselves, whose albedo, normal and smoothness are worked back from how they answer the sun (`Dxbc/SunLight.cs`).
  `frostbite_decal.shader` draws them all: how much of the surface is there and how much shows through it are apart.
  Texture arrays (a cliff's four kinds of rock detail) load as arrays, and a program picks the layer a pixel reads.
  A section whose shader can't be read keeps what name matching gives it.
- **Live indirect light** - Enlighten's baked data isn't read. A game with `LiveIndirectLight` gets
  `FrostbiteIndirectLight` in its place (DDGI): light probes cast rays through the level's collision every frame,
  gathering the sky, the sun and the lamps on what they hit and the light the probes there already have, and fill the engine's
  `IndirectLightVolume`s, so everything the engine lights takes its ambient from them. A coarse grid covers the play
  area and a fine one goes with the camera. Rays don't know of glowing surfaces, so in a level with no sun, an
  interior lit by its panels, the ambient light falls on everything they hit instead. A level with neither sun nor lamps
  keeps its flat ambient light.
  Other games light what's under cover with `FrostbiteBounceProbes`, traced once. No bake is needed for either.
- **Texture size** - textures made from data can't be evicted, and a level holds thousands of 2048 maps, so BF4's level
  textures load at most as many texels as a 512 square, terrain's as a 1024 one (the top mips are skipped; a long
  strip, a ticker's line of text say, keeps its height); weapons, characters, the UI and sky panoramas keep
  every mip. Operation Locker builds in ~20 s.
- **Visual environment** - the level's `VisualEnvironmentBlueprint`s (`Formats/Levels/LevelEnvironment.cs`): the
  visible ones (entity `Enabled`, `Visibility` > 0) apply in priority order over the one with the most components
  (Operation Locker's panopticon and sun-off ones start invisible). Read: outdoor light (sun rotation and colour),
  Enlighten's sky box colours (the ambient), fog with height fog, the sky (`PanoramicTexture`, its UV window,
  rotation in radians, tiling, `BrightnessScale`), tonemap (exposure limits, bloom), colour correction, vignette,
  dynamic AO and wind. The panorama is drawn by `frostbite_sky.shader` (u: bearing plus rotation over a full turn;
  v: the UV window's rows are elevations, 1 straight up, 0 the horizon and -1 straight down, by angle, with the image's
  top row at the highest) as a mount material (`{level}_sky`); the post effects go on an unbounded post-process volume.
- **Interiors** - a game with `AreaEnvironments` (SWBF2) switches to an area's environment while the camera is in it
  (`Formats/Levels/LevelReader.Interiors.cs`): an `AreaProximityEntityData` is linked to boxes, spheres and outlines, and
  its value, 1 inside them and falling to 0 over `ProximityDistance`, is the `Visibility` of a visual environment. Such an
  environment changes only the fields its components list in `PropertyOverrides`. `FrostbiteWeather` lays them over the
  level's by priority: exposure, fog, colour grade, sky, and the sun put out in rooms it can't reach, though the light
  probes keep the sun outside. Areas that logic starts, one for each time of day, use the preferred one.
- **Light units** - older Frostbite games give lights relative to each other (BF4: `SunColor`, `BrightnessScale`,
  `MinExposure`/`MaxExposure`); later ones use physical units: the sun's `SunIntensity` in lux, the sky's `LuminanceScale`
  and the fog's and sky box's colours in nits, the camera's `MinEV`/`MaxEV` as EV100. Which one a level uses is read from
  its components, not set by game. Physical units are brought to the scene's scale in `LevelEnvironment.Units.cs`: divided by
  what the camera shows as white at the middle of the level's exposure range (`1.2 x 2^EV100`), the sun's lux over pi
  first, with the range as exposure limits either side of 1, moved by `ExposureCompensation`, which the engine adds after
  holding the exposure to its range. Their ambient, and the cube the engine's image based light
  takes, come from the sky panorama as it's drawn (`FrostbiteSkyLight`), not the Enlighten sky box, whose values needn't
  match the sun's; the sky box counts only where it's the brighter, as round an interior.
- **Tonemapping** - a level whose colour correction gives an `HdrColorGradingLut` (most of SWBF2's) is mapped to the screen
  as the engine's own shaders do it, its `TonemapMethod` and `ColorGradingTexture` left out (`Formats/Levels/DisplayGrade.cs`).
  The exposed light, 1 being 100 nits, indexes that 33 x 33 x 33 cube by its ST 2084 codes, and the cube holds the graded
  light in the same codes (10 bits a channel, green running up the rows). The colour correction's sliders act on those
  codes. The result is bleached as it brightens (in ICtCp), then rolled off above a quarter of the screen's white, its hue
  kept: a low orange sun comes out peach, not red. All of it is baked into one lookup as the level loads, drawn by
  `frostbite_grade.shader` as the `CurveMaterial` of s&box's `Tonemapping` (a mount material, `{level}_displaygrade`). Levels
  without one, all of BF4's among them, take the s&box curve nearest their `TonemapMethod`, their sliders and their cube.
- **Lamps in physical units** - SWBF2 places its lights as `Pbr{Sphere,Tube,Spot,Rectangular}LightEntityData`
  (`Formats/Levels/LevelReader.Lamps.cs`): `Intensity` in lumens times a colour that isn't normalized, which is spread over
  the angle each shape shines into and brought to the scene's scale as the sun's is. They fall off as
  `1 / (d^2 + AttenuationOffset)`, in meters, and end at `AttenuationRadius`. A tube is lit as a point and a rectangle as a
  cone.
- **Lamps, water and effects** - point and spot lights are placed as the level has them, some moved by its sequences. Water
  is s&box water bodies with the game's foam and shallows, boats riding its waves. Particle effects, ambient sound by area,
  wind, sun flares and the movies on screens are played from the game's assets.
- **Destruction and events** - props with health change looks and break into their parts, glass shatters, and barrels burn
  and explode (`FrostbiteDestructible`, `FrostbiteExplosive`, `FrostbiteGlass`). Small loose ones are networked sandbox props
  (`FrostbiteProps`). The level's logic (`FrostbiteLogic`) runs its timelines, so BF4's levolution (Siege of Shanghai's
  skyscraper, `mp_naval`'s storm) can be set off and reset from its menu.
- **Lifts and prompts** - the logic's prompts (`GameInteractionEntityData` with a text id, like `ID_M_HUD_ELEVATOR`) are
  pressable and send their `OnInteraction`. BF4's lifts are a cab at each end of the shaft (`pf_elevator_03_teleport`):
  the button starts a 12 s sequence that closes both cabs' doors, swaps whoever stands in one cab's box with whoever stands
  in the other's (`TeleportAreaEntityData`, its `SourceArea` and `TargetArea` linked through each cab's interface to its
  OBB) and opens the doors. The far cab is placed by an interface value (`LinearTransform (...)` in the prefab's
  interface fields, passed down through each instance), and which side of a cab has working doors by bools passed into
  it, folded to their start values (`SyncedBool` -> `BoolHub` -> `Not`). A reference whose `Enabled` follows a bool the
  logic sets is switched with it (Siege of Shanghai's rubble appears as the skyscraper falls); compares flagged
  `TriggerOnStart` fire as the level starts, and an `EventSwitch` steps through its outputs.
- **Automatic doors** - doors that open while a player stands in a box beside them, and close once the last one has
  left (`Formats/Levels/LevelReader.AutomaticDoors.cs`, `FrostbiteAutomaticDoor`). BF4 wires each up in its own prefab: a
  `GeometryTriggerEntityData` linked to an `OBBData`, whose `OnEnter`, or a compare of its count of players, starts the
  sequences that move the leaves. What leaving starts says when the door closes; where it starts nothing, the one sequence
  opens and closes it (speed gates). SWBF2's are worked by a shared prefab (`GameConventions.DoorController`) given the box,
  the leaves, how far each slides, along which axis and in what time. Its doors can be a team's, opening from that team's
  own box, or one way, each team having a box on its side; the player's team comes from `FrostbiteCapturePoint.TeamOf`,
  which a game mode sets, and until one does a team's door opens for anyone. Their sounds (`DiceSoundEntityData`) are one
  asset that answers to `Open` and `Close`: a shared patch whose samplers the asset's `NodeConfigs` give their waves, pitch
  and amplitude. A door on something that moves (Siege of Shanghai's skyscraper) goes with it. Doors the files lock, or
  leave to prompts and game modes, stay as placed.
- **Ladders** - a model whose entity carries a `LadderComponentData` (`objects/props/ladderset_02/...`, placed alone or
  in a static model group) gets a trigger tagged `ladder` over its bounds, which the player controller's ladder mode
  climbs. The mode faces the climber along the box's thinner horizontal axis, so the box is deepened by a player's
  reach on both sides, kept wider than it is deep, and stands a little above the top rung so feet clear the landing.
- **Flags** - one mode's capture points (Conquest Large's where the level has it; a level holds every mode's): each
  `CapturePointEntityData` in a mode's flag prefab (`cq_capturepointprefab_bf4_a` names flag A; HQs can't be taken), its
  area the outline the level links to the prefab, and its timings. A flag's height follows how far the point is taken,
  through the sequence its capture progress feeds, and its cloth shows the holding side's faction (the level's
  `DefaultTeam1Faction`/`DefaultTeam2Faction`) by the colour map its variation names in the level's mesh variation
  databases. The Flags menu hands a point to a team, or resets them all. A game mode drives them through
  `FrostbiteCapturePoint`: `SetState`/`SetOwner`, or setting `FrostbiteCapturePoint.TeamOf` so players standing in an
  area take it - winding the enemy's flag down, then raising their own, faster the more of them there are.
- **Spawn points** - conquest's soldier spawns (`CharacterSpawnReferenceObjectData` in its HQ and flag prefabs), or
  every spawn on a level without conquest. Other modes park some of theirs until the game moves them (rush's bases
  sit under Operation Locker's mountain, deathmatch's float off the map).
- **Terrain** - the layer's `TerrainEntityData` names the `TerrainData`, whose streaming tree
  (`Formats/Levels/TerrainReader.cs`) lists the height tiles as (size, chunk guid) records: 133 x 133 u16 heights
  (128 cells, 2 border samples before and 3 after, so neighbours share 5), padded to 37,759 bytes, then masks; or four
  children packed together after their parent. SWBF2 also stores tiles inside the tree itself, 137 samples wide. Some terrains (Silk Road, Final Stand's `xp4_subbase`) use 69 x 69
  tiles (64 cells); the width isn't read from the data, so tiles are placed at each width and the one that places
  the most wins. Heights are fractions of the terrain's height range (a float at 0x2F
  of the tree: 1024 or 2048 m). The table's node flags aren't decoded, so each tile is placed from its data: LODs
  are point sampled (every second sample of a child is its parent's) and neighbours' shared borders are identical.
  Walking those links places every tile; the result spans the level's `WorldSizeXZ`. Trees stand within 0.1-0.4 m of
  it on Zavod 311, Golmud Railway, Lancang Dam, Paracel Storm and Dawnbreaker. It's one model per level
  (`{level}_terrain`, registered like the meshes so scenes reference it by path), a mesh per square km with mesh
  collision, holes where the heights leave them, and short skirts to hide cracks where resolutions meet. Its texture is
  the one its layers use most, with another on steep ground.
- **Menu name and thumbnail** - the level's description (`{level}/description_win32`) names it by string id
  (`ID_M_LEVELNAME_MP_SIEGE`), looked up in the game's English text (`Formats/Localization.cs`: `localization/fs_us_loc`,
  an `FsUITextDatabase` whose binary chunk lists (id hash, offset) pairs and byte strings, the hash being
  `h = 0xFFFFFFFF; h = h * 33 + c`; its histogram chunk maps bytes 0x80+ to characters). The thumbnail is the level's
  loading screen (`levels/mp/mp_siege/ui/mp_siege_loading01`, or another loading image in the level's `ui` folder -
  the expansions name theirs differently), else its menu thumbnail, else (Night Operations, Community Operations)
  the event's quick match image. Both show in the main menu's map picker. Battlefront II has no picture of any map, so
  its maps are listed without one.

Not read yet: the terrain's layer masks (which blend its textures tile by tile), Enlighten's baked lighting, and vehicles
beyond their models, which can't be driven. Materials in neither a mesh variation nor the shader database fall back to name
matching and can pick a window atlas or glass mask.

## Layout

```
Frostbite/                     s&box project (open frostbite.sbproj in the editor)
  Assets/shaders/frostbite/    frostbite_model.shader - unpacks Frostbite's packed texture layouts; others for sky, glass, water, decals, particles...
  Code/
    Formats/                   engine-independent Frostbite reader (no s&box dependency)
      FrostbiteFormats.cs      the reader interfaces a game's formats are picked through (data layout, MeshSet, texture, materials)
      Fb2013/                  early Frostbite 3 (BF4, BFH): SuperBundleFileSystem, its MeshSet, texture and material readers, and its own indexes (mesh variation databases, level shader databases)
      Fb2017/                  late Frostbite 3 (SWBF2, BFV): ManifestFileSystem and its MeshSet, texture and material readers, and its level render databases
      Dxbc/                    the games' compiled pixel shaders: bytecode, expressions, and their translation to HLSL
      Compression/             managed ZStd and LZ4 decoders (native DLLs can't be used in s&box)
      FileSystem/              what both data layouts share: CAS archives, bundles, delta patches
      Ebx/                     self-describing EBX v2/v4 reader
      Resources/               MeshSet and texture models (and the readers' shared parts), vertex decoding, shader blocks, skeletons
      Ant/                     ANT animation banks, clip decoding (Frame/Raw/DCT/Curve), posing a skeleton
      Audio/                   EA SNR/SNS decoding, sound waves, sound patch (audio graph) evaluation, weapon sound mixing
      Levels/                  level reader: placed meshes, visual environment, lamps, logic, doors, destruction, capture points, combat areas, spawn points; terrain
      Effects/                 particle effect emitters
      Ui/                      the games' UI: widgets, styles, fonts, vector shapes, icons
      Video/                   EA movie container and VP6 decoding
      GameConventions.cs       the paths, names and limits a game follows that its files don't state
      Localization.cs          the game's UI text
    Resource/                  s&box loaders: models, textures, materials, ragdolls
    Mounts/
      Frostbite/               FrostbiteGameMount - the shared base mount; FrostbiteLevelLoader - levels as scenes; the shared weapon, HUD, level and lighting components
      Swbf2/                   Mount + weapons, first person rig and view models, sounds
      Bf4/                     Mount + weapons, first person rig and view model / gun model builders, sounds, soldiers
        Formats/               (in each game's folder) its conventions and the readers only it uses
  Editor/                      frees a level's resources once its last tab closes; an optional lightmap baker
Tools/FrostbiteExplorer/       console tool using the same Formats code, for exploring game data outside s&box
```

## Adding a Frostbite game

1. Pick its generation's formats: games with a `layout.toc` manifest and install-chunk catalogs (SWBF2, BFV, Squadrons)
   start from `Fb2017Formats.Default`; games with `Win32/*.toc` + `*.sb` superbundles (BF4, BF Hardline, PvZ GW) from
   `Fb2013Formats.Default`.
2. Where one of its formats differs, write a reader for it in its generation's folder (derive from `MeshSetReader` /
   `TextureReader` and override the part that changed) and swap it in: `Fb2013Formats.Default with { Texture = ... }`.
   Keep game and version checks out of the shared code.
3. Add `Code/Mounts/<Game>/Mount.cs` deriving from `FrostbiteGameMount` with the ident, title, Steam app id, formats and a
   `RequiredFile` that shows the game is there, and list the ident under `Mounts` in `frostbite.sbproj`. That alone
   registers its models and textures.
4. Put the paths, names and limits its files don't state in a `GameConventions` (`Mounts/<Game>/Formats/`), returned from
   `Conventions`. Shared code reads those and never tests which game it's running for.
5. Override `RegisterGameContent` to register its levels (`RegisterLevels`), weapons and sounds.

Compression types handled: ZStd (0x0F), LZ4 (0x09), uncompressed. Oodle (later games) and ZLib aren't implemented.

## FrostbiteExplorer

```
cd Tools/FrostbiteExplorer
dotnet run -c Release -- --game bf4 find t90           # search ebx/res names
dotnet run -c Release -- --game bf4 dump <ebx name>    # dump an EBX partition
dotnet run -c Release -- --game bf4 meshall 500        # validate 500 random meshes
dotnet run -c Release -- --game swbf2 weapons          # list SWBF2 weapon stats (also works with --game bf4)
dotnet run -c Release -- --game bf4 levellist          # every level with its name id and loading screens
dotnet run -c Release -- --game bf4 terrainall         # every level's terrain: tile width, tiles placed, patches
dotnet run -c Release -- --game bf4 sbpatch <sb> [i]   # rebuild one delta-patched bundle and check its sizes
dotnet run -c Release -- --game bf4 translate <level> [mesh]  # translate a level's pixel shaders, check them and count what fails by cause (HLSL=1 prints them)
dotnet run -c Release -- --game swbf2 programs <level> [filter]  # the same for a level of either game, through the shared materials
dotnet run -c Release -- --game swbf2 rvm <level> <mesh>  # the passes and parameters SWBF2's render database gives a mesh
dotnet run -c Release -- --game swbf2 programdb <filter> [folder]  # the engine's own shaders by name, disassembled into a folder
dotnet run -c Release -- --game swbf2 gradescan        # every visual environment's tonemap method and grading cubes, counted
dotnet run -c Release -- --game swbf2 cuberamp <texture...>  # a grading cube's greys and the ramps of its edges
dotnet run -c Release -- --game bf4 combatareas <level>  # a level's combat areas
```

It targets .NET 11. There are many more commands; `Tests.cs` lists them all.

`--game` is `swbf2` (default) or `bf4`. Set `SWBF2_PATH` / `BF4_PATH` if a game isn't in the default Steam folder.

## Credits

Knowledge of Frostbite's file formats comes from [FrostyToolsuite](https://github.com/CadeEvs/FrostyToolsuite).

## License

[MIT](LICENSE). Code from other projects is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The games' own content
isn't covered: it belongs to its owners.
