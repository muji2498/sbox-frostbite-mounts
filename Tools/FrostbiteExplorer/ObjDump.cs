using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>objdump {partition} {type} [depth] - every object of the type with its fields, following embedded and internal objects that many levels down.</summary>
    static void RunObjDump(AssetDatabase db, string name, string type, int depth)
    {
        var p = db.GetPartition(name);
        void Dump(string label, object v, string indent, int left)
        {
            switch (v)
            {
                case EbxPointer { External: { } x }:
                    Console.WriteLine($"{indent}{label} = ext {db.ResolveFileGuid(x.FileGuid, "") ?? x.FileGuid.ToString()}");
                    break;
                case EbxPointer { Internal: { } i }:
                    Dump(label, i, indent, left);
                    break;
                case EbxObject o:
                    Console.WriteLine($"{indent}{label} = {o.Type}#{p.Objects.IndexOf(o)}");
                    if (left > 0) foreach (var (k, f) in o.Fields) Dump(k, f, indent + "  ", left - 1);
                    break;
                case List<object> l:
                    Console.WriteLine($"{indent}{label} = list[{l.Count}]");
                    for (int n = 0; n < l.Count && n < 16; n++) Dump($"[{n}]", l[n], indent + "  ", left);
                    break;
                default:
                    Console.WriteLine($"{indent}{label} = {Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)}");
                    break;
            }
        }
        foreach (var o in p.Objects.Where(x => x.Type.Equals(type, StringComparison.OrdinalIgnoreCase)))
            Dump("", o, "", depth);
    }
}
