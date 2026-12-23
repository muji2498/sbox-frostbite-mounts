using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
static partial class Program
{
    // scan every AntStateAsset: per bank, count object types, and report which bank holds a guid
    static void RunAntScan(AssetDatabase db, string findGuid)
    {
        Guid.TryParse(findGuid ?? "", out var target);
        Console.WriteLine($"candidates {db.Ebx.Keys.Count(k => k.StartsWith("animations/", StringComparison.OrdinalIgnoreCase))} first {db.Ebx.Keys.FirstOrDefault(k => k.Contains("antstate"))}");
        foreach (var name in db.Ebx.Keys.Where(k => k.Contains("antstate", StringComparison.OrdinalIgnoreCase)).OrderBy(k => k))
        {
            EbxObject root;
            try { root = new EbxReader(db.GetEbxData(name)).ReadPartition().Root; } catch (Exception e) { Console.WriteLine($"{name}: ebx {e.Message}"); continue; }
            if (root?.Type != "AntStateAsset") continue;
            var data = root["StreamingGuid"] is Guid g && g != Guid.Empty ? db.GetChunkData(g) : db.Res.TryGetValue(name, out var res) ? db.GetResData(res) : null;
            if (data == null) { Console.WriteLine($"{name}: no chunk"); continue; }
            AntBank bank;
            try { bank = new AntBank(data); } catch (Exception e) { Console.WriteLine($"{name}: {e.Message}"); continue; }
            var types = bank.Objects.GroupBy(o => o.Type).Select(gr => $"{gr.Key}x{gr.Count()}");
            bool has = target != Guid.Empty && bank.ByGuid.ContainsKey(target);
            if (target == Guid.Empty || has || !name.Contains("/gameplay/"))
                Console.WriteLine($"{(has ? "*** " : "")}{name} ({data.Length / 1024}k): {string.Join(", ", types)}");
        }
    }
}



