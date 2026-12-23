using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>smgmembers {prefix} {mesh text} - static model group members under the prefix whose mesh has the text: partition, group, counts and every field, with list lengths and first values.</summary>
    static void RunSmgMembers(AssetDatabase db, string prefix, string text)
    {
        string Show(object v) => v switch
        {
            List<object> l => $"list[{l.Count}]" + (l.Count > 0 ? " " + string.Join(",", l.Take(6).Select(Show)) + (l.Count > 6 ? ",.." : "") : ""),
            EbxPointer { External: { } x } => db.ResolveFileGuid(x.FileGuid, "") ?? x.FileGuid.ToString(),
            EbxPointer { Internal: { } i } => i.Type,
            EbxObject { Type: "LinearTransform" } lt when lt.GetObject("trans") is { } t => $"({t["x"]:0.##},{t["y"]:0.##},{t["z"]:0.##})",
            EbxObject o => o.Type,
            null => "null",
            _ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
        };
        foreach (var key in db.Ebx.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k))
        {
            EbxPartition p; try { p = db.GetPartition(key); } catch { continue; }
            foreach (var group in p.Objects.Where(o => o.Type == "StaticModelGroupEntityData"))
            {
                var members = group.GetArray("MemberDatas").Select(PDeref).ToList();
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m?["MeshAsset"] is not EbxPointer { External: { } mx } || db.ResolveFileGuid(mx.FileGuid, "") is not { } mesh || !mesh.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
                    Console.WriteLine($"{key} group {group.InstanceGuid.ToString()[..8]} member #{i}/{members.Count}: {mesh}");
                    foreach (var (k, v) in m.Fields) Console.WriteLine($"    {k} = {Show(v)}");
                }
            }
        }
    }
}
