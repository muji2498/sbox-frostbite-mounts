using System;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
static partial class Program
{
    // write an AntStateAsset's streamed chunk to a file: antdump <ebx name> <out file>
    static void RunAntDump(AssetDatabase db, string name, string outFile)
    {
        var root = new EbxReader(db.GetEbxData(name)).ReadPartition().Root;
        var guid = root["StreamingGuid"] is Guid g ? g : Guid.Empty;
        Console.WriteLine($"{root.Type} streaming {guid} size {root["ChunkSize"]}");
        var data = guid != Guid.Empty ? db.GetChunkData(guid) : db.Res.TryGetValue(name, out var res) ? db.GetResData(res) : null;
        if (data == null) { Console.WriteLine("chunk not found"); return; }
        File.WriteAllBytes(outFile, data);
        Console.WriteLine($"wrote {data.Length} bytes");
    }

    // list a bank's objects: ant <file> [type filter] [full]
    static void RunAnt(string file, string filter, bool full)
    {
        var bank = new AntBank(File.ReadAllBytes(file));
        Console.WriteLine($"{bank.TypesByHash.Count} types, {bank.Objects.Count} objects");
        foreach (var t in bank.TypesByHash.Values.Where(t => !t.Native && t.Fields.Count > 0).OrderBy(t => t.Name))
            Console.WriteLine($"  type {t.Name} {t.Hash:X8} size {t.Size}: {string.Join(", ", t.Fields.Select(f => $"{f.Name}:{f.Type.Name}{((f.Flags & 1) != 0 ? "[]" : "")}@{f.Offset}"))}");
        foreach (var o in bank.Objects.Where(o => filter == null || o.Type.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine($"{o.Type}{(o.BaseType != null ? ":" + o.BaseType : "")} '{o.Name}' {o.Guid}");
            if (!full) continue;
            foreach (var kv in o.Fields) Console.WriteLine($"    {kv.Key} = {Fmt2(kv.Value)}");
        }
    }

    static string Fmt2(object v) => v switch
    {
        null => "null",
        byte[] b => $"u8[{b.Length}] {string.Join(" ", b.Take(24))}",
        ushort[] a => $"u16[{a.Length}] {string.Join(" ", a.Take(24))}",
        short[] a => $"i16[{a.Length}] {string.Join(" ", a.Take(24))}",
        uint[] a => $"u32[{a.Length}] {string.Join(" ", a.Take(16))}",
        int[] a => $"i32[{a.Length}] {string.Join(" ", a.Take(16))}",
        float[] a => $"f32[{a.Length}] {string.Join(" ", a.Take(16).Select(x => x.ToString("0.###")))}",
        object[] a => $"[{a.Length}] {string.Join(" | ", a.Take(6).Select(Fmt2))}",
        AntObject o => "{" + string.Join(", ", o.Fields.Select(kv => kv.Key + "=" + Fmt2(kv.Value))) + "}",
        _ => v.ToString(),
    };
}

