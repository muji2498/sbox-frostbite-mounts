using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    static readonly int MaxDepth = int.TryParse(Environment.GetEnvironmentVariable("DUMP_DEPTH"), out var d) ? d : 6;
    static void Dump(object v, string indent, int depth, HashSet<object> seen)
    {
        if (depth > MaxDepth) { Console.WriteLine(indent + "..."); return; }
        switch (v)
        {
            case EbxObject o:
                Console.WriteLine($"{indent}[{o.Type}] {(o.InstanceGuid != Guid.Empty ? o.InstanceGuid.ToString() : "#" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o).ToString("x"))}");
                if (!seen.Add(o)) return;
                foreach (var kv in o.Fields)
                {
                    if (kv.Value is EbxObject || kv.Value is List<object> l && l.Count > 0 && (l[0] is EbxObject || l[0] is EbxPointer))
                    { Console.WriteLine($"{indent}  {kv.Key}:"); Dump(kv.Value, indent + "    ", depth + 1, seen); }
                    else if (kv.Value is EbxPointer p && p.Internal != null)
                    { Console.WriteLine($"{indent}  {kv.Key}: ptr"); Dump(p.Internal, indent + "    ", depth + 1, seen); }
                    else Console.WriteLine($"{indent}  {kv.Key} = {Fmt(kv.Value)}");
                }
                break;
            case List<object> list:
                int i = 0;
                int limit = Environment.GetEnvironmentVariable("DUMP_ALL") != null ? int.MaxValue : 8;
                foreach (var e in list.Take(limit)) { Console.WriteLine($"{indent}[{i++}]"); Dump(e is EbxPointer pp && pp.Internal != null ? pp.Internal : e, indent + "  ", depth + 1, seen); }
                if (list.Count > limit) Console.WriteLine($"{indent}... ({list.Count})");
                break;
            default: Console.WriteLine(indent + Fmt(v)); break;
        }
    }
    static string Fmt(object v) => v switch { null => "null", List<object> l => $"[{string.Join(", ", l.Take(6).Select(Fmt))}{(l.Count > 6 ? $" ...{l.Count}" : "")}]", ulong u => $"0x{u:X16}", _ => v.ToString() };

    static void Run(AssetDatabase db, string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "dump";
        if (mode == "mesh" || mode == "meshall") { RunMesh(db, args); return; }
        if (mode == "tex") { RunTex(db, args); return; }
        if (mode == "sbd") { RunSbd(db, args); return; }

        if (mode == "texidx") { TexIdx(db); return; }
        if (mode == "winding") { RunWinding(db, args[1]); return; }
        if (mode == "enlightentable") { RunEnlightenTable(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "antparts") { RunAntParts(db, args[1], args[2], args.Length > 3 ? args[3] : null); return; }
        if (mode == "antraw") { RunAntRaw(db, args[1], args[2]); return; }
        if (mode == "antdigest") { RunAntDigest(db, args.Length > 1 ? int.Parse(args[1]) : int.MaxValue); return; }
        if (mode == "skel") { var sk = Frostbite.Resources.Skeleton.FromEbx(args[1], db.GetPartition(args[1]).Root); Console.WriteLine($"{sk.BoneCount} bones: " + string.Join(" ", Enumerable.Range(0, sk.BoneCount).Select(i => sk.BoneNames[i]).Where(n => n.Contains("Wep") || n.Contains("Camera") || n.Contains("Hand") && !n.Contains("Hand0") || n.Contains("Arm") || n.Contains("Spine")))); foreach (var m in args.Skip(2)) { var ms = db.ReadMeshSet(db.Res[m]); foreach (var s in ms.Lods[0].Sections) Console.WriteLine($"{m} {s.MaterialName}: bonelist {s.BoneList.Length} max {(s.BoneList.Length > 0 ? s.BoneList.Max() : 0)}"); } return; }
        if (mode == "antweapon") { RunAntWeapon(db, args[1], args[2]); return; }
        if (mode == "ant2clip") { RunAnt2Clip(db, args[1], args[2]); return; }
        if (mode == "antparents") { RunAntParents(db, args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 6); return; }
        if (mode == "antobj") { RunAntObj(db, args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 20); return; }
        if (mode == "resdump") { System.IO.File.WriteAllBytes(args[2], db.GetResData(db.Res[args[1]])); Console.WriteLine("wrote " + args[2]); return; }
        if (mode == "sdbvs") { RunSdbVs(db, args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 2); return; }
        if (mode == "vlayout") { foreach (var m in args.Skip(1)) { var ms = db.ReadMeshSet(db.Res[m]); Console.WriteLine($"{m}: {ms.Type} bones {ms.BoneCount}"); foreach (var s in ms.Lods[0].Sections) Console.WriteLine($"   {s.MaterialName} verts {s.VertexCount}: " + string.Join(" ", s.Elements.Select(e => $"{e.Usage}:{e.Format}@{e.Offset}/s{e.StreamIndex}"))); } return; }
        if (mode == "texstats") { foreach (var t in args.Skip(1)) { var h = db.ReadTexture(db.Res[t]); var st = Frostbite.Resources.TextureDecoder.Stats(h, db.GetChunkData(h.ChunkId)); Console.WriteLine($"{t}: {h.Format} srgb {h.IsSrgb} mean {string.Join(",", st?.Mean.Select(m => m.ToString("F3")) ?? [])} dev {string.Join(",", st?.Deviation.Select(m => m.ToString("F3")) ?? [])}"); } return; }
        if (mode == "graphsof") { foreach (var m in args.Skip(1)) Console.WriteLine($"{m}: {string.Join(" | ", Frostbite.Resources.GlassShaders.GraphsOf(db, m))}"); return; }
        if (mode == "wiggles") { var found = db.Ebx.Keys.Where(k => k.EndsWith("_mesh", StringComparison.OrdinalIgnoreCase)).Select(k => (k, w: Frostbite.Resources.MeshWiggle.Of(db, k))).Where(x => x.w is not null).ToList(); Console.WriteLine($"{found.Count} swaying meshes"); foreach (var g in found.GroupBy(x => string.Join("/", x.k.Split("/").Take(2))).OrderByDescending(g => g.Count())) Console.WriteLine($"  {g.Count(),5} {g.Key}  e.g. {string.Join(", ", g.Take(3).Select(x => x.k.Split("/")[^1]))}"); return; }
        if (mode == "ebxfind") { foreach (var n in db.Ebx.Keys.Where(k => k.Contains(args[1], StringComparison.OrdinalIgnoreCase)).OrderBy(k => k).Take(60)) Console.WriteLine(n); return; }
        if (mode == "physmat") { RunPhysMat(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "anthex") { RunAntHex(db, args[1], int.Parse(args[2]), int.Parse(args[3])); return; }
        if (mode == "antgd") { RunAntGd(db, args[1]); return; }
        if (mode == "antfind") { RunAntFind(db, args[1]); return; }
        if (mode == "antchunk") { RunAntChunk(db, args[1]); return; }
        if (mode == "antbank") { RunAntBank(db, args[1]); return; }
        if (mode == "uifont") { RunUiFont(db, args[1]); return; }
        if (mode == "aheadbench") { RunAheadBench(db, args[1], args.Length > 2 && args[2] == "ahead"); return; }
        if (mode == "meshtex") { RunMeshTex(db, args[1]); return; }
        if (mode == "uishapes") { RunUiShapes(db, args.Skip(1).ToArray()); return; }
        if (mode == "uishapestats") { RunUiShapeStats(db); return; }
        if (mode == "swlevelinfos") { RunSwLevelInfos(db); return; }
        if (mode == "swloctext") { RunSwLocText(db, args.Skip(1).ToArray()); return; }
        if (mode == "swloc") { RunSwLoc(db, args.Skip(1).ToArray()); return; }
        if (mode == "terrflagsall") { RunTerrFlagsAll(db, args[1]); return; }
        if (mode == "terrflags") { RunTerrFlags(db, args[1]); return; }
        if (mode == "terrgaps") { RunTerrGaps(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "terrmasks") { RunTerrMasks(db, args[1], int.Parse(args[2]), args.Length > 3 ? args[3] : null); return; }
        if (mode == "primtypes") { RunPrimTypes(db, args[1]); return; }
        if (mode == "texdds") { RunTexDds(db, args[1], args[2]); return; }
        if (mode == "graphs") { RunGraphs(db, args.Skip(1).ToArray()); return; }
        if (mode == "assetframe") { RunAssetFrame(db, args[1], int.Parse(args[2]), args[3]); return; }
        if (mode == "atlaslayouts") { RunAtlasLayouts(db, args[1]); return; }
        if (mode == "surfaces") { RunSurfaces(db, args[1]); return; }
        if (mode == "terrainground") { RunTerrainGround(db, args[1], null, args.Length > 2 ? args[2] : null, args.Length > 3 ? float.Parse(args[3]) : 0, args.Length > 4 ? float.Parse(args[4]) : 0, args.Length > 5 ? float.Parse(args[5]) : 512); return; }
        if (mode == "terrblocks") { RunTerrBlocks(db, args[1]); return; }
        if (mode == "treespikes") { RunTreeSpikes(db, args[1]); return; }
        if (mode == "exposure") { RunExposure(db, args[1]); return; }
        if (mode == "ambient") { RunAmbient(db, args[1]); return; }
        if (mode == "programs") { RunPrograms(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "rvm") { RunRenderDatabase(db, args[1], args[2]); return; }
        if (mode == "photometry") { RunPhotometry(db, args.Skip(1).ToArray()); return; }
        if (mode == "around") { RunAround(db, args[1], float.Parse(args[2]), float.Parse(args[3]), float.Parse(args[4]), float.Parse(args[5])); return; }
        if (mode == "shaderless") { RunShaderless(db, args[1]); return; }
        if (mode == "probegrid") { RunProbeGrid(db, args[1]); return; }
        if (mode == "terraindecals") { RunTerrainDecals(db, args.Skip(1).ToArray()); return; }
        if (mode == "terrainscatter") { RunTerrainScatter(db, args.Skip(1).ToArray()); return; }
        if (mode == "collision") { RunCollision(db, args.Skip(1).ToArray()); return; }
        if (mode == "structures") { RunStructures(db, args.Skip(1).ToArray()); return; }
        if (mode == "groundmaterials") { RunGroundMaterials(db, args.Skip(1).ToArray()); return; }
        if (mode == "lightmaps") { RunLightmaps(db, args.Skip(1).ToArray()); return; }
        if (mode == "bakedprobes") { RunBakedProbes(db, args.Skip(1).ToArray()); return; }
        if (mode == "treesave") { System.IO.File.WriteAllBytes(args[2], db.GetResData(db.ResByRid[(ulong)db.GetPartition(args[1]).Root["TerrainStreamingTreeResource"]])); return; }
        if (mode == "treelead") { RunTreeLead(db, args[1]); return; }
        if (mode == "treerange") { RunTreeRange(db, args[1]); return; }
        if (mode == "treeborder") { RunTreeBorder(db, args[1], args.Length > 2 ? int.Parse(args[2]) : 137); return; }
        if (mode == "treetiles") { RunTreeTiles(db, args[1]); return; }
        if (mode == "treemap") { RunTreeMap(db, args[1], int.Parse(args[2]), args.Length > 3 ? Convert.ToInt32(args[3], 16) : 0, args.Length > 4 ? int.Parse(args[4]) : 0); return; }
        if (mode == "treewidth") { RunTreeWidth(db, args[1], Convert.ToInt32(args[2], 16), int.Parse(args[3])); return; }
        if (mode == "treebytes") { RunTreeBytes(db, args[1], Convert.ToInt32(args[2], 16), Convert.ToInt32(args[3], 16), args.Length > 4); return; }
        if (mode == "terrainprobe") { RunTerrainProbe(db, args[1]); return; }
        if (mode == "piecesetcheck") { RunPieceSetCheck(db, args[1]); return; }
        if (mode == "levelsread") { RunLevelsRead(db, args[1]); return; }
        if (mode == "animcheck") { RunAnimCheck(db, args[1]); return; }
        if (mode == "listed") { RunListed(db, args[1], args[2]); return; }
        if (mode == "typesin") { RunTypesIn(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "groupcheck") { RunGroupCheck(db, args[1]); return; }
        if (mode == "havoknp") { RunHavokNp(db, args[1]); return; }
        if (mode == "resfloats") { RunResFloats(db, args[1], Convert.ToInt32(args[2], 16), Convert.ToInt32(args[3], 16)); return; }
        if (mode == "reshex") { RunResHex(db, args[1], args.Length > 2 ? int.Parse(args[2]) : 256); return; }
        if (mode == "atlaspeek") { RunAtlasPeek(db, args.Skip(1).ToArray()); return; }
        if (mode == "atlasframe") { RunAtlasFrame(db, args[1], int.Parse(args[2]), args[3]); return; }
        if (mode == "levelfx") { RunLevelFx(db, args[1]); return; }
        if (mode == "emdump") { RunEmDump(db, args[1]); return; }
        if (mode == "varcheck") { RunVarCheck(db, args); return; }
        if (mode == "wepmats") { RunWepMats(db, args[1]); return; }
        if (mode == "materials") { RunMaterials(db, args[1]); return; }
        if (mode == "bytype") { RunByType(db, args[1]); return; }
        if (mode == "skin") { RunSkin(db, args[1], args[2]); return; }
        if (mode == "skelmatch") { RunSkelMatch(db); return; }
        if (mode == "pickskel") { RunPickSkel(db, args[1]); return; }
        if (mode == "skeldump") { RunSkelDump(db, args[1]); return; }
        if (mode == "objects") { RunObjects(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "refs") { RunRefs(db, args[1], int.Parse(args[2])); return; }
        if (mode == "weapons") { WeaponArgs = args.Skip(1).ToArray(); RunWeapons(db); return; }
        if (mode == "ant") { RunAnt(args[1], args.Length > 2 && args[2] != "-" ? args[2] : null, args.Length > 3); return; }
        if (mode == "antscan") { RunAntScan(db, args.Length > 1 ? args[1] : null); return; }
        if (mode == "antclip") { RunAntClip(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "antmap") { RunAntMapDebug(db); return; }
        if (mode == "riginfo") { RunRigInfo(db); return; }
        if (mode == "rigcheck") { RunRigCheck(db, args.Skip(1).ToArray()); return; }
        if (mode == "clipnames") { RunClipNames(db, args.Skip(1).ToArray()); return; }
        if (mode == "bounds") { RunBounds(db, args.Skip(1).ToArray()); return; }
        if (mode == "typedump") { RunTypeDump(db, args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 3); return; }
        if (mode == "sockets") { RunSockets(db, args[1]); return; }
        if (mode == "partmotion") { foreach (var a in args.Skip(1)) RunPartMotion(db, a); return; }
        if (mode == "codecs") { RunCodecs(db); return; }
        if (mode == "curvetest") { foreach (var a in args.Skip(1)) RunCurveTest(db, a); return; }
        if (mode == "bank3p") { Run3pBank(db, args[1]); return; }
        if (mode == "pose3p") { RunPose3p(db, args[1]); return; }
        if (mode == "reload3p") { RunReload3p(db, args[1]); return; }
        if (mode == "findshort") { RunFindShort(db, args.Skip(1).ToArray()); return; }
        if (mode == "slidetrace") { RunSlideTrace(db, args[1], args[2], args[3]); return; }
        if (mode == "firecheck") { RunFireCheck(db, args.Skip(1).ToArray()); return; }
        if (mode == "antobj") { RunAntObj(db, args.Skip(1).ToArray()); return; }
        if (mode == "weaponclips") { RunWeaponClips(db, args.Skip(1).ToArray()); return; }
        if (mode == "anttypes") { RunAntTypes(db, args.Length > 1 ? args[1] : "-"); return; }
        if (mode == "antidx") { RunAntIdx(db, args.Skip(1).ToArray()); return; }
        if (mode == "seqdump") { RunSeqDump(db, args[1], args.Length > 2 ? int.Parse(args[2]) : 4); return; }
        if (mode == "sectionscan") { RunSectionScan(db, args[1], int.Parse(args[2])); return; }
        if (mode == "firegraph") { RunFireGraph(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "keys") { RunKeys(db, args[1]); return; }
        if (mode == "banktags") { RunBankTags(db, args[1]); return; }
        if (mode == "tagtracks") { RunTagTracks(db, args[1]); return; }
        if (mode == "whoref") { RunWhoRef(db, args[1]); return; }
        if (mode == "actortags") { RunActorTags(db, args[1]); return; }
        if (mode == "actortagsraw") { RunActorTagsRaw(db); return; }
        if (mode == "wavesegs") { RunWaveSegs(db, args[1], args.Length > 2 ? int.Parse(args[2]) : 0); return; }
        if (mode == "ebxfind") { RunEbxFind(db, args.Skip(1).ToArray()); return; }
        if (mode == "objlist") { RunObjList(db, args[1]); return; }
        if (mode == "modemap") { RunModeMap(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "modetypes") { RunModeTypes(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "combatareas") { RunCombatAreas(db, args[1]); return; }
        if (mode == "logicsounds") { RunLogicSounds(db, args[1]); return; }
        if (mode == "bundleof") { RunBundleOf(db, args.Skip(1).ToArray()); return; }
        if (mode == "destructibles") { RunDestructibles(db, args[1]); return; }
        if (mode == "fxmeshes") { RunFxMeshes(db); return; }
        if (mode == "partstates") { RunPartStates(db, args[1], args[2]); return; }
        if (mode == "propsounds") { RunPropSounds(db); return; }
        if (mode == "levellist") { RunLevelList(db); return; }
        if (mode == "subworlds") { RunSubWorlds(db, args[1]); return; }
        if (mode == "waits") { RunWaits(db, args[1]); return; }
        if (mode == "switchedparts") { RunSwitchedParts(db, args[1], args.Length > 2 ? int.Parse(args[2]) : 3); return; }
        if (mode == "sbskipped") { RunSbSkipped(); return; }
        if (mode == "sbpatch") { RunSbPatch(args[1], args.Length > 2 ? int.Parse(args[2]) : 0); return; }
        if (mode == "sbdelta") { RunSbDelta(args[1], args.Length > 2 ? int.Parse(args[2]) : 0, args.Length > 3 ? int.Parse(args[3]) : 512); return; }
        if (mode == "ebxref") { RunEbxRef(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "imports") { RunImports(db, args[1]); return; }
        if (mode == "importers") { RunImporters(db, args.Skip(1).ToArray()); return; }
        if (mode == "mvdb") { RunMvdb(db, args[1]); return; }
        if (mode == "texinfo") { RunTexInfo(db, args.Skip(1).ToArray()); return; }
        if (mode == "vedump") { RunVeDump(db, args[1]); return; }
        if (mode == "resfind") { RunResFind(db, args[1]); return; }
        if (mode == "graphs") { RunGraphs(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "shadertex") { RunShaderTex(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "levelprops") { RunLevelProps(db, args[1]); return; }
        if (mode == "levelmats") { RunLevelMats(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "mvtex") { RunMvTex(db, args[1], args[2]); return; }
        if (mode == "mvdbscan") { RunMvdbScan(db); return; }
        if (mode == "levelscan") { RunLevelScan(db, args[1]); return; }
        if (mode == "havokruns") { RunHavokRuns(db, args[1]); return; }
        if (mode == "smgparts") { RunSmgParts(db, args[1]); return; }
        if (mode == "smgmatch") { RunSmgMatch(db, args[1], args[2]); return; }
        if (mode == "fields") { RunFields(db, args[1], args[2]); return; }
        if (mode == "levelaudio") { RunLevelAudio(db, args[1], args.Length > 2 ? args[2] : null, args.Length > 3 ? int.Parse(args[3]) : 3); return; }
        if (mode == "xasprobe") { RunXasProbe(db, args[1]); return; }
        if (mode == "xastry") { RunXasTry(db, args[1]); return; }
        if (mode == "xascheck") { RunXasCheck(db, args.Skip(1).ToArray()); return; }
        if (mode == "connscan") { RunConnScan(db, args[1]); return; }
        if (mode == "conndump") { RunConnDump(db, args[1], args[2]); return; }
        if (mode == "curveres") { RunCurveRes(db, args[1]); return; }
        if (mode == "graphvals") { RunGraphVals(db, args[1], args[2]); return; }
        if (mode == "sdbprobe") { RunSdbProbe(db, args[1], args[2]); return; }
        if (mode == "sdbdis") { RunSdbDis(db, args[1], args[2]); return; }
        if (mode == "sdbmap") { RunSdbMap(db, args[1]); return; }
        if (mode == "sdbgraph") { RunSdbGraph(db, args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 6); return; }
        if (mode == "sdbblock") { RunSdbBlock(db, args[1], int.Parse(args[2]), int.Parse(args[3])); return; }
        if (mode == "sdbmatch") { RunSdbMatch(db, args[1], args[2]); return; }
        if (mode == "sdbrun") { RunSdbRun(db, args[1], args[2]); return; }
        if (mode == "sdbrecipe") { RunSdbRecipe(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "sdbglow") { RunSdbRecipe(db, args[1], args.Skip(2).ToArray(), glow: true); return; }
        if (mode == "meshvars") { RunMeshVars(db, args[1], args[2]); return; }
        if (mode == "meshrecipe") { RunMeshRecipe(db, args[1], args[2]); return; }
        if (mode == "passdis") { RunPassDis(db, args[1], args[2], int.Parse(args[3])); return; }
        if (mode == "graphpasses") { RunGraphPasses(db, args[1], args[2]); return; }
        if (mode == "translate") { RunTranslate(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "sdbdecals") { RunSdbDecals(db, args[1]); return; }
        if (mode == "passexpr") { RunPassExpr(db, args[1], args[2], int.Parse(args[3])); return; }
        if (mode == "recipesurvey") { RunRecipeSurvey(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "levelbox") { RunLevelBox(db, args[1], float.Parse(args[2]), float.Parse(args[3]), float.Parse(args[4]), float.Parse(args[5])); return; }
        if (mode == "terrainat") { RunTerrainAt(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "terraindepths") { RunTerrainDepths(db, args[1]); return; }
        if (mode == "terrainfit") { RunTerrainFit(db, args[1]); return; }
        if (mode == "terrainrefs") { RunTerrainRefs(db, args[1]); return; }
        if (mode == "terrainshift") { RunTerrainShift(db, args[1]); return; }
        if (mode == "terrainheader") { RunTerrainHeader(db, args.Skip(1).ToArray()); return; }
        if (mode == "terrainswap") { RunTerrainSwap(db, args[1]); return; }
        if (mode == "terrainmap") { RunTerrainMap(db, args[1], args[2], float.Parse(args[3])); return; }
        if (mode == "terrainscale") { RunTerrainScale(db, args[1]); return; }
        if (mode == "terraintopsize") { RunTerrainTopSize(db); return; }
        if (mode == "levelnear") { RunLevelNear(db, args[1], float.Parse(args[2]), float.Parse(args[3]), args.Length > 4 ? args[4] : null); return; }
        if (mode == "texstats") { RunTexStats(db, args[1..]); return; }
        if (mode == "texpng") { RunTexPng(db, args[1], args[2], args.Length > 3 ? args[3] : null); return; }
        if (mode == "propwire") { RunPropWire(db, args[1], args.Length > 2 ? args[2] : ""); return; }
        if (mode == "patchwaves") { RunPatchWaves(db, args.Skip(1).ToArray()); return; }
        if (mode == "cuberamp") { RunCubeRamp(db, args.Skip(1).ToArray()); return; }
        if (mode == "programdb") { RunProgramDb(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "gradescan") { RunGradeScan(db); return; }
        if (mode == "cubecheck") { RunCubeCheck(db, args[1]); return; }
        if (mode == "levelread") { RunLevelRead(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "mounttime") { RunMountTime(db); return; }
        if (mode == "modearea") { RunModeArea(db, args[1], args[2..]); return; }
        if (mode == "typefind") { RunTypeFind(db, args[1], args[2]); return; }
        if (mode == "levellist") { RunLevelList(db); return; }
        if (mode == "nanscan") { RunNanScan(db, args[1]); return; }
        if (mode == "texnear") { RunTexNear(db, args[1]); return; }
        if (mode == "levelmesh") { RunLevelMesh(db, args[1], args[2]); return; }
        if (mode == "levelparams") { RunLevelParams(db, args[1]); return; }
        if (mode == "terrainres") { RunTerrainRes(db, args[1]); return; }
        if (mode == "terrpits") { RunTerrPits(db, args[1]); return; }
        if (mode == "paintscan") { RunPaintScan(db, args[1]); return; }
        if (mode == "graphvecs") { if (args.Length > 2) RunGraphVecs(db, args[1], args[2]); else RunGraphVecs(db, args[1]); return; }
        if (mode == "inputkeys") { RunInputKeys(db, args[1], args.Length > 2 ? args[2] : null); return; }
        if (mode == "wiring") { RunWiring(db, args[1]); return; }
        if (mode == "envs") { RunEnvs(db, args[1]); return; }
        if (mode == "envscan") { RunEnvScan(db); return; }
        if (mode == "waters") { RunWaters(db, args.Skip(1).ToArray()); return; }
        if (mode == "meshat") { RunMeshAt(db, args[1], args[2]); return; }
        if (mode == "objtypes") { RunObjTypes(db, args[1], args[2]); return; }
        if (mode == "texmean") { RunTexMean(db, args.Skip(1).ToArray()); return; }
        if (mode == "logic") { RunLogic(db, args[1]); return; }
        if (mode == "shaderseq") { RunShaderSeq(db, args[1], args[2], args[3]); return; }
        if (mode == "setclip") { RunAntClip(db, args[1]); return; }
        if (mode == "antres") { RunAntRes(db, args[1]); return; }
        if (mode == "groupids") { RunGroupIds(db, args[1], int.Parse(args[2])); return; }
        if (mode == "groupmember") { RunGroupMember(db, args[1], int.Parse(args[2]), int.Parse(args[3])); return; }
        if (mode == "terrlayers") { RunTerrLayers(db, args[1]); return; }
        if (mode == "colortile") { RunColorTile(db, args[1], Convert.ToInt32(args[2], 16), int.Parse(args[3]), int.Parse(args[4]), args[5]); return; }
        if (mode == "chunkpeek") { RunChunkPeek(db, args[1], Convert.ToInt32(args[2], 16), args.Length > 3 ? int.Parse(args[3]) : 0); return; }
        if (mode == "chunksizes") { RunChunkSizes(db, args[1]); return; }
        if (mode == "chunkrefs") { RunChunkRefs(db, args[1]); return; }
        if (mode == "terrainchunks") { RunTerrainChunks(db, args[1]); return; }
        if (mode == "reshex") { RunResHex(db, args[1], Convert.ToInt32(args[2], 16), Convert.ToInt32(args[3], 16)); return; }
        if (mode == "rowwidth") { RunRowWidth(db, args[1], Convert.ToInt32(args[2], 16)); return; }
        if (mode == "tile133") { RunTile133(db, args[1], Convert.ToInt32(args[2], 16), int.Parse(args[3])); return; }
        if (mode == "treetokens") { RunTreeTokens(db, args[1], Convert.ToInt32(args[2], 16)); return; }
        if (mode == "treenodes") { RunTreeNodes(db, args[1]); return; }
        if (mode == "tablegrammar") { RunTableGrammar(db, args[1]); return; }
        if (mode == "packborders") { RunPackBorders(db, args[1], Convert.ToInt32(args[2], 16)); return; }
        if (mode == "terrainsolve") { RunTerrainSolve(db, args[1]); return; }
        if (mode == "parentchild") { RunParentChild(db, args[1], int.Parse(args[2]), int.Parse(args[3])); return; }
        if (mode == "terraindiag") { RunTerrainDiag(db, args[1]); return; }
        if (mode == "terraindiag2") { RunTerrainDiag2(db, args[1]); return; }
        if (mode == "terraindiag3") { RunTerrainDiag3(db, args[1], int.Parse(args[2])); return; }
        if (mode == "terraindiag4") { RunTerrainDiag4(db, args[1]); return; }
        if (mode == "terraindiag5") { RunTerrainDiag5(db, args[1]); return; }
        if (mode == "resout") { System.IO.File.WriteAllBytes(args[2], db.GetResData(db.Res[args[1]])); return; }
        if (mode == "locfind") { RunLocFind(db); return; }
        if (mode == "loc") { RunLoc(db, args.Skip(1).ToArray()); return; }
        if (mode == "swftags") { RunSwfTags(db, args[1]); return; }
        if (mode == "icons") { RunIcons(db, args[1], args[2]); return; }
        if (mode == "minimap") { RunMinimap(db, args[1]); return; }
        if (mode == "texids") { RunTexIds(db, args[1]); return; }
        if (mode == "font") { RunFont(db, args[1], args.Length > 2 ? args[2] : "", args.Length > 3 ? args[3] : null); return; }
        if (mode == "chunkhex") { RunChunkHex(db, args[1], Convert.ToInt32(args[2], 16), Convert.ToInt32(args[3], 16)); return; }
        if (mode == "loctest") { RunLocTest(db, args.Skip(1).ToArray()); return; }
        if (mode == "levelnames") { RunLevelNames(db); return; }
        if (mode == "texfind") { RunTexFind(db, args[1]); return; }
        if (mode == "levelenv") { RunLevelEnv(db, args[1]); return; }
        if (mode == "terrainshaders") { RunTerrainShaders(db, args[1]); return; }
        if (mode == "ridout") { RunRidOut(db, args[1], args[2]); return; }
        if (mode == "shaderdbfind") { RunShaderDbFind(db, args[1], args[2]); return; }
        if (mode == "texsat") { RunTexSat(db, args[1], args.Length > 2 ? int.Parse(args[2]) : 40); return; }
        if (mode == "mvparams") { RunMvParams(db, args[1]); return; }
        if (mode == "bundleebx") { RunBundleEbx(db, args[1]); return; }
        if (mode == "terrainall") { RunTerrainAll(db, args.Length > 1 ? args[1] : null); return; }
        if (mode == "tilediag") { RunTileDiag(db, args[1]); return; }
        if (mode == "terraintest") { RunTerrainTest(db, args[1]); return; }
        if (mode == "matgrid") { RunMatGrid(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "physmats") { RunPhysMats(db, args[1], args.Length > 2 ? int.Parse(args[2]) : 40); return; }
        if (mode == "explosivedamage") { RunExplosiveDamage(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "firesurvey") { RunFireSurvey(db, args.Length > 1 ? args[1] : null); return; }
        if (mode == "objdump") { RunObjDump(db, args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 3); return; }
        if (mode == "smgmembers") { RunSmgMembers(db, args[1], args[2]); return; }
        if (mode == "peekhints") { RunPeekHints(db, args.Skip(1).ToArray()); return; }
        if (mode == "antsignal") { RunAntSignal(db, args.Skip(1).ToArray()); return; }
        if (mode == "antnames") { RunAntNames(db, args.Skip(1).ToArray()); return; }
        if (mode == "fovscan") { RunFovScan(db, args.Length > 1 ? args[1] : "", args.Skip(2).ToArray()); return; }
        if (mode == "zoommods") { RunZoomMods(db, args[1]); return; }
        if (mode == "fieldtypes") { RunFieldTypes(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "havokpeek") { RunHavokPeek(db, args[1]); return; }
        if (mode == "parkscan") { RunParkScan(db); return; }
        if (mode == "wepchannels") { RunWepChannels(db, args[1]); return; }
        if (mode == "lensscan") { RunLensScan(db); return; }
        if (mode == "guidname") { RunGuidName(db, args.Skip(1).ToArray()); return; }
        if (mode == "sndpatch")
        {
            foreach (var name in args.Skip(1))
            {
                var patch = Frostbite.Audio.SoundPatch.Load(db, name);
                Console.WriteLine($"{name}: {(patch == null ? "no patch" : $"{patch.Samplers.Count} samplers")}");
                if (patch == null) continue;
                foreach (var sm in patch.Samplers)
                {
                    var wave = Frostbite.Audio.SoundWave.Load(db, sm.Wave);
                    var once = wave?.Variations.Count > 0 ? wave.Once(Math.Clamp(sm.Variation, 0, wave.Variations.Count - 1)) : null;
                    Console.WriteLine($"  {sm.Node.Type} {sm.Wave} gain {sm.Gain} variations {wave?.Variations.Count} -> {(once == null ? "no audio" : $"{once.Seconds:0.00}s {once.Channels}ch {once.SampleRate}Hz")}");
                }
            }
            return;
        }
        if (mode == "sndcheck") { RunSndCheck(db, args[1], args.Skip(2).ToArray()); return; }
        if (mode == "clipmatch") { RunClipMatch(db, args[1]); return; }
        if (mode == "sprintcheck") { RunSprintCheck(db, args.Skip(1).ToArray()); return; }
        if (mode == "animcandidates") { RunAnimCandidates(db, args.Skip(1).ToArray()); return; }
        if (mode == "gripcheck") { RunGripCheck(db, args.Skip(1).ToArray()); return; }
        if (mode == "clipnames3p") { RunClipNames3p(db, args.Skip(1).ToArray()); return; }
        if (mode == "clipmotion") { RunClipMotion(db, args[1], args[2]); return; }
        if (mode == "zoomcheck") { RunZoomCheck(db, args.Skip(1).ToArray()); return; }
        if (mode == "pickups") { RunPickups(db); return; }
        if (mode == "names") { RunNames(db, args[1], args.Length > 2 ? args[2] : ""); return; }
        if (mode == "ctrlup") { RunWeaponCtrlUp(db, args[1], args[2], int.Parse(args[3])); return; }
        if (mode == "byindex") { RunByIndex(db, args[1]); return; }
        if (mode == "chunkhex") { RunChunkHex(db, args[1], args.Length > 2 ? int.Parse(args[2]) : 128); return; }
        if (mode == "soundcodecs") { RunSoundCodecs(db, args[1]); return; }
        if (mode == "sounddecode") { RunSoundDecode(db, args[1], args.Length > 2 ? int.Parse(args[2]) : 100); return; }
        if (mode == "spcrefs") { RunSpcRefs(db, args.Skip(1).ToArray()); return; }
        if (mode == "spcparams") { RunSpcParams(db, args.Skip(1).ToArray()); return; }
        if (mode == "wavelayout") { RunWaveLayout(db, args[1]); return; }
        if (mode == "audiograph") { RunAudioGraph(db, args[1], args.Length > 2 && args[2] == "ports"); return; }
        if (mode == "firescan") { RunFireScan(db, args[1]); return; }
        if (mode == "dofmap") { RunDofMap(db, args[1]); return; }
        if (mode == "convention") { RunConvention(db); return; }
        if (mode == "antdump") { RunAntDump(db, args[1], args[2]); return; }
        if (mode == "restypes") { RunResTypes(db); return; }
        if (mode == "uisurvey") { RunUiSurvey(db, args[1]); return; }
        if (mode == "ui") { RunUiDump(db, args[1]); return; }
        if (mode == "reslist") { RunResList(db, args[1]); return; }
        if (mode == "chunkwhy") { RunChunkWhy(db, args[1]); return; }
        if (mode == "near") { RunNear(db, args[1]); return; }
        if (mode == "dump")
        {
            var name = args[1];
            var data = db.GetEbxData(name);
            if (args.Length > 2) EbxReader.Trace = Console.WriteLine; var rd = new EbxReader(data);
            var part = rd.ReadPartition();
            Console.WriteLine($"file {part.FileGuid} root {rd.RootType} objects {part.Objects.Count} imports {part.Imports.Count}");
            Dump(part.Root, "", 0, new HashSet<object>());
        }
        else if (mode == "find")
        {
            foreach (var n in db.Ebx.Keys.Where(k => k.Contains(args[1])).Take(args.Length > 2 ? int.Parse(args[2]) : 40)) Console.WriteLine(n);
            foreach (var n in db.Res.Values.Where(k => k.Name.Contains(args[1])).Take(40)) Console.WriteLine($"res {n.Name} {n.ResType:X8} rid {n.ResRid:X16}");
        }
        else if (mode == "classes")
        {
            var rd = new EbxReader(db.GetEbxData(args[1]));
            Console.WriteLine(rd.DebugInfo); Console.WriteLine("instances: " + string.Join(", ", rd.Instances.Select(i => $"{rd.Classes[i.ClassRef].Name}x{i.Count}")));
            for (int i = 0; i < rd.Classes.Count; i++) { var c = rd.Classes[i];
                Console.WriteLine($"C{i} {c.Name} type {c.FieldType}({c.Type:X}) size {c.Size} align {c.Alignment} fields {c.FieldIndex}+{c.FieldCount}");
                for (int f = 0; f < c.FieldCount && c.FieldType != EbxFieldType.Enum; f++) { var fd = rd.FieldDescs[c.FieldIndex + f]; Console.WriteLine($"     {fd.Name} {fd.FieldType}({fd.Type:X}) ref {fd.ClassRef} off {fd.DataOffset}"); } }
        }
        else if (mode == "raw")
        {
            System.IO.File.WriteAllBytes(args[2], db.GetEbxData(args[1]));
        }
        else if (mode == "enum")
        {
            foreach (var e in db.Ebx.Values)
            {
                EbxReader rd; try { rd = new EbxReader(db.GetEbxData(e)); } catch { continue; }
                foreach (var c in rd.Classes.Where(c => c.Name == args[1]))
                {
                    Console.WriteLine($"found in {e.Name}");
                    for (int f = 0; f < c.FieldCount; f++) { var fd = rd.FieldDescs[c.FieldIndex + f]; Console.WriteLine($"{fd.DataOffset} {fd.Name}"); }
                    return;
                }
            }
        }
        else if (mode == "patchstat")
        {
            int[,] c = new int[2,2]; int lenMismatch = 0;
            foreach (var e in db.Ebx.Values.Where((_, i) => i % 20 == 0))
            {
                bool p = e.Data.IsPatched; bool ok = true;
                try { var d = db.GetEbxData(e); if (d.Length != e.OriginalSize) lenMismatch++; new EbxReader(d).ReadPartition(); } catch { ok = false; }
                c[p?1:0, ok?1:0]++;
            }
            Console.WriteLine($"unpatched ok {c[0,1]} fail {c[0,0]} | patched ok {c[1,1]} fail {c[1,0]} | lenMismatch {lenMismatch}");
        }
        else if (mode == "types")
        {
            var counts = new Dictionary<string, int>(); int fail = 0;
            foreach (var e in db.Ebx.Values.Where((_, i) => i % 20 == 0))
            {
                try { var rd = new EbxReader(db.GetEbxData(e)); rd.ReadPartition(); counts[rd.RootType] = counts.GetValueOrDefault(rd.RootType) + 1; }
                catch (Exception ex) { if (fail++ < 5) Console.WriteLine($"{e.Name}: {ex.Message}"); }
            }
            foreach (var kv in counts.OrderByDescending(k => k.Value).Take(40)) Console.WriteLine($"{kv.Value,6} {kv.Key}");
            Console.WriteLine($"fail {fail}");
        }
    }
}
