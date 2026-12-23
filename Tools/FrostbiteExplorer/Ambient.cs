using System;
using System.IO;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>ambient {file} - each listed level's environment: sun colour, outdoor sky and ground, Enlighten's sky box (and whether it's on).</summary>
    static void RunAmbient(AssetDatabase db, string file)
    {
        foreach (var name in File.ReadAllLines(file).Where(l => l.Length > 0))
        {
            try
            {
                var e = Frostbite.Levels.LevelReader.Read(db, name).Environment;
                if (e is null) { Console.WriteLine($"{name}: none"); continue; }
                string pano = "none";
                if (e.PanoramicTexture is { } t && db.Res.TryGetValue(t, out var res))
                {
                    var h = db.ReadTexture(res);
                    pano = $"{h.Format} {h.Width}x{h.Height} mips {h.MipCount}";
                }
                Console.WriteLine($"{name[(name.LastIndexOf('/') + 1)..],-24} sun {e.SunColor} sky {e.SkyColor} ground {e.GroundColor} | box {(e.HasSkyBox ? "on" : "off")} {e.SkyBoxSkyColor} / {e.SkyBoxGroundColor} | pano {pano} bright {e.SkyBrightness}");
            }
            catch (Exception x) { Console.WriteLine($"{name}: FAILED {x.Message}"); }
        }
    }
}
