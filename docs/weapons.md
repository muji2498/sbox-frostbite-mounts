# Weapons

How the mounts build a game's weapons. Source files are under `Frostbite/Code/`, shaders under `Frostbite/Assets/shaders/frostbite/`.

## Weapon animation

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
gun arrives and fitted to the zoom time), holds its `ZoomPose`, fires with the bank's `zoomFire` (else the hip
fire laid over that pose), works a sniper's bolt with `ZoomBoltAction`, and drops with `ZoomOut`. The cone shrinks to
the gun sway's aimed cone (`Stand.Zoom`) and the crosshair hides. Reloading drops the aim. Not modelled: the aimed move
speed, and optics other than what a gun comes with (guns come with their iron sights).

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
DCT, Curve and Vbr codecs, full and additive. Some of Battlefront II's Vbr clips with over 256 values in their palette
aren't laid out as their header says, and aren't decoded. Of the games' third person body animation only Battlefront
II's combat rolls are used, and the rest of BF4's state machine (sprint transitions, stances) isn't, so **Anims** is ⚠️
in the [support table](../README.md#supported-games).

## Launchers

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
explosion's `BlastDamage` and `BlastRadius` (the engine's medium explosion). The blast carries the material it hits with
(`FrostbiteBlast`), by which a level's material grid says what it does to a wall. The round in flight is the game's own mesh.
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

## Shared by both games

A gun whose own rig can't be built gets a procedurally animated view model: deploy swing, spring recoil scaled per weapon
type, bolt and pump cycling, magazine and shell-by-shell reloads timed to the game's reload times, idle breathing, walk
bob and camera lag.

In third person the holder's animgraph animates the body from the weapon's hold type (rifle, shotgun, pistol) and events.

## Weapon sounds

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

Waves are EA SNR/SNS streams. Weapons and ambience use PCM16 and EA-XAS; speech is EALayer3 (MP3 granules in EA's own
frames) in Battlefront II, and mostly Speex in Battlefield 4.
Not modelled: the subwoofer feed, magazine rattle loops, the distance and indoor variants (others hear the close shot,
attenuated by s&box), and the sniper bolt and pump sounds, which aren't cued from the bolt clip's sequence.
