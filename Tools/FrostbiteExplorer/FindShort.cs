using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunFindShort(AssetDatabase db, string[] ids)
    {
        var want = ids.Select(s => Convert.ToInt32(s, 16)).ToHashSet();
        var names = db.Res.Keys.Where(k => k.Contains("antstate", StringComparison.OrdinalIgnoreCase)).Concat(db.Ebx.Keys.Where(k => k.StartsWith("animations/", StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
        Console.WriteLine($"{names.Count} candidates");
        foreach (var n in names)
        {
            AntBank b = null;
            try { b = db.Res.TryGetValue(n, out var r) && !n.StartsWith("animations/") ? new AntBank(db.GetResData(r)) : AntLibrary.LoadBank(db, n); } catch { }
            if (b == null) continue;
            foreach (var o in b.Objects)
            {
                var bytes = o.Guid.ToByteArray();
                int s = BitConverter.ToInt32(bytes, 0);
                bool shortId = bytes.Skip(4).All(x => x == 0);
                if (shortId && want.Contains(s) && o.Type.EndsWith("AnimationAsset")) Console.WriteLine($"  {s:x} {n} :: {o.Type} {o.Name}");
            }
        }
    }
}
