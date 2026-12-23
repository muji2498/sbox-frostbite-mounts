using Frostbite.Ant;
using Frostbite.Resources;
using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    static readonly string[] WiringNames = (
        "Start Stop Pause Reset Restart Enable Disable Enabled Trigger OnTrigger OnTriggered Triggered In Out In1 In2 In3 In4 Out1 Out2 Out3 Out4 " +
        "Value Bool Transform SetTrue SetFalse Toggle OnTrue OnFalse OnDestroyed OnDestroy Destroy Destroyed OnDamage OnDamaged Damage Health " +
        "OnEnter OnLeave OnExit Finished OnFinished OnStart OnStop OnEnd End Ended Started Play Spawn Unspawn OnSpawn OnUnspawn Show Hide Visible " +
        "Activate Deactivate OnActivated OnDeactivated Fire Kill OnKill Predestroy Predestruction OnPredestruction Delay Input Output Event " +
        "Client Server Init OnInit Levolution OnLevolution Run OnRun Execute Complete OnComplete Done Reached OnReached Hit OnHit Break Broken " +
        "Position Rotation Scale Speed Time Duration Progress Amount Count Reverse Forward Backward Loop Rewind Set Get Clear Open Close Opened Closed " +
        "BlueprintTransform Realm Collision CollisionEnabled Physics Sound Effect Damaged Intact Ruin State Stage Stage1 Stage2 Stage3 Stage4 " +
        "OnHealthChanged OnHealthZero Zero Full Empty Out_A Out_B A B C D X Y Z W Then Else").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    static int WHash(string s) { uint h = 5381; foreach (var c in s) h = (h * 33) ^ c; return unchecked((int)h); }

    /// <summary>wiring {blueprint} - a blueprint's entities (numbered, with their settings) and its event, property and link connections.</summary>
    static void RunWiring(AssetDatabase db, string name)
    {
        var p = db.GetPartition(name);
        var names = new Dictionary<int, string>();
        foreach (var n in WiringNames) names.TryAdd(WHash(n), n);
        foreach (var o in p.Objects) foreach (var v in o.Fields.Values) if (v is string s && s.Length < 40) names.TryAdd(WHash(s), s);
        string N(int id) => names.TryGetValue(id, out var s) ? s : id.ToString();
        int Id(EbxObject c, string f) => c.GetObject(f)?["Id"] is int i ? i : c[f] is int j ? j : 0;

        var index = new Dictionary<EbxObject, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < p.Objects.Count; i++) index[p.Objects[i]] = i;
        EbxObject D(object v) => v switch { EbxObject o => o, EbxPointer { Internal: { } x } => x, _ => null };
        string Ext(object v) => v is EbxPointer { External: { } x } ? (db.ResolveFileGuid(x.FileGuid, "") ?? x.FileGuid.ToString()) : null;
        string Short(EbxObject o) => o.Type.Replace("EntityData", "").Replace("ObjectData", "Obj");
        string Hint(EbxObject o) => o["Blueprint"] is EbxPointer bp && Ext(bp) is { } b ? "(" + b.Split('/').Last() + ")" : o["Sound"] is EbxPointer sp && Ext(sp) is { } sn ? "(" + sn.Split('/').Last() + ")" : "";
        var extCache = new Dictionary<Guid, EbxPartition>();
        string ExtObj(EbxPointer ptr)
        {
            var x = ptr.External.Value;
            var name = db.ResolveFileGuid(x.FileGuid, "") ?? x.FileGuid.ToString();
            if (!extCache.TryGetValue(x.FileGuid, out var part)) { try { part = db.GetPartition(name); } catch { } extCache[x.FileGuid] = part; }
            int k = part?.Objects.FindIndex(o => o.InstanceGuid == x.ClassGuid) ?? -1;
            return k >= 0 ? $"{name.Split('/').Last()}:{Short(part.Objects[k])}#{k}{Hint(part.Objects[k])}" : $"ext:{name}";
        }
        string L(object v) => D(v) is { } o && index.TryGetValue(o, out var i) ? $"{Short(o)}#{i}{Hint(o)}" : v is EbxPointer { External: not null } ep ? ExtObj(ep) : "?";

        Console.WriteLine($"== {name}: {p.Objects.Count} objects");
        var root = p.Root;
        var used = new HashSet<EbxObject>(ReferenceEqualityComparer.Instance);
        foreach (var arr in new[] { "EventConnections", "PropertyConnections", "LinkConnections" })
            foreach (var c in root.GetArray(arr).Select(D).Where(c => c != null)) { if (D(c["Source"]) is { } s) used.Add(s); if (D(c["Target"]) is { } t) used.Add(t); }
        foreach (var o in root.GetArray("Objects").Select(D).Where(o => o != null)) used.Add(o);
        foreach (var o in used.OrderBy(o => index.TryGetValue(o, out var i) ? i : -1))
        {
            var bits = new List<string>();
            foreach (var (k, v) in o.Fields)
            {
                if (k is "Flags" or "IsEventConnectionTarget" or "IsPropertyConnectionTarget" or "IndexInBlueprint") continue;
                if (v is EbxPointer { External: not null } ptr) bits.Add($"{k}={Ext(ptr)}");
                else if (v is string or bool or float or int or uint or long or short or byte) { var str = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture); if (str is not ("0" or "False" or "")) bits.Add($"{k}={str}"); }
                else if (v is EbxObject { Type: "Vec3" } vec) bits.Add($"{k}=({vec["x"]:0.##},{vec["y"]:0.##},{vec["z"]:0.##})");
                else if (v is EbxObject { Type: "LinearTransform" } lt && lt.GetObject("trans") is { } tr) bits.Add($"{k}.trans=({tr["x"]:0.##},{tr["y"]:0.##},{tr["z"]:0.##})");
                else if (v is List<object> list && list.Count > 0 && k is "Events") bits.Add($"Events=[{string.Join(",", list.Select(D).Where(e => e != null).Select(e => $"{N(Id(e, "Event"))}@{e["Time"]}"))}]");
            }
            Console.WriteLine($"  {L(o)}: {string.Join(" ", bits)}");
        }
        Console.WriteLine("-- events");
        foreach (var c in root.GetArray("EventConnections").Select(D).Where(c => c != null))
            Console.WriteLine($"  {L(c["Source"])}.{N(Id(c, "SourceEvent"))} -> {L(c["Target"])}.{N(Id(c, "TargetEvent"))}");
        Console.WriteLine("-- properties");
        foreach (var c in root.GetArray("PropertyConnections").Select(D).Where(c => c != null))
            Console.WriteLine($"  {L(c["Source"])}.{N(c["SourceFieldId"] is int a ? a : 0)} -> {L(c["Target"])}.{N(c["TargetFieldId"] is int b ? b : 0)}");
        Console.WriteLine("-- links");
        foreach (var c in root.GetArray("LinkConnections").Select(D).Where(c => c != null))
            Console.WriteLine($"  {L(c["Source"])}.{N(c["SourceFieldId"] is int a ? a : 0)} -> {L(c["Target"])}.{N(c["TargetFieldId"] is int b ? b : 0)}");
    }
}
static partial class Program
{
    /// <summary>groupmember {partition} {object index} {member} - one static model group member's fields.</summary>
    static void RunGroupMember(AssetDatabase db, string name, int obj, int member)
    {
        var g = db.GetPartition(name).Objects[obj];
        var members = g.GetArray("MemberDatas");
        Console.WriteLine($"{g.Type}: {members.Count} members");
        void Dump(object v, string indent, int depth)
        {
            if (depth > 6) return;
            var o = v switch { EbxObject x => x, EbxPointer { Internal: { } i } => i, _ => null };
            if (o == null) { Console.WriteLine($"{indent}{v}"); return; }
            Console.WriteLine($"{indent}[{o.Type}]");
            foreach (var (k, f) in o.Fields)
            {
                if (f is List<object> l) { Console.WriteLine($"{indent}  {k}: {l.Count} items"); foreach (var e in l.Take(4)) Dump(e, indent + "    ", depth + 1); }
                else if (f is EbxObject or EbxPointer { Internal: not null }) { Console.WriteLine($"{indent}  {k}:"); Dump(f, indent + "    ", depth + 1); }
                else Console.WriteLine($"{indent}  {k} = {(f is EbxPointer { External: { } x } ? db.ResolveFileGuid(x.FileGuid, "") : f)}");
            }
        }
        Dump(members[member], "", 0);
    }
}
static partial class Program
{
    /// <summary>groupids {partition} {object index} - each member's health manager id, instance count and mesh.</summary>
    static void RunGroupIds(AssetDatabase db, string name, int obj)
    {
        var g = db.GetPartition(name).Objects[obj];
        int i = 0;
        foreach (var m in g.GetArray("MemberDatas").Select(v => v switch { EbxObject x => x, EbxPointer { Internal: { } y } => y, _ => null }))
        {
            string mesh = m?["MeshAsset"] is EbxPointer { External: { } x } ? db.ResolveFileGuid(x.FileGuid, "") : "?";
            Console.WriteLine($"{i++,4} hsm {m?["HealthStateEntityManagerId"],5} n {m?["InstanceCount"],4} parts {m?["PartComponentCount"]} {mesh}");
        }
    }
}
static partial class Program
{
    /// <summary>antres {rid hex} - the ANT bank a resource id names: its objects by index.</summary>
    static void RunAntRes(AssetDatabase db, string ridHex)
    {
        ulong rid = Convert.ToUInt64(ridHex.Replace("0x", ""), 16);
        var res = db.Res.Values.FirstOrDefault(r => r.ResRid == rid);
        if (res == null) { Console.WriteLine("no res with that rid"); return; }
        var bank = new Frostbite.Ant.AntBank(db.GetResData(res));
        Console.WriteLine($"{res.Name}: {bank.Objects.Count} objects, packaging {bank.Packaging}");
        for (int i = 0; i < bank.Objects.Count; i++)
        {
            var o = bank.Objects[i];
            Console.WriteLine($"{i,3} {o.Type} {o.Name} {o.Guid}");
        }
    }
}
static partial class Program
{
    /// <summary>setclip {animationset} - decode the clip an AntAnimationSetAsset plays: its channels and frames.</summary>
    static void RunAntClip(AssetDatabase db, string setName)
    {
        var set = db.GetPartition(setName).Root;
        ulong rid = Convert.ToUInt64(set["AssetBankResource"]);
        var res = db.Res.Values.First(r => r.ResRid == rid);
        var bank = new Frostbite.Ant.AntBank(db.GetResData(res));
        var lib = new Frostbite.Ant.AntLibrary(bank);
        var controller = bank.Objects.First(o => o.Type == "ClipControllerData");
        var animId = controller["Anim"] is Guid g ? g : Guid.Empty;
        var anim = bank.ByGuid.GetValueOrDefault(animId) ?? bank.Objects.FirstOrDefault(o => o.Type.EndsWith("AnimationAsset"));
        Console.WriteLine($"controller {controller.Name} anim {animId} -> {anim?.Type} {anim?.Name}; fps {controller["FPS"]} fields: {string.Join(", ", controller.Fields.Keys)}");
        if (anim == null) return;
        Console.WriteLine($"anim fields: {string.Join(", ", anim.Fields.Select(kv => $"{kv.Key}={(kv.Value is Array a ? $"[{a.Length}]" : kv.Value)}"))}");
        var chans = lib.Channels(anim, controller);
        Console.WriteLine($"mapped channels {chans?.Count}: {string.Join(" ", (chans ?? new()).GroupBy(c => c.Kind).Select(g => $"{g.Key} {g.Count()}"))}; last {chans?.LastOrDefault().Name}");
        var clip = lib.Decode(anim, controller);
        if (clip == null) { Console.WriteLine("decode failed (no channels)"); return; }
        Console.WriteLine($"clip: {clip.FrameCount} frames @ {clip.Fps}, {clip.Channels.Count} channels: {string.Join(" ", clip.Channels.Take(200).Select(c => c.Name))}");
        var skName = setName.Replace("_animationset", "_skeleton");
        if (db.Res.Count > 0 && db.GetEbxData(skName) is { } skd)
        {
            var rig = new AntRig(Skeleton.FromEbx("s", new EbxReader(skd).ReadPartition().Root));
            foreach (var f in Enumerable.Range(0, 12).Select(k => k * (clip.FrameCount - 1) / 11f))
            {
                var pose = rig.Sample(clip, f);
                Console.WriteLine($"  frame {f}: " + string.Join(" ", Enumerable.Range(0, pose.Length).Where(i => i % 4 == 0 || i == pose.Length - 1).Select(i => $"{rig.Skeleton.BoneNames[i].Split('_').Last()}{pose[i].Position:0}")));
            }
        }
        foreach (var c in clip.Channels.Where(c => c.Positions?.Length > 0).Take(0))
            Console.WriteLine($"    {c.Name}: first {c.Positions[0]} last {c.Positions[^1]}");
    }
}
static partial class Program
{
    /// <summary>logic {level} - the level logic the reader finds: nodes, edges, timelines, switches, breakables.</summary>
    static void RunLogic(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        Console.WriteLine($"{lr.Logic.Count} nodes, {lr.LogicEdges.Count} edges, {lr.Timelines.Count} timelines, {lr.Switches.Count} switches, {lr.Breakables.Count} breakables");
        foreach (var v in lr.ShaderValues) Console.WriteLine($"shader value {v.Handle} on timeline {v.Timeline} track {v.Track} rest {v.Rest} ({lr.Timelines[v.Timeline].Vectors[v.Track].Times.Length} keys)");
        foreach (var m in lr.Meshes.Where(m => m.ShaderValues is not null)) Console.WriteLine($"  mesh {m.Mesh} at {m.Transform.Translation} values [{string.Join(",", m.ShaderValues)}]");
        foreach (var f in lr.Fades)
        {
            Console.WriteLine($"fade {f.Environment}: sun {f.Look.SunColor} fog {f.Look.FogStart}-{f.Look.FogEnd} {f.Look.FogColor} sky {f.Look.PanoramicTexture} grade {f.Look.ColorGradingTexture}");
            foreach (var (tl, tr) in f.Sources)
            {
                var track = lr.Timelines[tl].Floats[tr];
                var commands = lr.LogicEdges.Where(e => lr.Logic[e.From].Kind == Frostbite.Levels.LevelLogicKind.Command && lr.Logic[e.To] is { Kind: Frostbite.Levels.LevelLogicKind.Timeline } n && n.Index == tl)
                    .Select(e => $"{lr.Logic[e.From].Asset}->{e.Input}");
                Console.WriteLine($"  timeline {tl} track {tr} [{string.Join(",", track.Times)}] -> [{string.Join(",", track.Values)}] commands {string.Join(" ", commands)}");
            }
        }
        // what the compare bools that go off as the level starts reach (their OnFalse, all bools starting false), a few steps on
        {
            var byFrom = lr.LogicEdges.ToLookup(e => e.From);
            var reachedAtStart = new Dictionary<Frostbite.Levels.LevelLogicKind, int>();
            for (int i = 0; i < lr.Logic.Count; i++)
            {
                if (lr.Logic[i] is not { Kind: Frostbite.Levels.LevelLogicKind.CompareBool } cb || ((int)cb.B & 1) == 0) continue;
                bool value = cb.Index >= 0 ? lr.Logic[cb.Index].A != 0 : cb.A != 0;
                var seen = new HashSet<int>();
                var q = new Queue<(int, int, int?)>(); q.Enqueue((i, 0, value ? -1433512622 : -81881639));
                while (q.Count > 0)
                {
                    var (n, d, ev) = q.Dequeue();
                    foreach (var e in byFrom[n].Where(e => ev == null || e.Event == ev))
                    {
                        if (!seen.Add(e.To)) continue;
                        var k = lr.Logic[e.To].Kind;
                        reachedAtStart[k] = reachedAtStart.GetValueOrDefault(k) + 1;
                        if (k is Frostbite.Levels.LevelLogicKind.Pass or Frostbite.Levels.LevelLogicKind.Delay or Frostbite.Levels.LevelLogicKind.AndGate && d < 6) q.Enqueue((e.To, d + 1, null));
                        if (k == Frostbite.Levels.LevelLogicKind.Timeline) Console.WriteLine($"  start compare {i} starts timeline {lr.Logic[e.To].Index} {lr.Timelines[lr.Logic[e.To].Index].Name} (input {e.Input})");
                    }
                }
            }
            Console.WriteLine($"at start: {string.Join(", ", reachedAtStart.Select(kv => $"{kv.Key} {kv.Value}"))}");
            // each spawned reference: whether a compare spawns it as the level starts, and what else spawns or unspawns it
            for (int i = 0; i < lr.Logic.Count; i++)
            {
                if (lr.Logic[i].Kind != Frostbite.Levels.LevelLogicKind.Spawn) continue;
                var ins = lr.LogicEdges.Where(e => e.To == i).ToList();
                bool atStart = ins.Any(e => lr.Logic[e.From] is { Kind: Frostbite.Levels.LevelLogicKind.CompareBool } c && ((int)c.B & 1) != 0
                    && e.Event == ((c.Index >= 0 ? lr.Logic[c.Index].A != 0 : c.A != 0) ? -1433512622 : -81881639) && e.Input == -763641474);
                var meshes = lr.Meshes.Where(m => m.Enabled == lr.Logic[i].Index).Select(m => m.Mesh.Split('/').Last()).Distinct().Take(2);
                Console.WriteLine($"  spawn node {i} sw {lr.Logic[i].Index} at start {lr.Switches[lr.Logic[i].Index].Track == 1} (start compare {atStart}) [{string.Join(",", meshes)}] from {string.Join(" ", ins.Select(e => $"{e.From}:{lr.Logic[e.From].Kind}.{e.Event}->{e.Input}"))}");
            }
        }
        Console.WriteLine($"meshes: {lr.Meshes.Count(m => m.Enabled >= 0)} enabled-switched, {lr.Meshes.Count(m => m.Visible >= 0)} visible-switched, {lr.Meshes.Count(m => m.Breakable >= 0)} breakable");
        var reached = lr.LogicEdges.Select(e => e.To).Concat(lr.LogicEdges.Select(e => e.From)).ToHashSet();
        for (int i = 0; i < lr.Logic.Count; i++)
        {
            if (!reached.Contains(i)) continue;
            var n = lr.Logic[i];
            var t = n.Kind == Frostbite.Levels.LevelLogicKind.Timeline ? lr.Timelines[n.Index] : null;
            Console.WriteLine($"  {i} {n.Kind} {n.A} {n.B} idx {n.Index} {n.Asset?.Split('/').Last()} {(t != null ? $"len {t.Length} first {t.FirstFrame} auto {t.AutoStart} sw {t.Switch} events {t.Events.Count} bools {t.Bools.Count}" : "")}");
            foreach (var e in lr.LogicEdges.Where(e => e.From == i).Take(40)) Console.WriteLine($"      .{e.Event} -> {e.To}({lr.Logic[e.To].Kind}).{e.Input}");
        }
        foreach (var g in lr.Meshes.Where(m => m.Enabled >= 0 || m.Visible >= 0).GroupBy(m => (m.Enabled, m.Visible)))
        {
            string S(int s) => s < 0 ? "-" : lr.Switches[s].ByLogic ? $"spawn{s}" : $"{lr.Switches[s].Timeline}:{lr.Switches[s].Track}={lr.Timelines[lr.Switches[s].Timeline].Bools[lr.Switches[s].Track].At(0)}";
            Console.WriteLine($"  switch E {S(g.Key.Enabled)} V {S(g.Key.Visible)}: {g.Count()} meshes e.g. {string.Join(", ", g.Select(m => m.Mesh.Split('/').Last()).Distinct().Take(3))}");
            string K(int s) => s < 0 || lr.Switches[s].ByLogic ? "" : string.Join(" ", lr.Timelines[lr.Switches[s].Timeline].Bools[lr.Switches[s].Track] is var b ? b.Times.Select((t, k) => $"{t}:{b.Values[k]}") : null);
            Console.WriteLine($"      E keys [{K(g.Key.Enabled)}] V keys [{K(g.Key.Visible)}] at {string.Join(" ", g.Select(m => m.Transform.Translation).Take(3))}");
        }
        foreach (var (mv, mi) in lr.Movers.Select((m, i) => (m, i)).Where(x => x.m.Name != null || x.m.Clips.Any(c => c.Timeline >= 0)))
        {
            Console.WriteLine($"  mover {mi} {mv.Name} parent {mv.Parent.Translation} start {mv.Start.Translation} meshes {lr.Meshes.Count(m => m.Mover == mi)} E {string.Join(",", lr.Meshes.Where(m => m.Mover == mi).Select(m => m.Enabled).Distinct())}");
            foreach (var c in mv.Clips) Console.WriteLine($"    clip len {c.Length} loop {c.Looping} auto {c.AutoStart} timeline {c.Timeline} ({(c.Timeline >= 0 ? lr.Timelines[c.Timeline].Name : "")}) end {c.Pose(c.Length).Translation}");
        }
        foreach (var m in lr.Meshes.Where(m => m.Animation >= 0 && m.Enabled < 0))
            foreach (var o in lr.Meshes.Where(o => o.Enabled >= 0 && (o.Transform.Translation - m.Transform.Translation).Length < 40).OrderBy(o => (o.Transform.Translation - m.Transform.Translation).Length).Take(3))
                Console.WriteLine($"  near {m.Mesh.Split('/').Last()} {m.Transform.Translation}: {o.Mesh.Split('/').Last()} E {o.Enabled} at {o.Transform.Translation} d {(o.Transform.Translation - m.Transform.Translation).Length:0.0}");
        Console.WriteLine($"{lr.Drivers.Count} drivers, {lr.Animations.Count} animations");
        foreach (var m in lr.Meshes.Where(m => m.Animation >= 0))
        {
            var an = lr.Animations[m.Animation];
            var d = an.Driver >= 0 ? lr.Drivers[an.Driver] : default;
            var track = an.Driver >= 0 && d.Track >= 0 ? lr.Timelines[d.Timeline].Floats[d.Track] : null;
            Console.WriteLine($"  anim {m.Mesh.Split('/').Last()} E {m.Enabled} driver {an.Driver} loop {an.Looping} {(an.Driver >= 0 && d.Track < 0 ? $"timeline {d.Timeline} time" : "")}{(track != null ? $"timeline {d.Timeline} track {track.Id} [{string.Join(",", track.Times)}] -> [{string.Join(",", track.Values)}] at6 {track.At(6)}" : "")}");
        }
    }
}
