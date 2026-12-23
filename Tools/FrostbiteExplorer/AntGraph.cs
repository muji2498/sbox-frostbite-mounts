using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static Dictionary<Guid, List<AntObject>> _antRefs;

    static string Describe(AntLibrary lib, object v)
    {
        switch (v)
        {
            case Guid g when g == Guid.Empty: return "null";
            case Guid g:
                var o = lib.Set.ByGuid.GetValueOrDefault(g);
                return o != null ? $"<{o.Type} {o.Name} {Short(g)}>" : $"<? {Short(g)}>";
            case object[] arr: return "[" + string.Join(", ", arr.Take(40).Select(x => Describe(lib, x))) + (arr.Length > 40 ? $" ...{arr.Length}" : "") + "]";
            case AntObject ao: return "{" + string.Join(" ", ao.Fields.Where(kv => !kv.Key.StartsWith("__")).Select(kv => $"{kv.Key}={Describe(lib, kv.Value)}")) + "}";
            case byte[] b: return $"bytes[{b.Length}] {string.Join(" ", b.Take(24))}";
            case null: return "null";
            default: return v.ToString();
        }
    }

    static string Short(Guid g)
    {
        var b = g.ToByteArray();
        return b.Skip(4).All(x => x == 0) ? $"#{BitConverter.ToInt32(b, 0):x}" : g.ToString();
    }

    static IEnumerable<Guid> RefsOf(object v)
    {
        switch (v)
        {
            case Guid g when g != Guid.Empty: yield return g; break;
            case object[] arr: foreach (var x in arr) foreach (var r in RefsOf(x)) yield return r; break;
            case AntObject ao: foreach (var kv in ao.Fields) if (kv.Key != "__guid") foreach (var r in RefsOf(kv.Value)) yield return r; break;
        }
    }

    static void BuildRefs(AntLibrary lib)
    {
        if (_antRefs != null) return;
        _antRefs = new();
        foreach (var o in lib.Set.Objects)
        {
            var refs = RefsOf(o).ToList();
            // a sequence actor plays what its embedded tracks name
            if (o.Type == "SequenceActorData")
                foreach (var t in lib.Set.Embedded(o, "Tracks"))
                    foreach (var a in lib.Set.Embedded(t, "Anims"))
                        refs.AddRange(RefsOf(a));
            foreach (var g in refs.Distinct())
                (_antRefs.TryGetValue(g, out var l) ? l : _antRefs[g] = new()).Add(o);
        }
    }

    /// <summary>antobj {name|#shortid|type:Type} [up N] [down N] - dump level-set objects, what references them (up) and what they reference (down).</summary>
    static void RunAntObj(AssetDatabase db, string[] args)
    {
        var lib = AntLibrary.Load(db, null);
        BuildRefs(lib);
        string key = args[0];
        int up = 0, down = 0, limit = 10;
        for (int i = 1; i + 1 < args.Length; i += 2)
        {
            if (args[i] == "up") up = int.Parse(args[i + 1]);
            if (args[i] == "down") down = int.Parse(args[i + 1]);
            if (args[i] == "limit") limit = int.Parse(args[i + 1]);
        }
        IEnumerable<AntObject> hits = key.StartsWith("#") ? lib.Set.Objects.Where(o => Short(o.Guid) == key)
            : key.StartsWith("type:") ? lib.Set.Objects.Where(o => o.Type == key[5..])
            : lib.Set.Objects.Where(o => string.Equals(o.Name, key, StringComparison.OrdinalIgnoreCase));
        foreach (var o in hits.Take(limit))
        {
            Console.WriteLine($"=== {o.Type} {o.Name} {Short(o.Guid)}");
            Dump(lib, o, "  ", down, new HashSet<Guid>());
            Up(lib, o, "  ^ ", up, new HashSet<Guid>());
        }
    }

    static void Dump(AntLibrary lib, AntObject o, string indent, int depth, HashSet<Guid> seen)
    {
        if (!seen.Add(o.Guid)) return;
        foreach (var kv in o.Fields.Where(kv => !kv.Key.StartsWith("__")))
        {
            Console.WriteLine($"{indent}{kv.Key} = {Describe(lib, kv.Value)}");
            if (depth > 0)
                foreach (var g in RefsOf(kv.Value).Distinct().Take(24))
                    if (lib.Set.ByGuid.GetValueOrDefault(g) is { } child && !seen.Contains(g))
                    {
                        Console.WriteLine($"{indent}  -> {child.Type} {child.Name} {Short(g)}");
                        Dump(lib, child, indent + "     ", depth - 1, seen);
                    }
        }
    }

    static void Up(AntLibrary lib, AntObject o, string indent, int depth, HashSet<Guid> seen)
    {
        if (depth <= 0 || !seen.Add(o.Guid)) return;
        foreach (var p in (_antRefs.GetValueOrDefault(o.Guid) ?? new()).Take(30))
        {
            var fields = string.Join(",", p.Fields.Where(kv => RefsOf(kv.Value).Contains(o.Guid)).Select(kv => kv.Key));
            Console.WriteLine($"{indent}{p.Type} {p.Name} {Short(p.Guid)} via {fields}");
            Up(lib, p, indent + "  ", depth - 1, seen);
        }
    }
}
