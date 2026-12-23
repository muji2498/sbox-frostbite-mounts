using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Dxbc;
using Frostbite.Fb2017;
using Frostbite.Resources;

static partial class Program
{
    static readonly HashSet<string> Printed = new();

    /// <summary>rvm {level} {mesh filter} - the pixel shaders the sections of a level's meshes are drawn with and what each register takes.</summary>
    static void RunRenderDatabase(AssetDatabase db, string level, string filter)
    {
        var res = db.Res[level + "/rvmdatabase_dx11rvmdatabase"];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var data = db.GetResData(res);
        long read = watch.ElapsedMilliseconds;
        var database = RvmDatabase.Read(data, res.ResMeta);
        Console.WriteLine($"{database.Surfaces.Count} surfaces (read {read} ms, parsed {watch.ElapsedMilliseconds - read} ms)");
        foreach (var mesh in Frostbite.Levels.LevelReader.Read(db, level).Meshes.Select(m => m.Mesh).Distinct().Where(m => m.Contains(filter)).OrderBy(m => m))
        {
            if (!db.Res.TryGetValue(mesh + "_mesh/blocks", out var blocks)) { Console.WriteLine($"{mesh}: no blocks"); continue; }
            Console.WriteLine(mesh);
            RunRenderDatabaseMesh(db, database, ShaderBlockDepot.Read(db.GetResData(blocks), blocks.ResMeta), db.ReadMeshSet(db.Res[mesh]));
        }
    }

    static void RunRenderDatabaseMesh(AssetDatabase db, RvmDatabase database, ShaderBlockDepot depot, MeshSet set)
    {
        for (int s = 0; s < set.Lods[0].Sections.Count; s++)
        {
            var guid = depot.SurfaceShader(0, s);
            Console.WriteLine($"#{s} [{set.Lods[0].Sections[s].MaterialName}] {guid} {(database.Surfaces.Contains(guid) ? "" : "NOT IN THE LEVEL")}");
            var parameters = depot.GetTextureParams(0, s).Concat(depot.GetParams(0, s)).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First());
            string Value(ulong key, byte[] initial)
            {
                if (parameters.TryGetValue(key, out var p))
                    return p.IsTexture ? db.TextureByInstanceGuid.GetValueOrDefault(p.TextureGuid) ?? p.TextureGuid.ToString() : p.IsVector ? string.Join(",", p.Vector.Select(x => x.ToString("G4"))) : Convert.ToHexString(p.Value);
                return initial is null ? "unset" : "default " + (initial.Length % 4 == 0 ? string.Join(",", Enumerable.Range(0, initial.Length / 4).Select(i => BitConverter.ToSingle(initial, i * 4).ToString("G4"))) : Convert.ToHexString(initial));
            }
            foreach (var p in database.PixelShaders(guid))
            {
                var shader = Sm4Shader.Read(p.Code, 0);
                Console.WriteLine($"  {Convert.ToHexString(p.Code, 4, 8)} {p.Code.Length} bytes {shader?.Instructions.Count} in {string.Join(" ", shader.Inputs.Select(i => $"{i.Name}{i.Index}:{i.Mask:x}"))} out {string.Join(" ", shader.Outputs.Select(o => $"{o.Name}{o.Index}:{o.Mask:x}"))}");
                if (Environment.GetEnvironmentVariable("EXPR") is { Length: > 0 } wanted && shader.Outputs.Count(o => o.Name == "SV_Target") == int.Parse(wanted) && Printed.Add(Convert.ToHexString(p.Code, 4, 16)))
                {
                    foreach (var c in p.Constants)
                    {
                        var v = parameters.TryGetValue(c.Parameter, out var q) && q.IsVector ? q.Vector : c.Default is { Length: >= 4 } d ? Enumerable.Range(0, d.Length / 4).Select(i => BitConverter.ToSingle(d, i * 4)).ToArray() : c.Default is null && c.Source != RvmDatabase.Source.CameraPosition && Environment.GetEnvironmentVariable("ENGINE") == "1" ? Enumerable.Range(0, c.Size / 4).Select(i => 1000f * c.Buffer + (c.Offset + i * 4) / 10000f + 0.00001f).ToArray() : null;
                        shader.Variables.Add((c.Buffer, c.Source == RvmDatabase.Source.CameraPosition ? "cameraPos" : $"{c.Parameter:x16} {c.Buffer} {c.Offset}", c.Offset, c.Size, v));
                    }
                    shader.Variables.RemoveAll(x => x.Slot == 2 && x.Offset == 0x120);
                    shader.Variables.Add((2, Sm4Expressions.FacesName, 0x120, 288, null));
                    shader.Variables.Add((0, Sm4Expressions.SunName, 0, 16, null));
                    shader.Variables.Add((0, Sm4Expressions.SunColorName, 16, 16, null));
                    var e = Sm4Expressions.Read(shader, name => shader.Variables.First(x => x.Name == name).Default);
                    Console.WriteLine("      " + (e.Failure ?? "ok"));
                    var roots = Enumerable.Range(0, 16).Where(i => e.Nodes[e.Outputs[i / 4][i % 4]].Op != ScalarOp.Unknown && e.Reach(new[] { e.Outputs[i / 4][i % 4] }).All(n => e.Nodes[n].Op != ScalarOp.Unknown)).ToArray();
                    Console.WriteLine(HlslProgram.Function(e, "Targets", roots.Select(i => e.Outputs[i / 4][i % 4]).Append(e.Kill).ToArray(), roots.Append(16).ToArray(), (r, c) => r == Sm4Expressions.SunRegister ? $"sun.{"xyz"[c]}" : r == Sm4Expressions.SunColorRegister ? $"suncol.{"xyz"[c]}" : r == Sm4Expressions.FaceRegister ? $"face[{c / 4}].{"xyzw"[c % 4]}" : r < 0 ? $"cam{-r}.{"xyz"[c]}" : $"v{r}.{"xyzw"[c]}", t => $"t{t}", _ => false, "s", 24, 17));
                }
                if (Environment.GetEnvironmentVariable("ASM") is { Length: > 0 } asm && Convert.ToHexString(p.Code, 4, 8).StartsWith(asm) && Printed.Add("asm"))
                    foreach (var (ins, at) in shader.Instructions.Select((x, i) => (x, i))) Console.WriteLine($"      {at,4} {((int)ins.Op > 108 ? "#" : "")}{ins.Op}{(ins.Saturate ? "_sat" : "")} {string.Join(", ", ins.Operands.Select(Operand))}");
                if (Environment.GetEnvironmentVariable("OPS") == "1" && shader.Outputs.Count(o => o.Name == "SV_Target") == 4 && Printed.Add(Convert.ToHexString(p.Code, 4, 16)))
                    Console.WriteLine("      ops " + string.Join(" ", shader.Instructions.Where(i => (int)i.Op > 108 || i.Op is Sm4Op.UDiv or Sm4Op.Ld).Select(i => i.Op).Distinct()));
                if (Environment.GetEnvironmentVariable("VS") == "1" && Printed.Add("vs" + Convert.ToHexString(p.Code, 4, 16)))
                {
                    var vs = p.Vertex is null ? null : Sm4Shader.Read(p.Vertex, 0);
                    Console.WriteLine(vs is null ? $"      vs none ({p.Vertex?.Length})" : $"      vs {vs.Instructions.Count} in {string.Join(" ", vs.Inputs.Select(i => $"{i.Name}{i.Index}=v{i.Register}"))} out {string.Join(" ", vs.Outputs.Select(i => $"{i.Name}{i.Index}=o{i.Register}"))} layout {string.Join(" ", p.Layout.Select(l => $"{l.Index}:{l.Stream}+{l.Offset}/{l.Size}"))} {Sm4Expressions.ReadVertex(vs).Failure}");
                    if (vs is not null && Environment.GetEnvironmentVariable("ASM") == "VS")
                        foreach (var (ins, at) in vs.Instructions.Select((x, i) => (x, i))) Console.WriteLine($"      {at,4} {ins.Op}{(ins.Saturate ? "_sat" : "")} {string.Join(", ", ins.Operands.Select(Operand))}");
                }
                if (Environment.GetEnvironmentVariable("BIND") != "1") continue;
                foreach (var (register, key) in p.Textures.OrderBy(t => t.Key)) Console.WriteLine($"      t{register} {key:x16} {Value(key, null)}");
                foreach (var c in p.Constants.Where(c => c.Source != RvmDatabase.Source.Engine)) Console.WriteLine($"      cb{c.Buffer}+{c.Offset:x} {c.Size} {c.Source} {c.Parameter:x16} {Value(c.Parameter, c.Default)}");
            }
        }
    }

    /// <summary>programs {level} [mesh filter] - each level mesh section's own shader translated as the mount does it,
    /// checked against the original bytecode run on the CPU; HLSL=1 prints each as HLSL.</summary>
    static void RunPrograms(AssetDatabase db, string level, string filter)
    {
        db.Formats.Materials.LoadShaders(db, level);
        var stats = new System.Collections.Concurrent.ConcurrentDictionary<string, SurfaceTexture>();
        SurfaceTexture Info(string name) => stats.GetOrAdd(name, _ =>
        {
            try
            {
                if (db.Res.TryGetValue(name, out var r) && db.ReadTexture(r) is { } h && TextureDecoder.Stats(h, db.GetChunkData(h.ChunkId)) is { } s) return new SurfaceTexture(s.Mean, s.Deviation, h.IsSrgb);
            }
            catch { }
            return null;
        });
        if (filter != null) GBufferProgram.Trace = Console.WriteLine;
        var sections = new List<(string Label, SurfaceShader Shader, bool Blended)>();
        int none = 0;
        foreach (var mesh in Frostbite.Levels.LevelReader.Read(db, level).Meshes.Select(m => m.Mesh).Distinct().OrderBy(m => m))
        {
            if (filter != null && !mesh.Contains(filter) || !db.Res.TryGetValue(mesh, out var res)) continue;
            MeshSet set; try { set = db.ReadMeshSet(res); } catch { continue; }
            var materials = db.Formats.Materials.Open(db, mesh, false, Console.WriteLine);
            for (int i = 0; i < set.Lods[0].Sections.Count; i++)
                // One with no name only casts shadows.
                if (string.IsNullOrEmpty(set.Lods[0].Sections[i].MaterialName)) continue;
                else if (materials.Shader(set.Lods[0].Sections[i], i, false) is { } shader) sections.Add(($"{mesh} [{set.Lods[0].Sections[i].MaterialName}]", shader, false));
                else if (materials.Shader(set.Lods[0].Sections[i], i, true) is { } decal) sections.Add(($"{mesh} [{set.Lods[0].Sections[i].MaterialName}] blended", decal, true));
                else none++;
        }
        var results = new System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<(GBufferProgram Program, string Why, float Error)>>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var keys = new string[sections.Count];
        System.Threading.Tasks.Parallel.For(0, sections.Count, i =>
        {
            var source = sections[i].Shader.Read();
            keys[i] = source.Key;
            _ = results.GetOrAdd(source.Key, _ => new(() =>
            {
                try
                {
                    var made = source.Translate(Info, sections[i].Blended, out var why);
                    var pass = made is null ? null : source.Passes.First(p => GBufferProgram.Translate(p, Info, source.Vectors, n => source.Textures?.GetValueOrDefault(n), out var _) is { } other && other.Blended == sections[i].Blended);
                    if (made is not null && pass.Inputs is { } inputs && made.Expressions.Reach(made.Roots).Select(x => made.Expressions.Nodes[x]).Where(n => n.Op == ScalarOp.Input && n.Register >= 0 && !inputs.Known.ContainsKey((n.Register, n.Channel))).OrderBy(n => (n.Register, n.Channel)).ToList() is { Count: > 0 } guessed)
                        why += $" [guessed {string.Join(" ", guessed.Select(n => $"v{n.Register}.{"xyzw"[n.Channel]}={(made.Inputs.TryGetValue((n.Register, n.Channel), out int at) ? "i" + at : "1")}"))} in {Convert.ToHexString(pass.Code, 4, 8)}]";
                    return (made, why, made is null ? 0 : Check(pass, made, source.Vectors));
                }
                catch (Exception e) { return (null, "threw " + e, 0); }
            })).Value;
        });
        int translated = 0, blended = 0, differ = 0, glow = 0, smooth = 0, normals = 0;
        var reasons = new Dictionary<string, (int Count, string Example)>();
        var functions = new HashSet<string>();
        for (int i = 0; i < sections.Count; i++)
        {
            var (program, why, error) = results[keys[i]].Value;
            if (filter != null || error > 1e-3f) Console.WriteLine($"{sections[i].Label}: {why} | check {error:G3}");
            if (program is null) { var k = why.Split('\n')[0]; var r = reasons.GetValueOrDefault(k, (0, sections[i].Label)); reasons[k] = (r.Item1 + 1, r.Item2); continue; }
            translated++;
            if (program.Blended) blended++;
            if (error > 1e-3f) differ++;
            if (program.Emission[0] >= 0) glow++;
            if (program.Smoothness >= 0) smooth++;
            if (program.Normal[0] >= 0) normals++;
            var text = program.Function("Program", false);
            if (functions.Add(text) && Environment.GetEnvironmentVariable("HLSL") == "1") Console.WriteLine(string.Join(" ", program.Textures) + "\n" + text);
        }
        Console.WriteLine($"{translated}/{sections.Count} sections translated, {blended} blended ({none} more have no shader), {differ} differ from their shader; {normals} with normals, {smooth} smoothness, {glow} glow; {functions.Count} distinct programs, {watch.ElapsedMilliseconds} ms");
        foreach (var (why, r) in reasons.OrderByDescending(r => r.Value.Count)) Console.WriteLine($"  {r.Count,4} {why}\n         e.g. {r.Example}");
    }

    static string Operand(Sm4Operand o)
    {
        string index = o.Index is null ? "" : string.Join("", o.Index.Select((x, d) => d == 0 && x.Relative is null ? x.Offset.ToString() : $"[{(x.Relative is null ? "" : Operand(x.Relative) + "+")}{x.Offset}]"));
        string text = o.Type == Sm4OperandType.Immediate32 ? "(" + string.Join(",", o.Immediate.Select(v => Math.Abs(BitConverter.UInt32BitsToSingle(v)) is > 1e-6f and < 1e9f ? BitConverter.UInt32BitsToSingle(v).ToString("G5") : ((int)v).ToString())) + ")" : $"{o.Type switch { Sm4OperandType.Temp => "r", Sm4OperandType.Input => "v", Sm4OperandType.Output => "o", Sm4OperandType.IndexableTemp => "x", Sm4OperandType.ConstantBuffer => "cb", Sm4OperandType.Resource => "t", Sm4OperandType.Sampler => "s", _ => o.Type.ToString() }}{index}.{(o.Mask != 15 ? string.Concat(Enumerable.Range(0, 4).Where(i => (o.Mask & 1 << i) != 0).Select(i => "xyzw"[i])) : string.Concat(o.Swizzle.Select(c => "xyzw"[c])))}";
        return o.Modifier switch { 1 => "-" + text, 2 => $"|{text}|", 3 => $"-|{text}|", _ => text };
    }
}
