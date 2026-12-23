using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    static void RunTexNear(AssetDatabase db, string name)
    {
        foreach (var t in db.TexturesNear(name).Distinct())
        {
            string f; try { var tr = db.ReadTexture(db.Res[t]); f = $"{tr.Format} {tr.Width}x{tr.Height}"; } catch (Exception e) { f = e.Message; }
            Console.WriteLine($"  {t}  {f}");
        }
    }
}
