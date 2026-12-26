using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite;
using Frostbite.Fb2013;
using Frostbite.Levels;
using Frostbite.Resources;

static partial class Program
{
    /// <summary>recipesurvey {level} [filter] - every level mesh section's colour recipe as the mount probes it (with the
    /// material's own values): its graph, albedo and taps, one line each.</summary>
    static void RunRecipeSurvey(AssetDatabase db, string level, string filter)
    {
        var sdb = LevelShaderDatabases.Of(db);
        sdb.Load(level + "/shaderdb");
        var stats = new Dictionary<string, SurfaceTexture>();
        SurfaceTexture Info(string name)
        {
            if (stats.TryGetValue(name, out var known)) return known;
            SurfaceTexture info = null;
            try
            {
                if (db.Res.TryGetValue(name, out var r) && db.ReadTexture(r) is { } h && TextureDecoder.Stats(h, db.GetChunkData(h.ChunkId)) is { } s)
                    info = new SurfaceTexture(s.Mean, s.Deviation, h.IsSrgb);
            }
            catch { }
            return stats[name] = info;
        }
        var names = new Dictionary<uint, string>();
        foreach (var n in db.Ebx.Keys) names.TryAdd(ShaderDatabase.Hash(n), n);
        var lr = LevelReader.Read(db, level);
        foreach (var mesh in lr.Meshes.Select(m => m.Mesh).Distinct().OrderBy(m => m))
        {
            if (filter != null && !mesh.Contains(filter)) continue;
            if (!db.Res.TryGetValue(mesh, out var res)) continue;
            MeshSet ms; try { ms = db.ReadMeshSet(res); } catch { continue; }
            foreach (var s in ms.Lods[0].Sections.DistinctBy(s => s.MaterialId))
            {
                var found = sdb.GraphPass(mesh, s.MaterialId);
                if (found is null) { Console.WriteLine($"{mesh} [{s.MaterialName}] no pass"); continue; }
                var vectors = MeshVariationIndex.MaterialVectors(db, mesh, s.MaterialId);
                var recipe = ShaderRecipe.Probe(found.Value.Pass, Info, vectors, out var why);
                Console.WriteLine($"{mesh} [{s.MaterialName}] {names.GetValueOrDefault(found.Value.Graph) ?? found.Value.Graph.ToString("X8")}: {why} | {recipe?.ToString().Replace("\n", " ") ?? "-"}");
            }
        }
    }
}

static partial class Program
{
    /// <summary>passdis {level} {mesh} {material id} - a section's main pass: its textures, values and disassembly.</summary>
    static void RunPassDis(AssetDatabase db, string level, string mesh, int id)
    {
        var sdb = LevelShaderDatabases.Of(db);
        sdb.Load(level + "/shaderdb");
        if ((sdb.GraphPass(mesh, id) ?? sdb.GraphDecal(mesh, id)) is not { } found) { Console.WriteLine("no pass"); return; }
        Console.WriteLine("textures: " + string.Join(", ", found.Pass.Textures.OrderBy(t => t.Key).Select(t => $"t{t.Key} {t.Value}")));
        Console.WriteLine("pass vectors: " + string.Join(", ", found.Pass.Vectors.Select(v => $"{v.Key}={v.Value}")));
        Console.WriteLine("material: " + string.Join(", ", MeshVariationIndex.MaterialVectors(db, mesh, id).Select(v => $"{v.Key}={v.Value}")));
        Console.WriteLine(Disassemble(found.Pass.Code, 0)?.Replace("\0", ""));
    }
}

static partial class Program
{
    /// <summary>graphpasses {shaderdb res} {graph} - every pixel shader the graph's solutions use: its targets and textures.</summary>
    static void RunGraphPasses(AssetDatabase db, string res, string graph)
    {
        var data = db.GetResData(db.Res[res]);
        var ps = ShaderDatabase.ShaderRuns(data, 0);
        var seen = new HashSet<(int, long)>();
        foreach (var (d, s) in ShaderDatabase.SolutionsOf(data, ShaderDatabase.Hash(graph)))
        {
            long index = BitConverter.ToInt64(data, s + 32);
            if (d >= ps.Count || index < 0 || index >= ps[d].Count || !seen.Add((d, index))) continue;
            var peek = Frostbite.Dxbc.Sm4Shader.Peek(data, ps[d][(int)index]);
            Console.WriteLine($"db {d} ps {index}: outputs {string.Join(" ", peek?.Outputs.Select(o => o.Name + o.Index) ?? [])} textures {string.Join(" ", peek?.Textures.Select(t => t.Name) ?? [])}");
            if (Environment.GetEnvironmentVariable("DIS") == "1") Console.WriteLine(Disassemble(data, ps[d][(int)index])?.Replace("\0", ""));
        }
    }
}

static partial class Program
{
    // A failure's cause, for the survey: textures nobody names grouped by what supplies them.
    static string Bucket(string why)
    {
        var parts = why.Split(';', 2);
        if (!parts[0].StartsWith("reads a texture") || parts.Length < 2) return parts[0];
        var kinds = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name =>
            name.Contains("Atlas", StringComparison.OrdinalIgnoreCase) && !name.Contains("virtual", StringComparison.OrdinalIgnoreCase) || name.Contains("distanceField", StringComparison.OrdinalIgnoreCase) ? "destruction atlas"
            : name.Contains("virtualTexture", StringComparison.OrdinalIgnoreCase) ? "virtual texture"
            : name.Contains("planarReflection", StringComparison.OrdinalIgnoreCase) ? "planar reflection"
            : name.Contains("lightMap", StringComparison.OrdinalIgnoreCase) ? "lightmap"
            : name.StartsWith("texture_") ? "material parameter missing" : "engine texture " + name).Distinct().OrderBy(k => k);
        return "unnamed texture: " + string.Join(" + ", kinds);
    }

    /// <summary>translate {level or mesh prefix,...} [mesh filter] - the shader of each section of a level's meshes, or of
    /// those whose names start with a prefix and no level loaded, translated into a program, checked against the original
    /// bytecode run on the CPU at random inputs and texels; HLSL=1 prints each as HLSL.</summary>
    static void RunTranslate(AssetDatabase db, string level, string filter)
    {
        var sdb = LevelShaderDatabases.Of(db);
        sdb.Load(level + "/shaderdb");
        var stats = new Dictionary<string, SurfaceTexture>();
        SurfaceTexture Info(string name)
        {
            if (stats.TryGetValue(name, out var known)) return known;
            SurfaceTexture info = null;
            try
            {
                if (db.Res.TryGetValue(name, out var r) && db.ReadTexture(r) is { } h && TextureDecoder.Stats(h, db.GetChunkData(h.ChunkId)) is { } s)
                    info = new SurfaceTexture(s.Mean, s.Deviation, h.IsSrgb);
            }
            catch { }
            return stats[name] = info;
        }
        if (filter != null) GBufferProgram.Trace = Console.WriteLine;
        var names = new Dictionary<uint, string>();
        foreach (var n in db.Ebx.Keys) names.TryAdd(ShaderDatabase.Hash(n), n);
        var meshes = LevelReader.AllLevels(db).Contains(level, StringComparer.OrdinalIgnoreCase) ? LevelReader.Read(db, level).Meshes.Select(m => m.Mesh)
            : db.Res.Values.Where(r => r.ResType == MeshSet.ResType && level.Split(',').Any(prefix => r.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))).Select(r => r.Name);
        int textured = 0, passes = 0;
        int sections = 0, translated = 0, mismatched = 0, glows = 0, glowing = 0, occluded = 0, lit = 0;
        var reasons = new Dictionary<string, int>();
        var seen = new HashSet<(uint, string)>();
        var distinct = new Dictionary<string, int>();
        var examples = new Dictionary<string, string>();
        int decalsTranslated = 0;
        var exact = new HashSet<string>();
        foreach (var mesh in meshes.Distinct().OrderBy(m => m))
        {
            if (filter != null && !mesh.Contains(filter)) continue;
            if (!db.Res.TryGetValue(mesh, out var res)) continue;
            MeshSet ms; try { ms = db.ReadMeshSet(res); } catch { continue; }
            foreach (var s in ms.Lods[0].Sections.DistinctBy(s => s.MaterialId))
            {
                sections++;
                var own = MeshVariationIndex.Of(db).Textures(mesh, s.MaterialId);
                if (own.Count > 0) textured++;
                var found = sdb.GraphPass(mesh, s.MaterialId) ?? sdb.GraphDecal(mesh, s.MaterialId);
                if (found is null)
                {
                    var kinds = sdb.GraphKinds(mesh, s.MaterialId);
                    var why0 = kinds is null ? "no pass: no shader graph named"
                        : kinds.Value.Kinds is null ? "no pass: graph not in the level's shaders"
                        : "no pass: " + string.Join(", ", kinds.Value.Kinds.OrderBy(k => k));
                    reasons[why0] = reasons.GetValueOrDefault(why0) + 1;
                    examples.TryAdd(why0, $"{mesh} [{s.MaterialName}] {kinds?.Graph}");
                    continue;
                }
                passes++;
                var vectors = MeshVariationIndex.MaterialVectors(db, mesh, s.MaterialId);
                var label = $"{mesh} [{s.MaterialName}] {names.GetValueOrDefault(found.Value.Graph) ?? found.Value.Graph.ToString("X8")}";
                GBufferProgram p;
                string why;
                try { p = GBufferProgram.Translate(found.Value.Pass, Info, vectors, k => own.GetValueOrDefault(k), out why); }
                catch (Exception e) { p = null; why = "threw " + e.Message; }
                if (p is null)
                {
                    var key = Bucket(why) + (sdb.GraphPass(mesh, s.MaterialId) is null ? " (decal)" : "");
                    reasons[key] = reasons.GetValueOrDefault(key) + 1;
                    examples.TryAdd(key, label);
                    if (filter != null || seen.Add((found.Value.Graph, key))) Console.WriteLine($"{label}: FAILED {why}");
                    continue;
                }
                bool decalPass = sdb.GraphPass(mesh, s.MaterialId) is null;
                if (p.Blended != decalPass)
                {
                    var key = decalPass ? "decal pass reads as opaque (decal)" : "main pass reads as blended";
                    reasons[key] = reasons.GetValueOrDefault(key) + 1;
                    examples.TryAdd(key, label);
                    continue;
                }
                if (decalPass) decalsTranslated++;
                translated++;
                if (p.Occlusion >= 0) occluded++;
                if (p.Emission[0] >= 0) lit++;
                if (Environment.GetEnvironmentVariable("HLSL") == "1") Console.WriteLine(p.Function("Program", false));
                var shape = string.Join(",", p.Program.Code.Select((v, i) => i % 4 == 1 && ((int)p.Program.Code[i - 1] % 32) == 0 ? "c" : v.ToString()));
                distinct[shape] = p.Program.Count;
                exact.Add(string.Join(",", p.Program.Code));
                var error = Check(found.Value.Pass, p, vectors);
                if (found.Value.Pass.Glow is { } glowPass)
                {
                    glows++;
                    if (p.Glow is null) { if (filter != null || seen.Add((found.Value.Graph, "glow"))) Console.WriteLine($"{label}: glow left out, {p.GlowNotes}"); }
                    else { glowing++; error = Math.Max(error, Check(glowPass, p.Glow, glowPass.ShowsMovie ? vectors : null)); why += $"; glow {p.Glow.Program.Count} instructions, {p.Glow.Textures.Length} textures, {p.Glow.Notes}"; }
                }
                if (error > 1e-3f) mismatched++;
                if (filter != null || error > 1e-3f)
                    Console.WriteLine($"{label}: {why} | check {error:G3} | albedo {Sample(p)}");
            }
        }
        Console.WriteLine($"{translated}/{sections} sections translated, {mismatched} differ from their shader; {exact.Count} distinct programs, {distinct.Count} without their constants ({distinct.Values.Sum()} instructions, longest {distinct.Values.DefaultIfEmpty().Max()})");
        Console.WriteLine($"  ({textured} sections' textures are named, {passes} have a pass)");
        Console.WriteLine($"  ({decalsTranslated} of them decals; {glowing} of {glows} glows; {occluded} give occlusion, {lit} their own light)");
        foreach (var (why, n) in reasons.OrderByDescending(x => x.Value)) Console.WriteLine($"  {n,4} {why}\n         e.g. {examples.GetValueOrDefault(why)}");
    }

    // The program's albedo with every texture at mid grey and the inputs at a plain spot.
    static string Sample(GBufferProgram p)
    {
        var r = p.Program.Run(i => i is >= 7 and < 11 ? 1 : i < 4 ? 0.3f : 0.5f, (slot, u, v, layer) => new[] { 0.5f, 0.5f, 0.5f, 1f });
        return string.Join(",", p.Albedo.Select(a => a < 0 ? "-" : r[a].ToString("F3")));
    }

    // The largest difference between the original bytecode, run on the CPU, and the program, over random inputs and
    // texels: what each output root should be from the shader's own targets.
    static float Check(SurfacePass pass, GBufferProgram p, Dictionary<string, Vector4> vectors)
    {
        var shader = pass.Read();
        var rng = new Random(1);
        float worst = 0;
        for (int trial = 0; trial < 6; trial++)
        {
            var inputs = new float[32][];
            for (int i = 0; i < 32; i++) inputs[i] = Enumerable.Range(0, 4).Select(_ => (float)rng.NextDouble()).ToArray();
            var reg = new float[Frostbite.Dxbc.ScalarProgram.FirstFree];
            for (int i = 0; i < reg.Length; i++) reg[i] = (float)rng.NextDouble();
            // Inputs the program fills from the surface take those registers' values; the rest read as its fallback.
            foreach (var ((r, c), at) in p.Inputs) inputs[r][c] = reg[at];
            float time = reg[Frostbite.Dxbc.ScalarProgram.Time];
            var cam = new[] { reg[20], reg[21], reg[22] };
            // The cube a face is looked up in holds its number, as a byte.
            var faces = shader.Variables.Any(v => v.Name == Sm4Expressions.OlderFacesName) ? shader.Cubes : new HashSet<int>();
            float Texel(int register, float u, float v, float layer, int ch) => faces.Contains(register) ? MathF.Floor(Noise(register, u, v, layer, ch) * 6) / 255 : pass.Alone && !pass.Textures.ContainsKey(register) ? u == 0 && v == 0 && ch == 0 ? 1e6f : 0 : Noise(register, u, v, layer, ch);
            static float Noise(int register, float u, float v, float layer, int ch) => (float)((Math.Sin(u * 12.9898 + v * 78.233 + layer * 37.719 + register * 3.1 + ch * 1.7) * 43758.5453) % 1 + 1) % 1;
            // The expressions against the program.
            var values = p.Expressions.Evaluate((r, c) => r == -1 ? cam[c] : r == -2 ? time : p.Inputs.TryGetValue((r, c), out var at) ? reg[at] : 1, Texel);
            var run = p.Program.Run(i => reg[i], (slot, u, v, layer) => Enumerable.Range(0, 4).Select(ch => Texel(slot, u, v, layer, ch)).ToArray());
            for (int k = 0; k < p.Roots.Length; k++)
            {
                float a = values[p.Roots[k]], b = run[p.Program.Outputs[k]];
                if (float.IsFinite(a) && float.IsFinite(b)) worst = Math.Max(worst, Math.Abs(a - b) / Math.Max(1, Math.Abs(a)));
                else if (float.IsFinite(a) != float.IsFinite(b)) worst = Math.Max(worst, 1);
                if (Environment.GetEnvironmentVariable("CHECK") == "1" && !(Math.Abs(a - b) < 1e-3f)) Console.WriteLine($"   root {k} node {p.Roots[k]} {p.Expressions.Nodes[p.Roots[k]]} expr {a} program {b} at r{p.Program.Outputs[k]}");
            }
            // The expressions against the bytecode: the G-buffer targets themselves.
            var cpu = new Frostbite.Dxbc.Sm4Interpreter(shader);
            foreach (var v in shader.Variables.Where(v => v.Slot >= 0)) cpu.Constants.TryAdd(v.Slot, new float[1024]);
            foreach (var v in shader.Variables)
            {
                if (v.Slot < 0) continue;
                var name = v.Name.StartsWith("external_") ? v.Name[9..] : v.Name;
                float[] value = v.Name == "cameraPos" ? cam : v.Name == "time" ? new[] { time, time, time, time } : name.Contains("Levolution", StringComparison.OrdinalIgnoreCase) ? null
                    : vectors?.TryGetValue(name, out var o) == true || pass.Vectors.TryGetValue(name, out o) ? new[] { o.x, o.y, o.z, o.w } : v.Default;
                if (value is null) continue;
                for (int k = 0; k < Math.Min(value.Length, v.Size / 4); k++) cpu.Constants[v.Slot][v.Offset / 4 + k] = value[k];
            }
            // The sun and the turns onto a cube's faces, which the engine binds.
            var engine = Enumerable.Range(0, 24).Select(_ => (float)rng.NextDouble()).ToArray();
            foreach (var v in shader.Variables)
                if (v.Name is Sm4Expressions.SunName or Sm4Expressions.SunColorName or Sm4Expressions.OlderSunName or Sm4Expressions.OlderSunColorName) Array.Copy(engine, v.Name is Sm4Expressions.SunName or Sm4Expressions.OlderSunName ? 0 : 3, cpu.Constants[v.Slot], v.Offset / 4, 3);
                else if (v.Name is Sm4Expressions.FacesName or Sm4Expressions.OlderFacesName) for (int face = 0; face < 6; face++) Array.Copy(engine, 6, cpu.Constants[v.Slot], v.Offset / 4 + face * 12, 12);
            for (int i = 0; i < 32; i++) Array.Copy(inputs[i], cpu.Inputs[i], 4);
            foreach (var ((r, c), at) in p.Inputs) cpu.Inputs[r][c] = pass.Inputs?.Turned(r, c) == true ? -reg[at] : reg[at];
            for (int i = 0; i < 32; i++) for (int c = 0; c < 4; c++) if (pass.Inputs?.Still(i, c) is { } still) cpu.Inputs[i][c] = still;
                else if (!p.Inputs.ContainsKey((i, c))) cpu.Inputs[i][c] = (pass.Inputs?.Turned(i, c) == true ? -1 : 1);
            // Seen from the front.
            foreach (var front in shader.Inputs.Where(i => i.SystemValue == 9)) cpu.Inputs[front.Register][0] = 1;
            cpu.Sample = (pc, t, u, v, w) => { float layer = shader.Arrays.Contains(t) ? w : 0; return (Texel(t, u, v, layer, 0), Texel(t, u, v, layer, 1), Texel(t, u, v, layer, 2), Texel(t, u, v, layer, 3)); };
            if (!cpu.Run() || cpu.Discarded) continue;
            var ev = p.Expressions.Evaluate((r, c) => r == -1 ? cam[c] : r == -2 ? time : r == Sm4Expressions.SunRegister ? engine[c] : r == Sm4Expressions.SunColorRegister ? engine[3 + c] : r == Sm4Expressions.FaceRegister ? engine[6 + c] : pass.Inputs?.Turned(r, c) == true ? -cpu.Inputs[r][c] : cpu.Inputs[r][c], Texel);
            // The targets the program reads: the normal and smoothness, the albedo, and a decal's coverage.
            for (int o = 0; o < 2; o++)
                for (int c = 0; c < 4; c++)
                {
                    if (o == 1 && c == 3 && !p.Blended) continue;
                    float a = cpu.Outputs[o][c], b = ev[p.Expressions.Outputs[o][c]];
                    // One of whole numbers.
                    if (shader.Outputs.Any(x => x.Register == o && x.Integer) && p.Expressions.WholeOf(p.Expressions.Outputs[o][c]) is { } whole) (a, b) = (BitConverter.SingleToUInt32Bits(a), ev[whole]);
                    if (float.IsFinite(a) && float.IsFinite(b)) worst = Math.Max(worst, Math.Abs(a - b) / Math.Max(1, Math.Abs(a)));
                    if (Environment.GetEnvironmentVariable("CHECK") == "1" && !(Math.Abs(a - b) < 1e-3f)) Console.WriteLine($"   o{o}.{"xyzw"[c]} cpu {a} expr {b}");
                }
        }
        return worst;
    }
}

static partial class Program
{
    /// <summary>sdbdecals {shaderdb res} - how many graphs have a main, glow and decal pass.</summary>
    static void RunSdbDecals(AssetDatabase db, string res)
    {
        var sdb = ShaderDatabase.Read(db.GetResData(db.Res[res]));
        Console.WriteLine($"{sdb.Textures.Count} graphs: {sdb.Passes.Count} main, {sdb.Emissions.Count} glow, {sdb.Decals.Count} decal, {sdb.Veils.Count} veil");
        var names = new Dictionary<uint, string>();
        foreach (var n in db.Ebx.Keys) names.TryAdd(ShaderDatabase.Hash(n), n);
        foreach (var h in sdb.Textures.Keys.Where(h => !sdb.Passes.ContainsKey(h)))
            Console.WriteLine($"  {(sdb.Decals.ContainsKey(h) ? "decal" : sdb.Veils.ContainsKey(h) ? "veil " : "none ")} {names.GetValueOrDefault(h) ?? h.ToString("X8")}");
    }
}

static partial class Program
{
    static string Expr(Frostbite.Dxbc.Sm4Expressions e, int id, int depth = 6)
    {
        var n = e.Nodes[id];
        if (n.Op == Frostbite.Dxbc.ScalarOp.Const) return n.Value.ToString("G4");
        if (n.Op == Frostbite.Dxbc.ScalarOp.Input) return $"v{n.Register}.{"xyzw"[Math.Max(0, n.Channel)]}";
        if (n.Reads) return $"t{n.Register}({Expr(e, n.A, depth - 1)},{Expr(e, n.B, depth - 1)}).{"xyzw"[n.Channel]}";
        if (depth <= 0) return "#" + id;
        int arity = Frostbite.Dxbc.Sm4Expressions.Arity(n.Op);
        var args = new[] { n.A, n.B, n.C }.Take(arity).Select(a => Expr(e, a, depth - 1));
        return $"{n.Op}({string.Join(", ", args)})";
    }

    /// <summary>passexpr {level} {mesh} {material id} - a section's G-buffer targets as expressions.</summary>
    static void RunPassExpr(AssetDatabase db, string level, string mesh, int id)
    {
        var sdb = LevelShaderDatabases.Of(db);
        sdb.Load(level + "/shaderdb");
        if ((sdb.GraphPass(mesh, id) ?? sdb.GraphDecal(mesh, id)) is not { } found) { Console.WriteLine("no pass"); return; }
        var vectors = MeshVariationIndex.MaterialVectors(db, mesh, id);
        var shader = Frostbite.Dxbc.Sm4Shader.Read(found.Pass.Code, 0);
        foreach (var v in shader.Variables) Console.WriteLine($"  var {v.Name} slot {v.Slot} offset {v.Offset} size {v.Size} default {(v.Default is null ? "-" : string.Join(",", v.Default))}");
        var e = Frostbite.Dxbc.Sm4Expressions.Read(shader, name => { var nm = name.StartsWith("external_") ? name[9..] : name; return vectors.TryGetValue(nm, out var o) || found.Pass.Vectors.TryGetValue(nm, out o) ? new[] { o.x, o.y, o.z, o.w } : shader.Variables.First(x => x.Name == name).Default; });
        Console.WriteLine(e.Failure ?? "ok");
        for (int o = 0; o < 2; o++) for (int c = 0; c < 4; c++) Console.WriteLine($"o{o}.{"xyzw"[c]} = {Expr(e, e.Outputs[o][c])}");
        Console.WriteLine($"kill = {Expr(e, e.Kill)}");
    }
}
