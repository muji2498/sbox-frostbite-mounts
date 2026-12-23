using System;
using System.IO;
using System.Linq;
using System.Text;
using Frostbite;

static partial class Program
{
    /// <summary>programdb {filter} [out folder] - the engine's own shaders (systems/shaderprogramdb) whose names hold the filter: how many
    /// variants each has, and their disassembly into a folder, one file a name.</summary>
    static void RunProgramDb(AssetDatabase db, string filter, string folder)
    {
        var data = db.GetResData(db.Res["systems/shaderprogramdb"]);
        var names = new System.Collections.Generic.List<(int At, string Name)>();
        // Names are "Dx11/..." and the like, ended by a zero.
        for (int at = 4; ; at++)
        {
            int hit = data.AsSpan(at).IndexOf("Dx1"u8);
            if (hit < 0) break;
            at += hit;
            int length = data.AsSpan(at, Math.Min(1024, data.Length - at)).IndexOf((byte)0);
            if (length > 5 && data.AsSpan(at, length).IndexOfAnyExceptInRange((byte)32, (byte)126) < 0) names.Add((at, Encoding.ASCII.GetString(data, at, length)));
        }
        for (int i = 0; i < names.Count; i++)
        {
            if (!names[i].Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            int end = i + 1 < names.Count ? names[i + 1].At : data.Length;
            var blobs = new System.Collections.Generic.List<int>();
            for (int at = names[i].At; ; at++)
            {
                int hit = data.AsSpan(at, end - at).IndexOf("DXBC"u8);
                if (hit < 0) break;
                at += hit;
                blobs.Add(at);
            }
            Console.WriteLine($"{names[i].Name}: {blobs.Count}");
            if (folder is null) continue;
            Directory.CreateDirectory(folder);
            File.WriteAllLines(Path.Combine(folder, names[i].Name.Replace('/', '_') + ".txt"), blobs.Take(64).Select((b, n) => $"======== {n}\n{Disassemble(data, b)}"));
        }
    }
}
