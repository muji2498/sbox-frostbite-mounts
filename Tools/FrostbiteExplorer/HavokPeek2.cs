using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>havokruns {res name} - runs of qs transforms by stride.</summary>
    static void RunHavokRuns(AssetDatabase db, string name)
    {
        var data = db.GetResData(db.Res[name]);
        float F(int o) => BitConverter.ToSingle(data, o);
        bool Quat(int o) { float x=F(o),y=F(o+4),z=F(o+8),w=F(o+12); return Math.Abs(x*x+y*y+z*z+w*w-1)<1e-3; }
        bool Scale(int o) => F(o) > 0.01f && F(o) < 100 && F(o+4) > 0.01f && F(o+8) > 0.01f;
        int o2 = 0;
        while (o2 + 48 <= data.Length)
        {
            if (Quat(o2+16) && Scale(o2+32) && Math.Abs(F(o2)) < 5000)
            {
                foreach (int stride in new[]{64,80,48})
                {
                    int n=0; int p=o2;
                    while (p+48<=data.Length && Quat(p+16) && Scale(p+32)) { n++; p+=stride; }
                    if (n >= 4)
                    {
                        Console.WriteLine($"run @{o2:X6} stride {stride} count {n} end @{p:X6}  first extra: " + string.Join(" ", Enumerable.Range(12,4).Select(k=>BitConverter.ToUInt32(data,o2+k*4).ToString("X8"))) + $" posw {F(o2+12)} scalew {F(o2+44)}");
                        o2 = p; goto next;
                    }
                }
            }
            o2 += 4;
            next:;
        }
    }
}
