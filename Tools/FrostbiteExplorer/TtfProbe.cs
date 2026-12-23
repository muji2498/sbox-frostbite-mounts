using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    // A UI font by the name a style gives: its metrics and a few glyphs' outlines.
    static void RunUiFont(AssetDatabase db, string name)
    {
        var font = Frostbite.Ui.UiLibrary.Of(db).Font(name);
        if (font is null) { Console.WriteLine("no font"); return; }
        Console.WriteLine($"{font.Name} units {font.Units} ascent {font.Ascent} descent {font.Descent} leading {font.Leading} glyphs {font.Glyphs.Count} kerning {font.Kerning.Count}");
        foreach (var c in "90AW")
            if (font.Glyphs.TryGetValue(c, out var g))
                Console.WriteLine($"  '{c}' advance {g.Advance} segments {g.Outline.Count}: {string.Join(" ", g.Outline.Take(8).Select(s => $"{s.Kind.ToString()[0]}{s.To.x:0},{s.To.y:0}"))}");
    }
}
