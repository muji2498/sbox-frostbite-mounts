using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>objlist {partition} - its objects (type, blueprint, a shape's points), then every object's connections.</summary>
    static void RunObjList(AssetDatabase db, string name)
    {
        var p = db.GetPartition(name);
        var index = p.Objects.Select((o, i) => (o, i)).ToDictionary(x => x.o, x => x.i);
        string Ref(object v) => v switch
        {
            EbxPointer { Internal: { } i } => index.TryGetValue(i, out var n) ? $"#{n} {i.Type}" : i.Type,
            EbxPointer { External: { } e } => Ext(e.FileGuid, e.ClassGuid),
            EbxObject o => index.TryGetValue(o, out var n) ? $"#{n} {o.Type}" : o.Type,
            _ => v?.ToString() ?? "null",
        };
        string Ext(Guid file, Guid instance)
        {
            var n = db.ResolveFileGuid(file, "") ?? file.ToString();
            var other = db.Ebx.ContainsKey(n) ? db.GetPartition(n) : null;
            int at = other?.Objects.FindIndex(x => x.InstanceGuid == instance) ?? -1;
            return at >= 0 ? $"ext {n} #{at} {other.Objects[at].Type}" : $"ext {n}";
        }
        foreach (var (o, i) in p.Objects.Select((o, i) => (o, i)))
        {
            var extra = "";
            if (o["Blueprint"] is { } b) extra += $" blueprint {Ref(b)}";
            if (o.Type == "VolumeVectorShapeData")
            {
                var pts = o.GetArray("Points").Select(EbxObject.From).Where(x => x != null).ToList();
                if (pts.Count > 0)
                {
                    float F(EbxObject v, string f) => Convert.ToSingle(v[f] ?? 0f);
                    extra += $" points {pts.Count} x {pts.Min(v => F(v, "x")):0}..{pts.Max(v => F(v, "x")):0} z {pts.Min(v => F(v, "z")):0}..{pts.Max(v => F(v, "z")):0}";
                }
                extra += $" allowRoll {o["AllowRoll"]} isClosed {o["IsClosed"]} height {o["Height"]} tension {o["Tension"]}";
                if (o.GetObject("Transform") is { } t && t.GetObject("trans") is { } tr) extra += $" at {tr["x"]},{tr["y"]},{tr["z"]}";
            }
            foreach (var f in new[] { "Name", "NameId", "Enabled" }) if (o[f] is { } v && v is not EbxObject) extra += $" {f}={v}";
            Console.WriteLine($"#{i} {o.Type}{extra}");
        }
        foreach (var o in p.Objects)
            foreach (var kind in new[] { "PropertyConnections", "LinkConnections", "EventConnections" })
                foreach (var c in o.GetArray(kind).Select(EbxObject.From).Where(c => c != null))
                    Console.WriteLine($"{kind[..4]} {Ref(c["Source"])} .{c["SourceFieldId"] ?? c["SourceEvent"]} -> {Ref(c["Target"])} .{c["TargetFieldId"] ?? c["TargetEvent"]}");
    }
}
