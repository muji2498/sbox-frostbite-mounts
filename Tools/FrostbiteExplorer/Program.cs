using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Frostbite;
using Frostbite.FileSystem;

class DiskSource : IGameFileSource
{
    readonly string _root;
    public DiskSource(string root) => _root = root;
    public bool FileExists(string path) => File.Exists(Path.Combine(_root, path));
    public Stream OpenRead(string path) => new FileStream(Path.Combine(_root, path), FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
}

static partial class Program
{
    public static string Game = "swbf2";
    public static string Root;

    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "ant") { RunAnt(args[1], args.Length > 2 && args[2] != "-" ? args[2] : null, args.Length > 3); return; }
        if (args.Length > 0 && args[0] == "dbdump") { DbDump(args[1], args.Length > 2 ? int.Parse(args[2]) : 5, args.Length > 4 ? long.Parse(args[3]) : -1, args.Length > 4 ? long.Parse(args[4]) : -1); return; }

        // --game swbf2|bf4|pvzgw2 selects the install and data layout
        var list = args.ToList();
        int gi = list.IndexOf("--game");
        if (gi >= 0) { Game = list[gi + 1].ToLowerInvariant(); list.RemoveRange(gi, 2); }
        args = list.ToArray();

        var steam = @"C:\Program Files (x86)\Steam\steamapps\common";
        Root = Environment.GetEnvironmentVariable($"{Game.ToUpperInvariant()}_PATH") ?? Game switch
        {
            "bf4" => Path.Combine(steam, "Battlefield 4"),
            "pvzgw2" => Path.Combine(steam, "PVZGW2"),
            _ => Path.Combine(steam, "STAR WARS Battlefront II"),
        };
        var source = new DiskSource(Root);

        var sw = Stopwatch.StartNew();
        var db = new AssetDatabase(source, Game switch { "bf4" => Frostbite.Fb2013.Fb2013Formats.Default, "pvzgw2" => Frostbite.Fb2014.Fb2014Formats.Default, _ => Frostbite.Fb2017.Fb2017Formats.Default }) {
            Conventions = Game switch { "bf4" => FrostbiteMounts.Bf4.Bf4Conventions.Value, "pvzgw2" => FrostbiteMounts.PvzGw2.PvzGw2Conventions.Value, _ => FrostbiteMounts.Swbf2.Swbf2Conventions.Value },
            Log = Console.WriteLine,
            LoadCache = key => { var f = Path.Combine(Path.GetTempPath(), "frostbite-explorer-cache", key); return File.Exists(f) ? File.ReadAllBytes(f) : null; },
            SaveCache = (key, bytes) => { var d = Path.Combine(Path.GetTempPath(), "frostbite-explorer-cache"); Directory.CreateDirectory(d); File.WriteAllBytes(Path.Combine(d, key), bytes); },
        };
        db.Initialize();
        Console.WriteLine($"Init {sw.ElapsedMilliseconds}ms, mem {GC.GetTotalMemory(true)/1024/1024}MB");
        Run(db, args);
    }
}
