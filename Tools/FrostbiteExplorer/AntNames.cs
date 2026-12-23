using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>antnames {words...} - animation objects whose name has one of the words, by type, with their plain fields.</summary>
    static void RunAntNames(AssetDatabase db, string[] words)
    {
        var lib = AntLibrary.Load(db, null);
        foreach (var o in lib.Set.Objects.Where(o => o.Name is { } n && words.Any(w => n.Contains(w, StringComparison.OrdinalIgnoreCase))).OrderBy(o => o.Type).ThenBy(o => o.Name))
        {
            var fields = string.Join("  ", o.Fields.Where(f => f.Key != "__name" && f.Value is string or float or int or bool).Select(f => $"{f.Key}={f.Value}"));
            Console.WriteLine($"{o.Type,-28} {o.Name}  {fields[..Math.Min(300, fields.Length)]}");
        }
    }
}
