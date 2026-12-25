using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
using Frostbite.Levels;
static partial class Program
{
    static readonly Dictionary<int, string> SwitchFields = new[] { "Enabled", "Visible", "Spawn", "Unspawn", "Enable", "Disable", "In", "Out", "Bool", "Value", "SetTrue", "SetFalse", "Start", "Stop", "OnTrue", "OnFalse",
        "OnTrigger", "Trigger", "A", "B", "Open", "Close", "Reset", "In1", "In2", "In3", "In4", "In5", "In6", "Out1", "Out2", "Out3", "Out4", "Out5", "OnStarted", "OnFinished", "Selected", "Active", "IsActive", "ServerIsActive",
        "Level", "LevelStarted", "OnLevelStarted", "OnSpawned", "Set", "Toggle", "Count", "OnChanged", "OnEnabled", "OnDisabled", "Intact", "Damaged", "Load", "Unload", "Init", "OnInit", "OnLoaded", "LoadState" }
        .GroupBy(LevelReader.IdOf).ToDictionary(g => g.Key, g => g.First());

    /// <summary>switchedparts {world} [depth] - what a sub world and its layers switch on and off or spawn, with what drives each, followed back.</summary>
    static void RunSwitchedParts(AssetDatabase db, string name, int depth)
    {
        string Field(object v) => v is null ? "?" : SwitchFields.GetValueOrDefault(Convert.ToInt32(v), Convert.ToInt32(v).ToString());
        int Event(EbxObject c, string side) => EbxObject.From(c[side]) is { } e && e["Id"] is { } id ? Convert.ToInt32(id) : 0;
        var worlds = new List<(string Name, EbxPartition Partition)>();
        // Each partition once: its objects are told apart by identity.
        var read = new Dictionary<string, EbxPartition>();
        EbxPartition Partition(string file) => file is null ? null : read.TryGetValue(file, out var p) ? p : read[file] = db.GetPartition(file);
        void Add(string world)
        {
            if (world is null || worlds.Any(w => w.Name == world) || Partition(world) is not { } partition) return;
            worlds.Add((world, partition));
            foreach (var o in partition.Objects.Where(o => o.Type == "WorldPartReferenceObjectData"))
                if (o["Blueprint"] is EbxPointer { External: { } x }) Add(db.ResolveFileGuid(x.FileGuid, ""));
        }
        Add(name);
        (EbxObject Object, string World) Find(object end, string world)
        {
            if (end is EbxPointer { External: { } x })
            {
                var file = db.ResolveFileGuid(x.FileGuid, "");
                return (Partition(file)?.Objects.FirstOrDefault(o => o.InstanceGuid == x.ClassGuid), file);
            }
            return (EbxObject.From(end), world);
        }
        string Named(EbxObject o)
        {
            if (o is null) return "null";
            var own = o["Blueprint"] is EbxPointer { External: { } x } ? db.ResolveFileGuid(x.FileGuid, "") : null;
            var extra = string.Join(" ", new[] { "DefaultValue", "AwardCode", "Setting", "Name", "InstanceName" }.Where(f => o[f] is not null).Select(f => $"{f}={o[f]}"));
            return $"{o.Type}{(own is null ? "" : $" <{own}>")} {extra}".Trim();
        }
        var links = new List<(EbxObject From, int Out, EbxObject To, int In, bool Event)>();
        foreach (var (world, partition) in worlds)
            foreach (var (list, isEvent) in new[] { ("PropertyConnections", false), ("EventConnections", true) })
                foreach (var c in partition.Root.GetArray(list).Select(EbxObject.From).Where(c => c is not null))
                    links.Add((Find(c["Source"], world).Object, isEvent ? Event(c, "SourceEvent") : Convert.ToInt32(c["SourceFieldId"]), Find(c["Target"], world).Object, isEvent ? Event(c, "TargetEvent") : Convert.ToInt32(c["TargetFieldId"]), isEvent));
        var into = links.Where(l => l.To is not null).ToLookup(l => l.To, (IEqualityComparer<EbxObject>)ReferenceEqualityComparer.Instance);
        void Back(EbxObject o, int left, string indent, HashSet<EbxObject> seen)
        {
            if (o is null || left == 0 || !seen.Add(o)) return;
            foreach (var l in into[o].Take(8))
            {
                Console.WriteLine($"{indent}{(l.Event ? "on" : "=")} {Field(l.In)} <- {Named(l.From)}.{Field(l.Out)}");
                Back(l.From, left - 1, indent + "  ", seen);
            }
        }
        foreach (var (world, partition) in worlds)
        {
            var refs = partition.Objects.Where(o => o.Type.EndsWith("ReferenceObjectData")).ToList();
            var fed = refs.Where(o => into[o].Any()).ToList();
            Console.WriteLine($"## {world}: {string.Join(", ", refs.GroupBy(o => o.Type).Select(g => $"{g.Key} {g.Count()} ({g.Count(o => into[o].Any())} fed)"))} enabled {partition.Root["Enabled"]}; worlds' own feeds {into[partition.Root].Count()}");
            if (partition.Root is { } root && into[root].Any()) { Console.WriteLine("  WORLD"); Back(root, depth, "    ", new(ReferenceEqualityComparer.Instance)); }
            foreach (var o in fed)
            {
                Console.WriteLine($"  {Named(o)}");
                Back(o, depth, "    ", new(ReferenceEqualityComparer.Instance));
            }
        }
    }
}
