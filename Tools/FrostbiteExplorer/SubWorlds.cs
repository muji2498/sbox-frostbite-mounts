using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>subworlds {level} - the sub worlds its folder holds: how each is referenced and by what, the settings that include it, and its objects by type.</summary>
    static void RunSubWorlds(AssetDatabase db, string level)
    {
        var folder = level[..(level.LastIndexOf('/') + 1)];
        var worlds = db.Ebx.Keys.Where(k => k.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && k.IndexOf('/', folder.Length) < 0)
            .Select(k => (Name: k, Partition: db.GetPartition(k))).Where(w => w.Partition?.Root?.Type is "SubWorldData" or "LevelData").OrderBy(w => w.Name).ToList();
        object Criterion(object v) => (EbxObject.From(v) ?? (v is EbxPointer { External: { } x } ? db.GetPartition(db.ResolveFileGuid(x.FileGuid, ""))?.Objects.FirstOrDefault(c => c.InstanceGuid == x.ClassGuid) : null))?["Name"];
        string Settings(EbxObject o) => EbxObject.From(o["InclusionSettings"]) is not { } inclusion ? "" : " for " + string.Join("; ", inclusion.GetArray("Settings").Select(EbxObject.From).Where(s => s != null)
            .Select(s => $"{Criterion(s["Criterion"])}: {string.Join(",", s.GetArray("EnabledOptions"))}"));
        foreach (var (name, partition) in worlds)
        {
            Console.WriteLine($"{name} {partition.Root.Type} win32 {partition.Root["IsWin32SubLevel"]}: {string.Join(", ", partition.Objects.GroupBy(o => o.Type).OrderByDescending(g => g.Count()).Take(12).Select(g => $"{g.Key} {g.Count()}"))}");
            foreach (var o in partition.Objects.Where(o => o.Type == "SubWorldReferenceObjectData"))
                Console.WriteLine($"   -> {o["BundleName"]} auto {o["AutoLoad"]} excluded {o["Excluded"]} win32 {o["IsWin32SubLevel"]}{Settings(o)}");
        }
    }
}
