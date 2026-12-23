using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    // list every object in a partition: type, and string/number fields that look interesting
    static void RunObjects(AssetDatabase db, string name, string filter)
    {
        var part = new EbxReader(db.GetEbxData(name)).ReadPartition();
        Console.WriteLine($"{part.Objects.Count} objects, {part.Imports.Count} imports");
        int i = 0;
        foreach (var o in part.Objects)
        {
            var interesting = o.Fields.Where(kv => kv.Value is string s && s.Length > 0 || kv.Value is ulong u && u != 0 || kv.Value is float || kv.Value is int || kv.Value is uint || kv.Value is bool || kv.Value is EbxPointer { External: not null } || kv.Value is EbxPointer { Internal: not null })
                .Where(kv => filter == null || kv.Key.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Value is EbxPointer { External: { } x } ? $"{kv.Key}=->{db.ResolveFileGuid(x.FileGuid, "") ?? x.FileGuid.ToString()}" : kv.Value is EbxPointer { Internal: { } io } ? $"{kv.Key}=<{io.Type}>" : $"{kv.Key}={Fmt(kv.Value)}").Take(60);
            Console.WriteLine($"[{i++}] {o.Type}: {string.Join("  ", interesting)}");
        }
    }
}
