using System;
using System.Linq;
using Frostbite;
using FrostbiteMounts.Bf4;
using FrostbiteMounts.Swbf2;
static partial class Program
{
    static void RunWeapons(AssetDatabase db)
    {
        if (Game == "bf4") { RunBf4Weapons(db); return; }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var bps = Swbf2WeaponInfo.FindBlueprints(db).ToList();
        int ok = 0;
        foreach (var bp in bps)
        {
            Swbf2WeaponInfo w = null;
            try { w = Swbf2WeaponInfo.Read(db, bp); } catch (Exception e) { Console.WriteLine($"{bp}: {e.Message}"); continue; }
            if (w == null) { Console.WriteLine($"  (no gun) {bp.Split('/').Last()}"); continue; }
            ok++;
            Console.WriteLine($"{w.Category,-10} {w.Title,-28} rpm {w.RoundsPerMinute,5} dmg {w.Damage,5}->{w.DamageFar,-5} burst {w.ShotsPerBurst} auto {w.Automatic,-5} heat {w.ShotsToOverheat,3} pen {w.OverheatPenalty} bolt {w.BoltColor,-6} {w.Mesh3p.Split('/').Last()}");
        }
        Console.WriteLine($"{ok}/{bps.Count} weapons in {sw.ElapsedMilliseconds}ms");
    }

    static string[] WeaponArgs = System.Array.Empty<string>();

    static void RunBf4Weapons(AssetDatabase db)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var bps = WeaponArgs.Length > 0 ? WeaponArgs.ToList() : Bf4WeaponInfo.FindBlueprints(db).ToList();
        int ok = 0;
        foreach (var bp in bps)
        {
            Bf4WeaponInfo w = null;
            try { w = Bf4WeaponInfo.Read(db, bp); } catch (Exception e) { Console.WriteLine($"{bp}: {e.Message}"); continue; }
            if (w == null) { Console.WriteLine($"  (no gun) {bp}"); continue; }
            ok++;
            Console.WriteLine($"{w.Category,-8} {w.Title,-18} cls {w.WeaponClass,2} rpm {w.RoundsPerMinute,5} modes {(w.BoltAction ? "bolt" : string.Join("/", w.FireModes.Select(m => m == Frostbite.WeaponFireMode.Burst ? $"burst{w.BurstCount}@{w.RoundsPerMinuteBurst}{(w.BurstGap > 0 ? $"+{w.BurstGap}s" : "")}" : m.ToString().ToLowerInvariant()))),-22} mag {w.MagazineCapacity,3}x{w.Magazines,-2} rl {w.ReloadTimeTactical:0.0}/{w.ReloadTime:0.0}{(w.ShellByShellReload ? " shell" : ""),-6} dmg {w.Damage,5:0.#}->{w.DamageFar,-5:0.#} pel {w.Pellets,2} spread {w.SpreadMin:0.##}-{w.SpreadMax:0.##}+{w.SpreadPerShot:0.##} aim {w.AimSpreadMin:0.##}-{w.AimSpreadMax:0.##} recoil {w.RecoilUp:0.##} side {w.RecoilSideMin:0.##}..{w.RecoilSideMax:0.##} max {w.RecoilMax:0.#} dec {w.RecoilDecrease:0.#} 1st {w.FirstShotRecoil:0.#} dep {w.DeployTime:0.00} {w.Mesh3p}"); Console.WriteLine($"         1p {w.Mesh1p ?? "-"} parts [{string.Join(", ", w.Parts1p.Select(p => p.Mesh.Split('/').Last() + (p.Skinned ? "*" : "@" + V(p.Offset.Position))))}] ant {(w.AntState ?? "-").Split('/').Last()}");
            Console.WriteLine($"         aim {w.AimingController ?? "-"} fov {w.HipFov:0.#}->{w.AimFov:0.#} 1p {w.HipRenderFov:0.#}->{w.AimRenderFov:0.#} in {w.AimInTime:0.00}/{w.AimFovInTime:0.00} out {w.AimOutTime:0.00}/{w.AimFovOutTime:0.00} look {w.AimLookSpeed:0.##} move {w.AimMoveSpeed:0.##} recoil {w.AimRecoilUp:0.##} side {w.AimRecoilSideMin:0.##}..{w.AimRecoilSideMax:0.##} max {w.AimRecoilMax:0.#} dec {w.AimRecoilDecrease:0.#}{(w.ScopeReticle != null ? " scope " + w.ScopeReticle : "")}{string.Concat(w.Reticles1p.Select(r => $" reticle {r.Part.Mesh.Split('/').Last()}@{V(r.Part.Offset.Position)} {r.Texture.Split('/').Last()}"))}");
            if (w.Projectile is { } pr) Console.WriteLine($"         proj {pr.Type} speed {pr.Speed:0.#} max {pr.MaxSpeed:0.#} engine {pr.EngineStrength:0.#} g {pr.Gravity:0.##} ttl {pr.TimeToLive:0.#} arm {pr.ArmTime:0.##} dmg {pr.Damage:0.#} blast {pr.BlastDamage:0.#} r {pr.InnerBlastRadius:0.#}/{pr.BlastRadius:0.#} imp {pr.BlastImpulse:0} guided {pr.Guided} fuse {pr.Fuse} bounce {pr.Bounce} pack {pr.Pack} sticks {pr.Sticks} max {pr.MaxCount} remote {pr.Remote} inf {pr.Infantry} r {pr.TriggerRadius} ang {pr.TriggerAngle} delay {pr.TriggerDelay} spd {pr.TriggerSpeed} mesh {pr.Mesh ?? "-"}");
        }
        Console.WriteLine($"{ok}/{bps.Count} weapons in {sw.ElapsedMilliseconds}ms");
    }
}
