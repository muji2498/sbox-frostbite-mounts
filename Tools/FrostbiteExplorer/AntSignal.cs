using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>antsignal {words...} - the input mapping entries whose signal's name has one of the words, with each driver's fields.</summary>
    static void RunAntSignal(AssetDatabase db, string[] words)
    {
        var lib = AntLibrary.Load(db, null);
        AntObject Get(object v) => v is AntObject o ? o : v is Guid g && lib.Set.ByGuid.TryGetValue(g, out var r) ? r : null;
        foreach (var config in lib.Set.Objects.Where(o => o.Type == "GamepadConfigAsset"))
            foreach (var entry in (config["GamepadMappingList"] as object[] ?? Array.Empty<object>()).OfType<AntObject>())
            {
                var signal = Get(entry["SignalAsset"]);
                if (signal?.Name is not { } name || !words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
                Console.WriteLine($"{signal.Type} {name}");
                foreach (var d in (entry["SignalDriverList"] as object[] ?? Array.Empty<object>()).Select(Get).Where(d => d is not null))
                {
                    Console.WriteLine($"   driver {d.Type} {d.Name}: " + string.Join("  ", d.Fields.Where(f => f.Key is not ("__name" or "__guid")).Select(f => $"{f.Key}={(Get(f.Value) is { } x ? x.Type + " " + x.Name : f.Value is object[] a ? "[" + string.Join(",", a.Select(e => Get(e)?.Name ?? e?.ToString())) + "]" : f.Value)}")));
                }
            }
    }
}
