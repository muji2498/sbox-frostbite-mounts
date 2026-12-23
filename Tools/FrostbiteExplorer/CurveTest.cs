using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    // which 3-float rotation encoding makes a curve clip's first frame match the gun's idle pose?
    static void RunCurveTest(AssetDatabase db, string id)
    {
        var lib = AntLibrary.Load(db, null);
        var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
        var idle = lib.Decode(bank.Objects.First(o => o.Name == "IdlePose Anim" && !o.Get("Additive", false)));
        var idleRot = idle.Channels.Where(c => c.Kind == AntChannelKind.Rotation).ToDictionary(c => c.Name, c => c.Rotations[0]);
        var idlePos = idle.Channels.Where(c => c.Kind == AntChannelKind.Position).ToDictionary(c => c.Name, c => c.Positions[0]);

        foreach (var anim in bank.Objects.Where(o => o.Type == "CurveAnimationAsset"))
        {
            var ch = lib.Channels(anim);
            int rots = anim.Get("NumRotations", 0), vecs = anim.Get("NumVectors", 0);
            var groups = (anim["ChannelGroups"] as object[]).OfType<AntObject>().Select(g => $"{g["NumKeys"]}x{g["NumChannels"]}");
            var blocks = (anim["KeysBlocks"] as object[]).OfType<AntObject>().Select(g => $"{g["NumChannelGroups"]}g/{g["KeysCount"]}k");
            Console.WriteLine($"{anim.Name}: rots {rots} vecs {vecs} channels {ch?.Count} groups [{string.Join(",", groups)}] blocks [{string.Join(",", blocks)}]");
            var s = Frame0(anim);

            var cands = new Dictionary<string, Func<Vector3, Rotation>>
            {
                ["expmap"] = v => { float a = v.Length; return a < 1e-6f ? Rotation.Identity : FrostbiteMath.FromAxisRadians(v / a, a); },
                ["expmap/2"] = v => { float a = v.Length; return a < 1e-6f ? Rotation.Identity : FrostbiteMath.FromAxisRadians(v / a, a * 2); },
            };
            foreach (var order in new[] { "XYZ", "XZY", "YXZ", "YZX", "ZXY", "ZYX" })
                foreach (var neg in new[] { false, true })
                {
                    var o = order; var n = neg;
                    cands[$"euler {o}{(n ? " neg" : "")}"] = v =>
                    {
                        var q = Rotation.Identity;
                        foreach (var c in o)
                        {
                            float ang = (c == 'X' ? v.x : c == 'Y' ? v.y : v.z) * (n ? -1 : 1);
                            var axis = c == 'X' ? new Vector3( 1, 0, 0 ) : c == 'Y' ? new Vector3( 0, 1, 0 ) : new Vector3( 0, 0, 1 );
                            q = q * FrostbiteMath.FromAxisRadians(axis, ang); // intrinsic order
                        }
                        return q;
                    };
                    cands[$"euler ext {o}{(n ? " neg" : "")}"] = v =>
                    {
                        var q = Rotation.Identity;
                        foreach (var c in o)
                        {
                            float ang = (c == 'X' ? v.x : c == 'Y' ? v.y : v.z) * (n ? -1 : 1);
                            var axis = c == 'X' ? new Vector3( 1, 0, 0 ) : c == 'Y' ? new Vector3( 0, 1, 0 ) : new Vector3( 0, 0, 1 );
                            q = FrostbiteMath.FromAxisRadians(axis, ang) * q;
                        }
                        return q;
                    };
                }

            var results = new List<(string, float)>();
            foreach (var (name, f) in cands)
            {
                float sum = 0; int cnt = 0;
                for (int r = 0; r < rots && r < (ch?.Count ?? 0); r++)
                {
                    if (!idleRot.TryGetValue(ch[r].Name, out var iq)) continue;
                    var q = (f(new Vector3(s[r * 4], s[r * 4 + 1], s[r * 4 + 2])));
                    sum += 2 * MathF.Acos(Math.Clamp(MathF.Abs(FrostbiteMath.Dot(q, iq)), 0, 1)) * 180 / MathF.PI; cnt++;
                }
                results.Add((name, sum / Math.Max(1, cnt)));
            }
            foreach (var (name, err) in results.OrderBy(r => r.Item2).Take(5)) Console.WriteLine($"   {name,-20} avg {err:0.0} deg");

            float perr = 0; int pc = 0;
            for (int v = 0; v < vecs && rots + v < (ch?.Count ?? 0); v++)
            {
                if (!idlePos.TryGetValue(ch[rots + v].Name, out var ip)) continue;
                int b = (rots + v) * 4;
                perr += Vector3.DistanceBetween(new Vector3(s[b], s[b + 1], s[b + 2]), ip); pc++;
            }
            Console.WriteLine($"   positions avg err {perr / Math.Max(1, pc) * 100:0.00} cm over {pc}");
        }
    }

    /// <summary>Every scalar of a curve clip at its first key: constants, then animated channels (values key-major).</summary>
    static float[] Frame0(AntObject anim)
    {
        int rots = anim.Get("NumRotations", 0), vecs = anim.Get("NumVectors", 0), floats = anim.Get("NumFloats", 0);
        var s = new float[(rots + vecs + floats) * 4];
        var consts = anim["Consts"] as float[]; var co = anim["ConstOffsets"] as ushort[];
        for (int i = 0; i < co.Length && i < consts.Length; i++) if (co[i] < s.Length) s[co[i]] = consts[i];
        var vals = anim["Values"] as float[]; var chOff = anim["ChannelOffsets"] as ushort[];
        for (int c = 0; c < chOff.Length; c++) if (chOff[c] < s.Length) s[chOff[c]] = vals[c];
        return s;
    }
}
