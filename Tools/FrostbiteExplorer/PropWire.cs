using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

static partial class Program
{
    /// <summary>propwire {partition} {filter} - its connections with each end's object (type and short guid, file for another's) and fields.</summary>
    static void RunPropWire(AssetDatabase db, string name, string filter)
    {
        var partition = db.GetPartition(name);
        var root = partition.Root;
        var cache = new Dictionary<Guid, EbxPartition>();
        string Describe(object v)
        {
            if (v is EbxPointer { Internal: { } i }) return $"{i.Type}#{(i.InstanceGuid == Guid.Empty ? partition.Objects.IndexOf(i).ToString() : i.InstanceGuid.ToString()[..8])}{Extra(i)}";
            if (v is not EbxPointer { External: { } e }) return v?.ToString() ?? "null";
            var file = db.ResolveFileGuid(e.FileGuid, "") ?? "?";
            if (!cache.TryGetValue(e.FileGuid, out var p)) cache[e.FileGuid] = p = file == "?" ? null : db.GetPartition(file);
            var o = p?.Objects.FirstOrDefault(x => x.InstanceGuid == e.ClassGuid);
            return $"{file.Split('/').Last()}:{o?.Type ?? "?"}#{e.ClassGuid.ToString()[..8]}{(o is null ? "" : Extra(o))}";
        }
        string Extra(EbxObject o) =>
            o["Blueprint"] is EbxPointer { External: { } b } ? $"[{(db.ResolveFileGuid(b.FileGuid, "") ?? "?").Split('/').Last()}]" : o.Type switch
            {
                "FloatHubEntityData" => $"(sel {o["InputSelect"]})",
                "ConsoleCommandTriggerEntityData" => $"({o["CommandName"]})",
                "DelayEntityData" => $"({o["Delay"]})",
                "CompareIntEntityData" => $"(B {o["B"]})",
                _ => "",
            };
        foreach (var kind in new[] { "LinkConnections", "PropertyConnections", "EventConnections" })
            foreach (var c in root.GetArray(kind).OfType<EbxObject>())
            {
                var s = Describe(c["Source"]); var t = Describe(c["Target"]);
                if (!(s.Contains(filter) || t.Contains(filter))) continue;
                string f = kind[0] switch
                {
                    'P' => $"{c["SourceFieldId"]} -> {c["TargetFieldId"]}",
                    'E' => $"{(c.GetObject("SourceEvent")?["Id"])} -> {(c.GetObject("TargetEvent")?["Id"])}",
                    _ => $"{c["SourceFieldId"]} -> {c["TargetFieldId"]}",
                };
                Console.WriteLine($"{kind[..4]} {s} -> {t}  {f}");
            }
        foreach (var o in root.Fields.Where(f => f.Value is EbxPointer)) { }
    }
}
