using System;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>atlaslayouts {index.tsv} - each atlas texture's frame grid by its name against the one its asset states.</summary>
    static void RunAtlasLayouts(AssetDatabase db, string index)
    {
        int same = 0, differ = 0, unnamed = 0, missing = 0;
        foreach (var name in File.ReadLines(index).Select(l => l.Split('\t')).Where(f => f[0] == "AtlasTextureAsset").Select(f => f[2]))
        {
            var asset = db.GetPartition(name)?.Root;
            if (asset is null || !db.Res.TryGetValue(name, out var res) || AtlasTexture.Read(db.GetResData(res)) is not { } sheet) { missing++; continue; }
            var byName = sheet.Layout(name);
            int columns = asset.Get("AnimationColumnCount", 0), frames = asset.Get("AnimationFrameCount", 0);
            var stated = columns > 0 && frames > 0 ? (columns, (frames + columns - 1) / columns) : (1, 1);
            if (byName == stated && !asset.Get("LeftRightTiles", false)) { same++; continue; }
            if (byName == (1, 1)) unnamed++; else differ++;
            Console.WriteLine($"{(byName == (1, 1) ? "unnamed" : "DIFFER ")} lr={asset.Get("LeftRightTiles", false)} {name} {sheet.Width}x{sheet.Height} name {byName} asset {columns} cols {frames} frames -> {stated}");
        }
        Console.WriteLine($"same {same}, differ {differ}, no layout in name {unnamed}, unread {missing}");
    }
}
static partial class Program
{
    /// <summary>assetframe {atlas} {frame} {out.raw} - one frame as the effects cut it with the asset's grid: raw RGBA, its size printed.</summary>
    static void RunAssetFrame(AssetDatabase db, string name, int frame, string path)
    {
        var res = db.Res[name];
        var sheet = AtlasTexture.Read(db.GetResData(res));
        var asset = db.GetPartition(name).Root;
        int columns = asset.Get("AnimationColumnCount", 0), frames = asset.Get("AnimationFrameCount", 0);
        int halves = asset.Get("LeftRightTiles", false) ? 2 : 1;
        var rgba = sheet.Frame(db.GetChunkData(sheet.ChunkId), columns, (frames + columns - 1) / columns, frame, 128, out int w, out int h, halves);
        File.WriteAllBytes(path, rgba);
        Console.WriteLine($"{w} {h}");
    }
}
