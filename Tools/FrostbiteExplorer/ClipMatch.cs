using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>clipnames {regex} - per gun bank, the clip names matching (with additive flag and frame count).</summary>
    static void RunClipMatch(AssetDatabase db, string re)
    {
        var lib = AntLibrary.Load(db, null);
        int with = 0, total = 0;
        foreach (var key in db.Ebx.Keys.Where(k => System.Text.RegularExpressions.Regex.IsMatch(k, @"^animations/antanimations/gameplay/weapons/([^/]+)/\1_antstate_chunk$")).OrderBy(k => k))
        {
            AntBank bank; try { bank = AntLibrary.LoadBank(db, key); } catch { continue; }
            if (bank == null) continue;
            total++;
            var hits = bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset") && System.Text.RegularExpressions.Regex.IsMatch(o.Name ?? "", re, System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
            if (hits.Count > 0) with++;
            string F(AntObject o) { try { var c = lib.Decode(o); return $"{o.Name}{(o.Get("Additive", false) ? "(add)" : "")}[{c?.FrameCount}fr {c?.Channels.Count}ch]"; } catch (Exception e) { return $"{o.Name}(err {e.Message})"; } }
            Console.WriteLine($"{key.Split('/')[4],-14} {string.Join(", ", hits.Select(F))}");
        }
        Console.WriteLine($"{with}/{total} banks have a match");
    }
}
