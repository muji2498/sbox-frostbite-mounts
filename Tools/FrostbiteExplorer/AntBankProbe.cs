using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>antbank {res} - parse an animation bank resource by name: its packaging and object types.</summary>
    static void RunAntBank(AssetDatabase db, string name)
    {
        if (!db.Res.TryGetValue(name, out var res)) { Console.WriteLine($"no res {name}; ebx {(db.Ebx.ContainsKey(name) ? "yes" : "no")}"); return; }
        var data = db.GetResData(res);
        Console.WriteLine($"{res.Name}: type 0x{res.ResType:X8}, {data.Length} bytes, head {BitConverter.ToString(data, 0, Math.Min(32, data.Length))}");
        try
        {
            var bank = new Frostbite.Ant.AntBank(data);
            Console.WriteLine($"packaging {bank.Packaging}, {bank.Objects.Count} objects");
            foreach (var g in bank.Objects.GroupBy(o => o.Type).OrderByDescending(g => g.Count()).Take(40)) Console.WriteLine($"{g.Count(),6} {g.Key}");
        }
        catch (Exception e) { Console.WriteLine($"bank failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace?.Split('\n').FirstOrDefault()}"); }
    }
}
static partial class Program
{
    /// <summary>antchunk {antstate ebx} - the chunk an AntStateAsset streams from, and what's in it.</summary>
    static void RunAntChunk(AssetDatabase db, string name)
    {
        var root = db.GetPartition(name).Root;
        var id = root["StreamingGuid"] is Guid g ? g : Guid.Empty;
        var data = db.GetChunkData(id);
        Console.WriteLine($"chunk {id}: {(data == null ? "missing" : data.Length + " bytes")}, ChunkSize field {root["ChunkSize"]}");
        if (data == null) return;
        Console.WriteLine(BitConverter.ToString(data, 0, Math.Min(96, data.Length)));
        try
        {
            var bank = new Frostbite.Ant.AntBank(data);
            Console.WriteLine($"packaging {bank.Packaging}, {bank.Objects.Count} objects");
            foreach (var gr in bank.Objects.GroupBy(o => o.Type).OrderByDescending(x => x.Count()).Take(40)) Console.WriteLine($"{gr.Count(),6} {gr.Key}");
        }
        catch (Exception e) { Console.WriteLine($"bank failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace?.Split('\n').FirstOrDefault()}"); }
    }
}
static partial class Program
{
    /// <summary>antfind {word} - resources and ebx whose names hold the word, with types.</summary>
    static void RunAntFind(AssetDatabase db, string word)
    {
        foreach (var r in db.Res.Values.Where(r => r.Name.Contains(word, StringComparison.OrdinalIgnoreCase)).Take(40))
            Console.WriteLine($"res 0x{r.ResType:X8} {r.Name} {r.OriginalSize}");
        int n = 0;
        foreach (var r in db.Res.Values.GroupBy(r => r.ResType).OrderByDescending(g => g.Count()))
            if (n++ < 40) Console.WriteLine($"type 0x{r.Key:X8} x{r.Count()} e.g. {r.First().Name}");
    }
}
static partial class Program
{
    /// <summary>antgd {res} - the "GD." sections in a bank, by offset, tag and size.</summary>
    static void RunAntGd(AssetDatabase db, string name)
    {
        var data = db.GetResData(db.Res[name]);
        Console.WriteLine($"{data.Length} bytes; header words: {string.Join(" ", Enumerable.Range(0, 16).Select(i => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i * 4)).ToString("X8")))}");
        int shown = 0;
        var counts = new System.Collections.Generic.Dictionary<string, int>();
        for (int p = 0; p + 16 <= data.Length; p++)
        {
            if (data[p] != 'G' || data[p + 1] != 'D' || data[p + 2] != '.') continue;
            var tag = System.Text.Encoding.ASCII.GetString(data, p, 8);
            counts.TryGetValue(tag, out var had); counts[tag] = had + 1;
            if (shown++ < 30) Console.WriteLine($"{p,10} {tag} size le {BitConverter.ToUInt32(data, p + 8)} be {System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 8))}");
        }
        foreach (var c in counts) Console.WriteLine($"{c.Key}: {c.Value}");
    }
}
static partial class Program
{
    /// <summary>anthex {res} {offset} {count} - bytes of a resource, hex and text.</summary>
    static void RunAntHex(AssetDatabase db, string name, int offset, int count)
    {
        var data = db.GetResData(db.Res[name]);
        for (int p = offset; p < Math.Min(data.Length, offset + count); p += 16)
        {
            var row = data.AsSpan(p, Math.Min(16, data.Length - p)).ToArray();
            Console.WriteLine($"{p,10}  {BitConverter.ToString(row).Replace('-', ' '),-47}  {new string(row.Select(b => b >= 32 && b < 127 ? (char)b : '.').ToArray())}");
        }
    }
}
static partial class Program
{
    /// <summary>antobj {res[,res...]} {type or name word} [max] - objects whose type or name holds the word, references named across the banks.</summary>
    static void RunAntObj(AssetDatabase db, string banks, string word, int max)
    {
        var all = banks.Split(',').Select(n => new Frostbite.Ant.AntBank(db.GetResData(db.Res[n]))).ToList();
        var byId = new System.Collections.Generic.Dictionary<Guid, Frostbite.Ant.AntObject>();
        foreach (var b in all) foreach (var o in b.Objects) if (o.Guid != Guid.Empty) byId.TryAdd(o.Guid, o);
        string Show(object v, int depth) => v switch
        {
            Guid g when g == Guid.Empty => "-",
            Guid g => byId.TryGetValue(g, out var t) ? $"<{t.Type} {t.Name}>" : $"?{g.ToString()[..8]}",
            object[] a => "[" + string.Join(", ", a.Take(12).Select(x => Show(x, depth))) + (a.Length > 12 ? $", ...{a.Length}" : "") + "]",
            Frostbite.Ant.AntObject o when depth < 2 => "{" + string.Join(", ", o.Fields.Select(kv => kv.Key + "=" + Show(kv.Value, depth + 1))) + "}",
            Array a => $"{v.GetType().GetElementType()?.Name}[{a.Length}]",
            _ => v?.ToString() ?? "null",
        };
        int n = 0;
        foreach (var b in all)
            foreach (var o in b.Objects.Where(o => o.Type == word || (o.Name ?? "").Contains(word, StringComparison.OrdinalIgnoreCase)))
            {
                if (n++ >= max) return;
                Console.WriteLine($"== {o.Type} {o.Name} (base {o.BaseType})");
                foreach (var kv in o.Fields.Where(kv => kv.Key is not ("__guid" or "__key" or "__name"))) Console.WriteLine($"   {kv.Key} = {Show(kv.Value, 0)}");
            }
    }
}
static partial class Program
{
    /// <summary>antparents {res[,res...]} {name} [depth] - what refers to a named object, and what refers to those.</summary>
    static void RunAntParents(AssetDatabase db, string banks, string name, int depth)
    {
        var all = banks.Split(',').Select(n => new Frostbite.Ant.AntBank(db.GetResData(db.Res[n]))).ToList();
        var parents = new System.Collections.Generic.Dictionary<Guid, System.Collections.Generic.List<(Frostbite.Ant.AntObject, string)>>();
        void Walk(Frostbite.Ant.AntObject owner, string field, object v, Frostbite.Ant.AntBank bank)
        {
            switch (v)
            {
                case Guid g when g != Guid.Empty: if (!parents.TryGetValue(g, out var l)) parents[g] = l = new(); l.Add((owner, field)); break;
                case object[] a: foreach (var x in a) Walk(owner, field, x, bank); break;
                case Frostbite.Ant.AntObject o: foreach (var kv in o.Fields) Walk(owner, field + "." + kv.Key, kv.Value, bank); break;
            }
        }
        foreach (var b in all)
            foreach (var o in b.Objects)
            {
                foreach (var kv in o.Fields) if (kv.Key is not ("__guid" or "__key")) Walk(o, kv.Key, kv.Value, b);
                // embedded objects (DataRefs) refer on behalf of their owner
                foreach (var kv in o.Fields.Where(kv => kv.Key != "__base" && (kv.Value is long || kv.Value is object[] { Length: > 0 } a && a.All(x => x is long))))
                    foreach (var e in b.Embedded(o, kv.Key)) foreach (var ekv in e.Fields) if (ekv.Key is not ("__guid" or "__key")) Walk(o, kv.Key + ">" + ekv.Key, ekv.Value, b);
            }
        var start = all.SelectMany(b => b.Objects).Where(o => o.Name == name).ToList();
        void Up(Frostbite.Ant.AntObject o, int level, System.Collections.Generic.HashSet<Frostbite.Ant.AntObject> seen)
        {
            if (level > depth || !seen.Add(o)) return;
            if (!parents.TryGetValue(o.Guid, out var ps)) return;
            foreach (var (p, f) in ps.Take(8))
            {
                Console.WriteLine($"{new string(' ', level * 2)}<- {p.Type} {p.Name} .{f}");
                Up(p, level + 1, seen);
            }
        }
        foreach (var s in start) { Console.WriteLine($"{s.Type} {s.Name}"); Up(s, 1, new()); }
    }
}
static partial class Program
{
    /// <summary>ant2clip {res[,res...]} {controller} - a clip controller's animation, its channel map and hierarchy slots.</summary>
    static void RunAnt2Clip(AssetDatabase db, string banks, string name)
    {
        var all = banks.Split(',').Select(n => new Frostbite.Ant.AntBank(db.GetResData(db.Res[n]))).ToList();
        var byId = new System.Collections.Generic.Dictionary<Guid, Frostbite.Ant.AntObject>();
        foreach (var b in all) foreach (var o in b.Objects) if (o.Guid != Guid.Empty) byId.TryAdd(o.Guid, o);
        Frostbite.Ant.AntObject Find(object v) => v is Guid g && byId.TryGetValue(g, out var o) ? o : null;
        var ctrl = all.SelectMany(b => b.Objects).First(o => o.Name == name && o.Type == "ClipControllerAsset");
        Console.WriteLine("controller: " + string.Join(", ", ctrl.Fields.Where(kv => !kv.Key.StartsWith("__")).Select(kv => $"{kv.Key}={(Find(kv.Value) is { } t ? t.Type + " " + t.Name : kv.Value)}")));
        var anim = Find(ctrl["Anim"]);
        Console.WriteLine($"anim: {anim?.Type} {anim?.Name} additive {anim?["Additive"]}");
        var map = Find(anim?["ChannelToDofAsset"]);
        var ids = map?["DofIds"] as uint[] ?? Array.Empty<uint>();
        Console.WriteLine($"DofIds x{ids.Length}: {string.Join(" ", ids.Take(40))}");
        var slots = new System.Collections.Generic.List<string>();
        void Flatten(Frostbite.Ant.AntObject h, int depth)
        {
            if (h is null || depth > 6) return;
            foreach (var l in (h["LayoutAssets"] as object[] ?? Array.Empty<object>()).Select(Find))
            {
                var s = (l?["Slots"] as object[] ?? Array.Empty<object>()).OfType<Frostbite.Ant.AntObject>().ToList();
                Console.WriteLine($"{new string(' ', depth * 2)}layout {l?.Type} {l?.Name}: {s.Count} slots  {string.Join(" ", s.Take(6).Select(x => x["Name"]))}");
                foreach (var x in s) slots.Add($"{x["Name"]}");
            }
            foreach (var c in (h["Children"] as object[] ?? Array.Empty<object>()).Select(Find)) { Console.WriteLine($"{new string(' ', depth * 2)}child {c?.Name}"); Flatten(c, depth + 1); }
        }
        Flatten(Find(anim?["DofSetList"]), 0);
        Console.WriteLine($"{slots.Count} slots; max DofId {(ids.Length > 0 ? ids.Max() : 0)}");
        // try a few hashes of slot names
        uint Fnv(string s) { uint h = 0x811c9dc5; foreach (var c in s) { h *= 0x01000193; h ^= c; } return h; }
        uint Djb(string s) { uint h = 5381; foreach (var c in s) h = h * 33 ^ c; return h; }
        var set = new System.Collections.Generic.HashSet<uint>(ids);
        var rig = all.SelectMany(b => b.Objects).FirstOrDefault(o => o.Type == "RigAsset" && o.Name == Environment.GetEnvironmentVariable("ANT_RIG"));
        if (rig is not null)
        {
            var rigIds = rig["DofIds"] as uint[] ?? Array.Empty<uint>();
            var starts = rig["DofSetIdIndices"] as uint[] ?? Array.Empty<uint>();
            var sets = (rig["RigDofSets"] as object[] ?? Array.Empty<object>()).Select(Find).ToList();
            var rigSlots = new System.Collections.Generic.List<string>();
            for (int k = 0; k < sets.Count; k++)
            {
                var s = (sets[k]?["Slots"] as object[] ?? Array.Empty<object>()).OfType<Frostbite.Ant.AntObject>().Select(x => $"{x["Name"]}").ToList();
                Console.WriteLine($"  set {k} {sets[k]?.Type} {sets[k]?.Name} start {(k < starts.Length ? starts[k] : 0)} slots {s.Count} (have {rigSlots.Count})");
                rigSlots.AddRange(s);
            }
            Console.WriteLine($"rig {rig.Name}: {rigIds.Length} ids, {rigSlots.Count} slots");
            var nameOf = new System.Collections.Generic.Dictionary<uint, string>();
            for (int k = 0; k < rigIds.Length && k < rigSlots.Count; k++) nameOf.TryAdd(rigIds[k], rigSlots[k]);
            Console.WriteLine($"mapped {ids.Count(nameOf.ContainsKey)}/{ids.Length}: " + string.Join(" ", ids.Take(60).Select(i => nameOf.TryGetValue(i, out var nn) ? nn : "?")));
        }
        Console.WriteLine("SLOTS " + string.Join("|", slots.Distinct()));
        Console.WriteLine("IDS " + string.Join(" ", ids));
        Console.WriteLine($"fnv hits {slots.Count(s => set.Contains(Fnv(s)))}, djb hits {slots.Count(s => set.Contains(Djb(s)))}, index hits {ids.Count(i => i < slots.Count)}");
    }
}
static partial class Program
{
    /// <summary>antweapon {res[,res...]} {weapon} - a weapon's clips by chooser, decoded, with how smoothly each moves.</summary>
    static void RunAntWeapon(AssetDatabase db, string banks, string weapon)
    {
        var lib = new Frostbite.Ant.Ant2Library(banks.Split(',').Select(n => new Frostbite.Ant.AntBank(db.GetResData(db.Res[n]))));
        var byKey = Guid.TryParse(weapon, out var key);
        if (!byKey && db.GetPartition(weapon)?.Objects.FirstOrDefault(o => o.Type == "SoldierWeaponData") is { } swd)
            foreach (var st in swd.GetArray("WeaponStates").OfType<Frostbite.Ebx.EbxObject>())
                if (st["Weapon"] is Frostbite.Ebx.EbxObject r && r["AssetGuid"] is Guid g) { key = g; byKey = true; Console.WriteLine($"blueprint key {g} -> {lib.Find(g)?.Type} {lib.Find(g)?.Name}"); break; }
        foreach (var (chooser, ctrls) in byKey ? lib.WeaponClips(key) : lib.WeaponClips(weapon))
        {
            Console.WriteLine($"{chooser}:");
            foreach (var c in ctrls.Distinct().Take(8))
            {
                var anim = lib.Find(c["Anim"]);
                var clip = lib.Decode(c);
                if (clip is null) { Console.WriteLine($"   {c.Name}: {anim?.Type} not decoded"); continue; }
                float jump = 0; string worst = "";
                foreach (var ch in clip.Channels.Where(x => x.Rotations is { Length: > 1 }))
                    for (int k = 1; k < ch.Rotations.Length; k++)
                    {
                        var a = ch.Rotations[k - 1]; var b = ch.Rotations[k];
                        float dot = MathF.Abs(a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w);
                        float ang = 2 * MathF.Acos(MathF.Min(1, dot)) * 57.3f;
                        if (ang > jump) { jump = ang; worst = ch.Name; }
                    }
                var named = clip.Channels.Count(x => !x.Name.StartsWith("dof_"));
                var slide = clip.Channels.FirstOrDefault(x => x.Name == "Wep_Root" && x.Positions is not null);
                Console.WriteLine($"   {c.Name}: {anim?.Type} keys {clip.KeyTimes.Length} frames {clip.FrameCount} channels {clip.Channels.Count} named {named} additive {clip.Additive}; biggest key-to-key turn {jump:F1} deg ({worst})" +
                    (slide is null ? "" : $"; Wep_Root.t first {slide.Positions[0]} mid {slide.Positions[slide.Positions.Length / 2]}"));
            }
        }
    }
}
