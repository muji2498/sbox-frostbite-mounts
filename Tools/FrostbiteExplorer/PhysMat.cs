using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

static partial class Program
{
    /// <summary>physmat {level} {blueprint...} - each blueprint's physics materials (packed decls) and their row in the level's grid.</summary>
    static void RunPhysMat(AssetDatabase db, string level, string[] blueprints)
    {
        EbxObject Deref(object v) => v switch { EbxObject o => o, EbxPointer { Internal: { } i } => i, _ => null };
        EbxObject Resolve(object v)
        {
            if (Deref(v) is { } l) return l;
            if (v is not EbxPointer { External: { } e } || db.ResolveFileGuid(e.FileGuid, "") is not { } n) return null;
            var p = db.GetPartition(n);
            return p?.Objects.FirstOrDefault(o => o.InstanceGuid == e.ClassGuid) ?? p?.Root;
        }
        var grid = Resolve(db.GetPartition(level)?.Root?["RuntimeMaterialGrid"]);
        Console.WriteLine($"grid {grid?.Type} fields {string.Join(",", grid?.Fields.Keys ?? Enumerable.Empty<string>())}");
        var pairs = grid?.GetArray("MaterialPairs").Select(Deref).ToList();
        var map = grid?.GetArray("MaterialIndexMap").Select(Convert.ToInt32).ToArray();
        Console.WriteLine($"pairs {grid?.GetArray("MaterialPairs").Count} map {map?.Length} props {grid?.GetArray("MaterialProperties").Count}; first pair {grid?.GetArray("MaterialPairs").FirstOrDefault()?.GetType().Name} {grid?.GetArray("MaterialPairs").FirstOrDefault()}");
        Console.WriteLine($"grid name {grid?["Name"]} default {grid?["DefaultMaterial"]}");
        var props = grid?.GetArray("MaterialProperties");
        foreach (var k in new[] { 0x65, 0x0C, 0x13, 0x03, 0x09, 0x5F })
            if (props is not null && k < props.Count && Resolve(props[k]) is { } pr) Console.WriteLine($"prop {k:X2} {pr.Type}: {string.Join(" ", pr.Fields.Select(f => $"{f.Key}={(f.Value is System.Collections.IList l ? "[" + string.Join(",", l.Cast<object>().Select(x => Resolve(x)?.Type ?? x?.ToString())) + "]" : f.Value)}"))}");
        var p0 = Resolve(grid?.GetArray("MaterialPairs").FirstOrDefault());
        if (p0 is not null) Console.WriteLine($"pair0 {p0.Type}: {string.Join(" ", p0.Fields.Select(f => $"{f.Key}={f.Value}"))}");
        foreach (var bp in blueprints)
        {
            var root = db.GetPartition(bp)?.Root;
            var entity = Deref(root?["Object"]);
            var phys = Deref(entity?["PhysicsData"]);
            var asset = Resolve(phys?["Asset"]);
            var name = asset?["Name"] as string;
            Console.WriteLine($"== {bp}: {entity?.Type} physics {name}");
            if (name is null || !db.Res.TryGetValue(name, out var res)) continue;
            var data = db.GetResData(res);
            uint count = BitConverter.ToUInt32(data, 0x28), at = BitConverter.ToUInt32(data, 0x2C);
            for (int i = 0; i < count && i < 64; i++)
            {
                uint packed = BitConverter.ToUInt32(data, (int)at + i * 4);
                int index = (int)(packed >> 24);
                int row = map is not null && index < map.Length ? map[index] : -1;
                var pair = pairs is not null && row >= 0 && row < pairs.Count ? Resolve(grid.GetArray("MaterialPairs")[row]) : null;
                Console.WriteLine($"   decl {packed:X8} index {index} row {row} pair {(pair is null ? "-" : string.Join(" ", pair.Fields.Select(f => $"{f.Key}={f.Value}")))}");
            }
        }
    }
}
