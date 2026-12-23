using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    // The SWBF2 string table's header and the first entries, and an id's text if given.
    static void RunSwLoc(AssetDatabase db, string[] args)
    {
        var root = db.GetPartition(args[0])?.Root;
        Console.WriteLine($"type {root?.Type}");
        foreach (var f in root.Fields) Console.WriteLine($"  {f.Key} = {f.Value}");
        var bin = db.GetChunkData((Guid)root["BinaryChunk"]);
        var hist = db.GetChunkData((Guid)root["HistogramChunk"]);
        Console.WriteLine($"binary {bin.Length} histogram {hist.Length}");
        Console.WriteLine("header " + string.Join(" ", Enumerable.Range(0, 8).Select(i => BitConverter.ToUInt32(bin, i * 4).ToString("x8"))));
        Console.WriteLine("hist header " + string.Join(" ", Enumerable.Range(0, 4).Select(i => BitConverter.ToUInt32(hist, i * 4).ToString("x8"))));
    }
}
static partial class Program
{
    static void RunSwLocText(AssetDatabase db, string[] args)
    {
        var text = Localization.Load(db, args[0]);
        Console.WriteLine(text is null ? "not loaded" : "loaded");
        foreach (var h in args.Skip(1)) Console.WriteLine($"{h}: [{text?[unchecked((uint)int.Parse(h))]}]");
    }
}
static partial class Program
{
    static void RunSwLevelInfos(AssetDatabase db)
    {
        var text = Localization.Load(db, "localization/wslocalization_english");
        string Str(object o) => Frostbite.Ebx.EbxObject.From(o) is { } s && s["StringHash"] is int h ? text?[unchecked((uint)h)] : null;
        foreach (var name in db.FindByRootType("", "LevelInformationAsset"))
        {
            var r = db.GetPartition(name)?.Root; if (r is null) continue;
            string planet = null;
            if (r["Planet"] is Frostbite.Ebx.EbxPointer { External: { } ext } && db.ResolveFileGuid(ext.FileGuid) is { } pn) planet = Str(db.GetPartition(pn)?.Root?["PlanetName"]);
            Console.WriteLine($"{r["LevelId"],-48} {planet,-12} {Str(r["LevelName"]),-28} grid [{r["GridImage"]}] load [{r["LoadingScreenImage"]}] {name}");
        }
    }
}
