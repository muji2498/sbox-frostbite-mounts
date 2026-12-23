using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>emdump {effect} - an effect blueprint's emitters: the template's own fields, then its processor chain flat.</summary>
    static void RunEmDump(AssetDatabase db, string effect)
    {
        var part = db.GetPartition(effect);
        foreach (var o in part.Objects.Where(o => o.Type == "EmitterEntityData"))
        {
            if (o["Emitter"] is not EbxPointer { External: { } x }) continue;
            var name = db.ResolveFileGuid(x.FileGuid, "");
            var t = o.GetObject("Transform");
            Console.WriteLine($"==== emitter {name} at {Flat(t?.GetObject("trans"))} start delay {o["StartDelay"]}");
            if (name is null) continue;
            var em = db.GetPartition(name);
            var doc = em.Root;
            var template = Deref(doc["TemplateDataUltra"]) ?? Deref(doc["TemplateData"]) ?? Deref(doc["TemplateDataHigh"]);
            if (template is null) { Console.WriteLine("  no template " + doc.Type); continue; }
            Console.WriteLine("  " + string.Join(" ", template.Fields.Where(kv => kv.Key != "RootProcessor").Select(kv => $"{kv.Key}={Short(db, kv.Value)}")));
            for (var p = Deref(template["RootProcessor"]); p != null; p = Deref(p["NextProcessor"]))
            {
                Console.WriteLine($"  [{p.Type}] " + string.Join(" ", p.Fields.Where(kv => kv.Key is not ("NextProcessor" or "Pre")).Select(kv => $"{kv.Key}={Short(db, kv.Value)}")));
                if (Deref(p["Pre"]) is { } pre) Console.WriteLine($"      pre [{pre.Type}] " + string.Join(" ", pre.Fields.Select(kv => $"{kv.Key}={Short(db, kv.Value)}")));
            }
        }
    }
    static EbxObject Deref(object v) => v switch { EbxPointer { Internal: { } i } => i, EbxObject o => o, _ => null };
    static string Flat(EbxObject o) => o is null ? "-" : string.Join(",", o.Fields.Values.Select(v => v is float f ? f.ToString("0.###") : v?.ToString()));
    static string Short(AssetDatabase db, object v) => v switch
    {
        EbxObject o when o.Type is "Vec3" or "Vec4" or "Vec2" => "(" + Flat(o) + ")",
        EbxObject o when o.Type.StartsWith("QualityScalable") => o["Ultra"]?.ToString(),
        EbxObject o => "{" + o.Type + " " + string.Join(" ", o.Fields.Select(kv => kv.Key + "=" + Short(db, kv.Value))) + "}",
        EbxPointer { External: { } x } => "->" + (db.ResolveFileGuid(x.FileGuid, "") ?? x.FileGuid.ToString()),
        EbxPointer { Internal: { } i } => "->" + i.Type,
        EbxPointer => "null",
        List<object> l => "[" + string.Join(",", l.Take(4).Select(e => Short(db, e))) + (l.Count > 4 ? ",.." : "") + "]",
        float f => f.ToString("0.###"),
        null => "null",
        _ => v.ToString(),
    };
}
