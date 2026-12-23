using System;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Levels;

static partial class Program
{
    /// <summary>photometry {level...} - the levels' applied environments' light units as their files give them, and in the scene's scale.</summary>
    static void RunPhotometry(AssetDatabase db, string[] levels)
    {
        var fields = new[] { "SunColor", "SunIntensity", "SkyColor", "GroundColor", "SunRotationY", "SkyBoxEnable", "SkyBoxSkyColor", "SkyBoxGroundColor", "SkyBoxSunLightColor", "SkyBoxSunLightColorSize",
            "BrightnessScale", "LuminanceScale", "SunSize", "SunScale", "MiddleGray", "MinExposure", "MaxExposure", "EV", "MinEV", "MaxEV", "ExposureCompensation", "AutomaticExposure", "ClampEV", "TonemapMethod" };
        foreach (var name in levels)
        {
            try
            {
                var e = LevelReader.Read(db, name).Environment;
                if (e is null) { Console.WriteLine($"## {name}: no environment"); continue; }
                Console.WriteLine($"## {name}: {(e.Photometric ? "photometric" : "relative")}");
                Console.WriteLine($"   scene: sun {e.SunColor} sky x{e.SkyBrightness} disc {e.SunDiscColor} box {e.SkyBoxSkyColor} / {e.SkyBoxGroundColor} fog {e.FogColor} exposure {e.MinExposure}-{e.MaxExposure} compensation {e.ExposureCompensation}");
                foreach (var source in e.Sources)
                {
                    Console.WriteLine($"   {source}");
                    foreach (var c in db.GetPartition(source.ToLowerInvariant())?.Objects.Where(o => o.Type is "OutdoorLightComponentData" or "EnlightenComponentData" or "SkyComponentData" or "TonemapComponentData") ?? [])
                        Console.WriteLine($"      {c.Type.Replace("ComponentData", "")}: {string.Join(" ", fields.Where(c.Fields.ContainsKey).Select(f => $"{f}={EnvFmt(c[f])}"))}");
                }
            }
            catch (Exception x) { Console.WriteLine($"## {name}: FAILED {x.Message}"); }
        }
    }
}
