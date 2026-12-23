using System;
using System.Linq;
using System.Text;
using Frostbite;
static partial class Program
{
    /// <summary>havokpeek {res name} - a havok resource's header and any runs of 48 byte qs transforms (pos, unit quat, scale).</summary>
    static void RunHavokPeek(AssetDatabase db, string name)
    {
        var res = db.Res[name];
        var data = db.GetResData(res);
        Console.WriteLine($"res type {res.ResType:X8} size {data.Length} meta {BitConverter.ToString(res.ResMeta ?? Array.Empty<byte>())}");
        for (int r = 0; r < 8; r++) Console.WriteLine($"  {r*16:X4}: " + string.Join(" ", Enumerable.Range(0, 4).Select(k => BitConverter.ToUInt32(data, r * 16 + k * 4).ToString("X8"))));
        float F(int o) => BitConverter.ToSingle(data, o);
        bool Quat(int o) { float x=F(o),y=F(o+4),z=F(o+8),w=F(o+12); float l=x*x+y*y+z*z+w*w; return Math.Abs(l-1)<1e-3; }
        bool Pos(int o) { for (int k=0;k<3;k++){ float v=F(o+k*4); if (float.IsNaN(v)||Math.Abs(v)>5000) return false;} return true; }
        // find candidate quats aligned to 4, report runs with a stride
        var quats = new System.Collections.Generic.List<int>();
        for (int o = 0; o + 16 <= data.Length; o += 4) if (Quat(o) && !(F(o)==0&&F(o+4)==0&&F(o+8)==0)) quats.Add(o);
        Console.WriteLine($"non-identity unit quats: {quats.Count}");
        var strides = quats.Zip(quats.Skip(1), (a,b)=>b-a).GroupBy(d=>d).OrderByDescending(g=>g.Count()).Take(6);
        foreach (var g in strides) Console.WriteLine($"  stride {g.Key}: {g.Count()}");
        foreach (var q in quats.Take(5)) Console.WriteLine($"  @{q:X6} prev16 [{F(q-16):F2} {F(q-12):F2} {F(q-8):F2} {F(q-4):F2}] q [{F(q):F3} {F(q+4):F3} {F(q+8):F3} {F(q+12):F3}] next [{F(q+16):F2} {F(q+20):F2} {F(q+24):F2} {F(q+28):F2}]");
        Console.WriteLine($"first quat @{quats.FirstOrDefault():X6} last @{quats.LastOrDefault():X6}");
    }
}
