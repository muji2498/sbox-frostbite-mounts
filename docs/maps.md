# Maps

How the mounts turn a game's levels into scenes. Source files are under `Frostbite/Code/`, shaders under `Frostbite/Assets/shaders/frostbite/`.

**Battlefield 4**'s 41 levels are scenes (`mount://bf4/levels/mp/mp_siege/mp_siege.scene`): the 11 multiplayer and
7 campaign ones, and the expansions' 23 (China Rising to Community Operations and the Night Operations event, under
`xp{n}/levels/{folder}/{file}`, e.g. `xp1/levels/xp1_001/xp1_001` is Silk Road). **Battlefront II**'s 40 are its multiplayer maps, space battles and the
seasons' (`s{n}/...`, e.g. `s1/levels/crait_01/crait_01`); its campaign isn't loaded. **Garden Warfare 2**'s 21 are its
hubs (`levels/level_fe_hub/level_fe_hub` is the Backyard Battleground) and the maps of its modes. A level's scene holds its preferred
game mode, and each other mode is a scene below it (`{level}.scene/{mode}.scene`).

They are built from the level's data (`Formats/Levels/LevelReader.cs`). As a level is played, its scene is built with the
terrain, the lights, the meshes the level animates or recolours, and those within 50 m of one of its spawn points or that take
up a good part of the view from there (`FrostbiteLevelLoader.Meshes.cs`). `FrostbiteStreaming` then places the
others a few a frame, those that stand out most to whoever is in the level first, reads what the buildings break into, and
opens the other spawn points. What looks at the whole level waits for it: the light probes, the navmesh and the second
drawing of the sky occlusion. Each player's machine brings in its own, from the list of what the host still had to come
when they joined. What the host breaks before a player's machine has it in is broken there as soon as
it is. A level opened in the editor, not played, is built whole.

- **Static meshes** - the level (`LevelData`) loads its PC sub levels (`SubWorldReferenceObjectData`: CONTENT,
  Gen4_content), each made of layers (`WorldPartData`) of reference objects: object blueprints (static models, trees,
  cable proxies) and prefabs, placed by their blueprint transforms. Most props are batched in each world's static model
  group: members without collision list their instance transforms; the rest leave them to the group's havok asset
  (`StaticModelGroup_Physics_Win32`), a static compound shape whose 64 byte instances hold a qs transform (position,
  quaternion, scale) and user data `firstPart | partCount << 24` - the member's `PhysicsPartRange`. Siege of Shanghai
  is 12.5k meshes of ~970 models. Without shapes from the game, meshes over ~1m collide with their own surface instead of a
  hull (a hull seals a wall's doorway).
- **What a level loads by option** (Garden Warfare 2) - a sub world can say which options it's for
  (`SubWorldInclusionSettings`): the game mode, the time of day, who hosts the match. `GameConventions.LevelOptions` has the
  one a level is read for, by day where it has the choice. The hubs load day and night both and pick as they start, so their
  nights are left out by name (`SkippedSubWorldEndings`). Its layers place objects in prefabs of prefabs, and its spawns are
  `AlternateSpawnEntityData`, found through a layer's logic.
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
  which caches what it built), and moves each material to its copy, with the progress on screen. What the level
  starts with is compiled first, and the rest together once it's all in: a copy takes about as long to compile however few
  programs it holds. What only shows once a prop breaks is compiled with the rest.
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
- **Baked light** - BF4's rooms take their indirect light from the probes Enlighten baked it into (`Formats/Fb2013/EnlightenReader.cs`).
  A level's `StaticEnlightenEntityData` names the resource that holds the light and the scene that says where its probes
  are: boxes split into cells, each cell naming a probe, and a probe being a vector and a mean for each colour, the sky's
  light among it, and the same for how much of the sky is seen. Where boxes overlap the one with the higher priority
  counts. The sets that cover the open map with cells tens of metres wide are left out: there the sky lights things, with
  `FrostbiteSkyOcclusion`. A level can name another platform's light too; the one that counts is of a scene its
  `DynamicEnlightenEntityData` loads. `FrostbiteBounceProbes` puts the light in its own grid, and traces what's under
  cover but in no room of the game's, or everything in the few levels whose light is all live and so has none baked. The
  live light that Enlighten has beside the baked isn't read. A probe in Garden Warfare 2 (`Fb2014EnlightenReader`) is nine
  rows of red, green, blue and sky: the mean, what's added along x, y and z, and five of finer detail, which are left out.
- **Lightmaps** - what never moves in a BF4 level is lit from lightmaps in the same assets: how bright the light is (16 bits,
  in sixteenths), the shares of it that are red and blue, the way it comes from, and how much of the sky is seen. The light
  has the sky's in it, so it stands in for the flat ambient light, and only the sun and the lamps are added. A mesh has a UV
  of its own for it (vertex usage 0x2A), and the scene the scale and offset of each placed mesh's part, by a hash of the
  mesh asset's id and where it stands (`EnlightenKey`). `FrostbiteLightmaps` gives `frostbite_model.shader` the list of
  parts, and each renderer's tint is its place in the list: nothing is coloured by it, and meshes alike are still drawn
  together. It lights the level while it's played; a level the mount has baked itself keeps that bake. In Garden Warfare 2
  the light is one texture of colours (RGB9E5), its direction is along x, y and z rather than z, y and x, and the hash takes
  a mesh's rotation without its scale. The terrain has places in it too, which aren't read.
- **Reflections** - a level's `IndirectCubeMapData` are boxes round its rooms, each reflecting a cubemap taken from its middle,
  along the box's own axes. The baked light lists the cubemaps in the order the level loads the boxes, and doesn't say whose
  each is: `LevelReader.ReadReflections` pairs the lists where they agree on how wide every cubemap is, or else each layer's
  boxes where those widths come one after another in just one place, and leaves out the rest. They're the engine's
  `EnvmapProbe`s, so everything it lights reflects them.
- **Live indirect light** - SWBF2's baked light isn't read. A game with `LiveIndirectLight` gets
  `FrostbiteIndirectLight` in its place (DDGI): light probes cast rays through the level's collision every frame,
  gathering the sky, the sun and the lamps on what they hit and the light the probes there already have, and fill the engine's
  `IndirectLightVolume`s, so everything the engine lights takes its ambient from them. A coarse grid covers the play
  area and a fine one goes with the camera. Rays don't know of glowing surfaces, so in a level with no sun, an
  interior lit by its panels, the ambient light falls on everything they hit instead. A level with neither sun nor lamps
  keeps its flat ambient light.
  Other games light what's under cover with `FrostbiteBounceProbes`. No bake is needed for either.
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
  A sky whose `SkyType` is 1 (all of Garden Warfare 2's) is a lat-long picture of everything round the level, `HdriTexture`:
  the zenith along its top, straight down along its bottom, and `u = 0.5 - (bearing - HdriRotation) / 360`, the bearing being
  the way `SunRotationX` turns. Its `SkyGradientTexture` is the same picture blurred, laid the same way. The scene's sky cube is
  made of that, which gives reflections and the fog their colours by where one looks.
- **Distance fog** - runs from `Start` to `End`. With `FogGradientEnable` its colour is the sky gradient's, not `FogColor`. It
  thickens along `Curve`, a cubic; a game with `FogFollowsCurve` (Garden Warfare 2) has the power that meets the curve half way
  and the curve's end as the most it hides, the others thicken evenly.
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
  `frostbite_grade.shader` as the `CurveMaterial` of s&box's `Tonemapping` (a mount material, `{level}_displaygrade`).
  Garden Warfare 2 has no HDR cubes; its lookup (`BakesFilmCurve`) is its engine's Tonemap shader: the film curve of the
  `TonemapMethod`, then the `ColorGradingTexture` cube, then the sliders, both on sRGB codes. Other levels
  without an HDR cube, all of BF4's among them, take the s&box curve nearest their `TonemapMethod`, their sliders and their cube.
- **Lamps in physical units** - SWBF2 places its lights as `Pbr{Sphere,Tube,Spot,Rectangular}LightEntityData`
  (`Formats/Levels/LevelReader.Lamps.cs`): `Intensity` in lumens times a colour that isn't normalized, which is spread over
  the angle each shape shines into and brought to the scene's scale as the sun's is. They fall off as
  `1 / (d^2 + AttenuationOffset)`, in meters, and end at `AttenuationRadius`. A tube is lit as a point and a rectangle as a
  cone.
- **Lamps, water and effects** - point and spot lights are placed as the level has them, some moved by its sequences. Water
  is s&box water bodies with the game's foam and shallows, boats riding its waves. Particle effects, ambient sound by area,
  wind, sun flares and the movies on screens are played from the game's assets.
- **Destruction and events** - props with health change looks and break into their parts, glass shatters, and barrels burn
  and explode (`FrostbiteDestructible`, `FrostbiteExplosive`, `FrostbiteGlass`). BF4's buildings come apart wall by wall
  (`FrostbiteStructure`, see below). Small loose ones are networked sandbox props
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
  (`Formats/Levels/TerrainTree.cs`) holds a quadtree for each of the terrain's rasters: heights, layer masks, colours,
  materials and destruction depth. The height tree's header gives its tiles' width in samples, the border they share with
  their neighbours and the height that the greatest u16 stands for; each of its nodes gives a tile's box, whether its
  samples of 0 are holes, and whether its heights are there in the tree or streamed. Tiles are 133 samples wide on most
  Battlefield 4 maps and 137 on most of Battlefront II's, but 69, 261 and 265 are used too. After the rasters come the
  streamed nodes, in the same quadtree: a chunk with the node's own tile, and for some another with the four below it, the
  last quadrant's first. A chunk's heights come before its masks and colours, so only the height tree is needed to read
  them. The finest tile at each spot becomes the ground (`Formats/Levels/TerrainReader.cs`). It's one model per level
  (`{level}_terrain`, registered like the meshes so scenes reference it by path), a mesh per square km with mesh
  collision, holes where the heights leave them, and short skirts to hide cracks where resolutions meet. Four heights are
  drawn as two triangles that meet along the line from the first corner to the last, as the game's are, so what's laid on
  the ground lies flat on it.
- **Terrain layers** (Battlefield 4) - the terrain's ground is up to 13 layers (grass, gravel, asphalt...) laid over one
  another, each as far as its mask says. The mask tree gives each of its squares the layers in it, and for those that don't
  fill it a tile of bytes; a layer marked as finest there goes for the squares below too, which leave it out. The colour
  tree is a tint laid over them all. `Formats/Levels/TerrainLayerMap.cs` packs both into atlases with an index the pixel
  shader finds a place in the world by. The game has a compiled shader for each set of layers that meet somewhere
  (`TerrainLayerCombinationsResource` lists them): one that draws their look into a virtual texture, and for most another
  that adds detail within some metres of the camera. A layer looks the same in every shader it's in, so each is taken out
  of one (`Formats/Dxbc/TerrainLayerPass.cs`, `Formats/Levels/TerrainLayers.cs`) and a level's are written out as a single
  HLSL program (`Formats/Levels/TerrainProgram.cs`, over `frostbite_terrain.hlsl`), which draws them from the top down and
  stops where nothing under shows. It's compiled ahead of the level's other shaders; until then, and on Battlefront II,
  whose terrain shaders aren't read, the ground has the texture its layers use most, with another on steep ground.
- **Roads and rivers** (Battlefield 4) - what's laid over the ground is a mesh of its own, the terrain's `.decals` resource
  (`Formats/Fb2013/TerrainDecalReader.cs`), in three sets: flat ones seen from above, which the game draws into the
  ground's virtual texture (roads, tracks), near ones that are drawn over that within some metres of the camera (lane
  markings, kerbs, the wet edge of a shore), and the surfaces of rivers, lakes and seas. Each is drawn by a compiled shader
  that the level's shader database names, and has the vertices that shader reads. `Formats/Levels/TerrainDrape.cs` cuts the
  flat ones along the ground's triangles and lays them on it, settles the near ones the same way unless they're on
  something over the ground, a bridge say, and gives the water its depth, by which it fades out along its shores. They're
  one model per level (`{level}_terrain_decals`), drawn with the game's own shaders over
  `frostbite_ground_decal.shader` and `frostbite_ground_water.shader`. This water is only seen: bodies that things float in
  are placed by the level.
- **Grass and ground cover** (Battlefield 4) - grass, plants, stones, litter and pictures of far trees aren't placed one by
  one: the terrain's `.visual` resource (`Formats/Fb2013/TerrainScatterReader.cs`) lists for each layer which meshes grow on
  it, how thickly and how big, at each of the game's four settings. The terrain is halved into ever smaller squares, and a
  mesh stands in those of its own levels while the camera is near enough to them; each level after its first adds more of it
  closer by. How thickly things grow in a square comes from the layers' masks through the game's own mask shaders, run on
  the processor (`Formats/Levels/TerrainGrowth.cs`), less what roads and other decals keep off.
  `Formats/Levels/TerrainScatterer.cs` stands them on the ground there, the same each time, though not in the very places the
  game has them: it draws lots by its own numbers. The `FrostbiteGroundCover` component does that on worker threads for the
  squares round the camera while the game runs, and draws them as instances over `frostbite_scatter.shader`, which turns the
  pictures of trees to the camera, sways them in the wind and shrinks them away at the end of their reach. How much of it
  there is follows s&box's graphics quality, each preset being the game's setting of the same name, and changes with it
  while a level is played. A mount can't read the preset, only the console variables it sets, so it goes by how many
  cascades the shadow quality allows the sun (`r.shadows.csm.maxcascades`, one to four). The meshes' shaders take the
  colour of the ground under them, given here as the mean of the layer's.
- **What the ground is made of** (Battlefield 4) - the material tree (`Formats/Levels/TerrainMaterials.cs`) has a grid of
  materials for each of its squares, a sample a metre on most maps, run-length encoded with four bits to a sample. They
  pick from up to 16 materials listed after the squares, each a packed `MaterialDecl`: its second byte from the top is the
  material's number, the same in every level, and the top one the physics property that damage goes by. The level's
  material grid (`{level}/materialgrid_win32`) doesn't name them, but gives each pair the effects and sounds of one hitting
  the other, and those say what they are (`fx_impact_s_gravel`). `Bf4Conventions.MaterialSurfaces` gives each number the
  engine's surface nearest to it, and each triangle of the terrain's collision has its own, so steps and impacts on grass,
  dirt and tarmac sound and look different. The engine has none for sand, gravel, mud or snow, which are dirt, and
  concrete's is its default one.
- **What objects collide as** (Battlefield 4) - an object's blueprint lists its rigid bodies, each for a role
  (`RigidBodyType`: what things bump into, what a character does, what shots hit), and their shapes are in the Havok resource
  beside its mesh (`{x}_physics_win32`, res type `91043F65`), a 32-bit packfile (`Formats/Fb2013/HavokImage.cs`,
  `CollisionReader.cs`). Things bump into convex hulls, boxes and capsules, which have a skin around them as thick as their
  radius; shots hit a packed triangle mesh that follows the object's surface with a fraction of its triangles, each of them
  with its own material. Shapes are numbered by the mesh's parts, so pieces that break off take theirs with them. A model has
  one set of shapes for everything, so what stays put collides as shots see it, less its leaves and its panes of glass, and
  what can move as things bump into it, since the engine moves only solid shapes. An object whose blueprint has no physics is
  passed through: decals, vines, heaps of dirt, the mountains and clouds on the horizon.
  Garden Warfare 2's shapes are Havok 2013's newer kind (`Fb2014CollisionReader`), its bodies are in the blueprint's physics
  component, and what shots hit is one of the shapes of the body things bump into. Its materials have no names, so all of it
  is the engine's default surface.
- **How buildings come apart** (Battlefield 4) - a `BreakableModelEntityData` is a building or a wall whose mesh, collision
  and blueprint number its pieces alike (`BreakablePartComponentData`). Which of them hold on to each other, and what each is
  made of, is in a Havok Destruction resource beside the mesh (`{x}_physics_win32`, res type `4864737B`,
  `Formats/Fb2013/StructureReader.cs`). The strengths in it are all zero: a piece's is its `HealthPercentage`, in points of
  damage, and the material grid says what a hit counts for, so concrete shrugs off bullets and most grenades, a rocket
  takes out the piece it hits, and C4 needs to be near. `FrostbiteStructure` puts the pieces in the whole's place at the first
  hit that counts. One that breaks takes its glass with it, and where it's marked `DestroyNearbyStaticEntities` the fixed
  objects standing on it, but for those marked `ExcludeFromNearbyObjectDestruction` (`FrostbiteFixture`): a radiator goes
  whole, a mesh of all of a building's window frames part by part. The game works out which those are as it runs, and so does the
  mount, by what fits in the piece and touches it. Pieces that nothing holds to a `Fixed` one any longer come down too, breaking
  as they go. Each leaves its effects, bars and edges, and rubble: a `DebrisClusterData` is a mesh of lumps, of which the
  Havok resource gives each piece its cluster and how many (`FrostbiteDebris`). Everything a break needs is read with the
  level. Not read: the jagged models along a crack's edge, and the volumes that mask out a wall's paint around it.
- **Menu name and thumbnail** - the level's description (`{level}/description_win32`) names it by string id
  (`ID_M_LEVELNAME_MP_SIEGE`), looked up in the game's English text (`Formats/Localization.cs`: `localization/fs_us_loc`,
  an `FsUITextDatabase` whose binary chunk lists (id hash, offset) pairs and byte strings, the hash being
  `h = 0xFFFFFFFF; h = h * 33 + c`; its histogram chunk maps bytes 0x80+ to characters). The thumbnail is the level's
  loading screen (`levels/mp/mp_siege/ui/mp_siege_loading01`, or another loading image in the level's `ui` folder -
  the expansions name theirs differently), else its menu thumbnail, else (Night Operations, Community Operations)
  the event's quick match image. Both show in the main menu's map picker. Battlefront II has no picture of any map, so
  its maps are listed without one.

Not read yet: the layer masks of Battlefront II's terrain, its baked lighting, Garden Warfare 2's water and the rooms that
reflect themselves there, and vehicles beyond their models, which can't be driven. Materials in neither a mesh variation nor the shader database fall back to name
matching and can pick a window atlas or glass mask.
