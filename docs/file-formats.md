# File formats

How the shared reader is laid out, what's particular to Battlefield 4's files, and the tool for exploring them. Source files are
under `Frostbite/Code/`.

## Code layout

```
Frostbite/                     s&box project (open frostbite.sbproj in the editor)
  Assets/shaders/frostbite/    frostbite_model.shader - unpacks Frostbite's packed texture layouts; others for sky, glass, water, decals, particles...
  Code/
    Formats/                   engine-independent Frostbite reader (no s&box dependency)
      FrostbiteFormats.cs      the reader interfaces a game's formats are picked through (data layout, MeshSet, texture, materials, baked light, terrain decals and scatter, collision, how buildings come apart)
      Fb2013/                  early Frostbite 3 (BF4, BFH): SuperBundleFileSystem, its MeshSet, texture, material, baked light, terrain decal and scatter readers, its Havok collision and destruction, and its own indexes (mesh variation databases, level shader databases)
      Fb2014/                  Frostbite 2014 (PvZ GW2), where it differs from Fb2013: its MeshSet, texture, baked light, terrain and collision readers, and its G-buffer
      Fb2017/                  late Frostbite 3 (SWBF2, BFV): ManifestFileSystem and its MeshSet, texture and material readers, and its level render databases
      Dxbc/                    the games' compiled pixel shaders: bytecode, expressions, and their translation to HLSL
      Compression/             managed ZStd and LZ4 decoders (native DLLs can't be used in s&box)
      FileSystem/              what both data layouts share: CAS archives, bundles, delta patches
      Ebx/                     self-describing EBX v2/v4 reader
      Resources/               MeshSet and texture models (and the readers' shared parts), vertex decoding, shader blocks, skeletons
      Ant/                     ANT animation banks, clip decoding (Frame/Raw/DCT/Curve/Vbr), posing a skeleton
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

## Battlefield 4 textures

BF4 binds textures through compiled shader databases, so they are matched to meshes by
name and folder (works for most props, vehicles and soldiers). Weapons take theirs from their bundles' mesh variation
databases (`win32/weapons/{x}_bpb/meshvariationdb_win32`: each mesh material's `Diffuse` and `Normal`), and level
meshes from the levels' (`levels/.../meshvariationdb_win32`, layered shaders' `Curb_Diffuse`, `TextureDiffuse`...), which name
the shared ones too - every gun's cartridges and the M32's grenades are BF4's ammunition atlas
(`gameplay/weapons/textures/bulletgrenade_d`); sections they don't cover (glass, tape) fall back to name matching.
Level meshes without a variation entry take theirs from the level's compiled shaders (see [maps.md](maps.md)).

## Garden Warfare 2 materials
Its data is laid out as Battlefield 4's, without a CAS: bundles are read from the superbundles, and `Update/Patch` patches
them. Its materials share a set of physically based shader graphs (`art/shaders/props/pbr_object_base`...), whose parameter
blocks name no textures. A mesh's own come from the variation databases: `Color`, `Normal`, and `ASM` with occlusion in
red, smoothness in green and metalness in blue. `Fb2014GBuffer` reads what the graphs' passes write:

- **the main pass** (four targets) - the normal as its place on a cube's face with smoothness, linear albedo with which
  face, metalness, then the surface's light. The face is looked up in a cube map by the normal, which is where it's read
  from. Occlusion is what the light around it is multiplied by.
- **cut out foliage** (one target of integers) - the same surface packed: its normal on an octahedron, and the square root
  of its occlusion.
- **decals** (three targets) - blended into the main pass's, on the face of what's under them.
- **glass** (two targets) - its light, and how much of what's behind shows through. What it's made of follows from how it
  answers the sun, as in Battlefront II's.
- **glows** (one target) - light of its own drawn over the scene, added to it or hiding some of it. A pass with one target
  that reads its level's lights as well isn't read.

A shader database's version says which generation wrote it (`ShaderDatabase.Layout`).

## Delta-patched bundles

The patch keeps most of the expansions' bundles in non-cas superbundles as deltas
against their earlier copies (`Formats/FileSystem/PatchedBundle.cs`). The patch toc marks the entry `delta`; it is
u32be 1, u32be 0, u32be header section size, u32be data section size, then:
- the header section: u32be the new header's size, then edits over the base bundle's header (after its size word),
  each a u32be whose top two bits are the edit and the rest a byte count - 0 copy that many base bytes, 1 skip them,
  2 insert the next that many. The result is an ordinary binary bundle header.
- the data section: a CAS delta stream over the base bundle's data blocks (0 copy base blocks, 1 splice delta blocks
  into one, 2 edit one byte by byte, 3 new blocks, 4 drop base blocks; base blocks left after the last op carry
  over), decoding to the entries' data back to back, ebx then res then chunks.

A bundle new in the patch is a delta against nothing (the expansions' weapons, XP3's knives). Headers are rebuilt
while indexing (1365 bundles); data is decoded per entry, each op's output sized from block headers so an
entry only decodes its own blocks. A bundle can carry part of a chunk (a texture's smallest mips, `logicalOffset`
set) while the whole chunk lives in a chunks superbundle: the whole copy wins.

## Reading fast

A level is thousands of small assets scattered over tens of gigabytes, so on a hard drive finding them takes far longer than
reading them. What was found is kept in the cache the mount is given (the engine's, which can be cleared at any time):

- **The index** (`AssetDatabase.Index.cs`) - every asset's name and place, under a fingerprint of the files that list
  them, so an update of the game reads them afresh.
- **Small reads** (`AssetDatabase.Kept.cs`) - while a `KeepReads` session is open, the ebx and resources up to 1 MB that are
  read are held, and saved together under the session's name: a level, or the mount's own start.
- **Where a texture's drawn part starts** - mips above the size drawn are most of a texture's data. The first read of a
  chunk finds which of its blocks the drawn part starts at, and later ones read from there (`AssetDatabase.Textures.cs`).
- **How far a delta-patched bundle was walked** (`PatchedBundle.cs`) - where its entries' blocks are is only known by going
  through what's before them, so it goes as far as it's asked to, and goes on from there.

What has to be read of many files at once is read in the order it lies on the disk, close neighbours together
(`ReadInOrder` in `IFrostbiteFileSystem.cs`): the bundles' headers for the index, and through `AssetDatabase.ReadEach` the
ebx that the file guids, the assets of a type and the mesh variations are found from. A bundle stored whole
(`WholeBundle.cs`) doesn't say where its assets are either, so it's gone through only as far as the last one the index takes
from it, once it's known which those are.

What isn't kept is read ahead (`AssetDatabase.Ahead.cs`): worker threads take meshes a few dozen at a time, fetch their data
in the order it lies on the disk, decode it, and give each mesh out once all it reads is there, so the main thread never
waits for the game's files.

## FrostbiteExplorer commands

```
cd Tools/FrostbiteExplorer
dotnet run -c Release -- --game bf4 find t90           # search ebx/res names
dotnet run -c Release -- --game bf4 dump <ebx name>    # dump an EBX partition
dotnet run -c Release -- --game bf4 meshall 500        # validate 500 random meshes
dotnet run -c Release -- --game swbf2 weapons          # list SWBF2 weapon stats (also works with --game bf4)
dotnet run -c Release -- --game bf4 levellist          # every level with its name id and loading screens
dotnet run -c Release -- --game bf4 terrainall         # every level's terrain: tile width, tiles placed, patches
dotnet run -c Release -- --game bf4 terrainground <level> [out.png x z metres]  # a terrain's layers checked against the game's shaders, and a picture of it from above
dotnet run -c Release -- --game bf4 terraindecals [level...]  # the roads, markings and rivers over a level's ground, or every level's, and what fails of their shaders
dotnet run -c Release -- --game bf4 terrainscatter [level...]  # the grass, plants and stones scattered over a level's ground, or every level's: how many stand round its spawns, and what fails of their shaders
dotnet run -c Release -- --game bf4 sbpatch <sb> [i]   # rebuild one delta-patched bundle and check its sizes
dotnet run -c Release -- --game bf4 translate <level> [mesh]  # translate a level's pixel shaders, check them and count what fails by cause (HLSL=1 prints them)
dotnet run -c Release -- --game swbf2 programs <level> [filter]  # the same for a level of either game, through the shared materials
dotnet run -c Release -- --game swbf2 rvm <level> <mesh>  # the passes and parameters SWBF2's render database gives a mesh
dotnet run -c Release -- --game swbf2 programdb <filter> [folder]  # the engine's own shaders by name, disassembled into a folder
dotnet run -c Release -- --game swbf2 gradescan        # every visual environment's tonemap method and grading cubes, counted
dotnet run -c Release -- --game swbf2 sounddecode <folder> [count]  # decode sounds from all over a folder and count, by codec, what can't be read
dotnet run -c Release -- --game swbf2 cuberamp <texture...>  # a grading cube's greys and the ramps of its edges
dotnet run -c Release -- --game bf4 combatareas <level>  # a level's combat areas
dotnet run -c Release -- --game bf4 bakedprobes [level...]  # the light baked into a level's probes, or every level's
dotnet run -c Release -- --game bf4 collision [level...]  # what the objects of a level collide as, or of every level: shapes for each role, and their materials
dotnet run -c Release -- --game bf4 structures [level...]  # the buildings and walls of a level that come apart, or of every level: their pieces, what holds them together and what's left of them
dotnet run -c Release -- --game bf4 groundmaterials [level...]  # what a level's ground is made of, or every level's, and the surface it steps like
dotnet run -c Release -- --game bf4 lightmaps [level...]  # a level's lightmaps, how many of its meshes have a place in them, and the rooms that reflect themselves, or every level's
```

It targets .NET 11. There are many more commands; `Tests.cs` lists them all.
