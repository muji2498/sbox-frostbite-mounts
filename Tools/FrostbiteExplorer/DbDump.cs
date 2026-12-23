using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite.IO;
static partial class Program
{
    // Dump a raw DbObject file (toc/layout), skipping the signed header. Standalone - no game index needed.
    public static void DbDump(string path, int maxItems, long offset = -1, long size = -1)
    {
        var all = File.ReadAllBytes(path);
        byte[] data = offset >= 0 ? all.Skip((int)offset).Take((int)size).ToArray() : all;
        var r = new DataReader(data);
        uint magic = BitConverter.ToUInt32(data, 0);
        if (magic is 0x01CED100 or 0x03CED100 or 0x00CED100) r.Position = 0x22C;
        var o = DbObject.Read(r);
        Print(o, "", 0, maxItems);
    }
    static void Print(object v, string indent, int depth, int maxItems)
    {
        if (depth > 7) return;
        switch (v)
        {
            case DbObject d when d.IsList:
                Console.WriteLine($"{indent}[{d.Items.Count} items]");
                foreach (var i in d.Items.Take(maxItems)) Print(i, indent + "  ", depth + 1, maxItems);
                break;
            case DbObject d:
                foreach (var kv in d.Fields)
                {
                    if (kv.Value is DbObject) { Console.WriteLine($"{indent}{kv.Key}:"); Print(kv.Value, indent + "  ", depth + 1, maxItems); }
                    else Console.WriteLine($"{indent}{kv.Key} = {(kv.Value is byte[] b ? $"bytes[{b.Length}]" : kv.Value)}");
                }
                break;
            default: Console.WriteLine($"{indent}{v}"); break;
        }
    }
}
