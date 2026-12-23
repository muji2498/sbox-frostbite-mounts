using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>shaderseq {level} {prefab} {mesh} - a prefab's sequences that animate shader values: each track's keys, and the
    /// value's name where the mesh's shader graph has one hashing to its handle.</summary>
    static void RunShaderSeq(AssetDatabase db, string level, string prefab, string mesh)
    {
        Frostbite.Fb2013.LevelShaderDatabases.Of(db).Load(level + "/shaderdb");
        var names = Frostbite.Fb2013.LevelShaderDatabases.Of(db).GraphVectors(mesh, 0);
        Console.WriteLine($"graph values: {string.Join(", ", names.Select(kv => $"{kv.Key}={kv.Value} #{Frostbite.Fb2013.ShaderDatabase.Hash(kv.Key)}"))}");
        var root = db.GetPartition(prefab).Root;
        static EbxObject D(object o) => o as EbxObject ?? (o as EbxPointer)?.Internal;
        foreach (var c in root.GetArray("PropertyConnections").Select(D))
        {
            if (D(c["Source"]) is not { Type: "SequenceEntityData" } seq || D(c["Target"]) is not { Type: "ShaderParameterEntityData" } p) continue;
            uint handle = Convert.ToUInt32(p["ParameterHandle"]);
            int field = Convert.ToInt32(c["SourceFieldId"]);
            var name = names.Keys.FirstOrDefault(n => Frostbite.Fb2013.ShaderDatabase.Hash(n) == handle) ?? "?";
            var track = seq.GetArray("PropertyTracks").Select(D).First(t => Convert.ToInt32(t["Id"]) == field);
            var times = track.GetArray("Times");
            var values = track.GetArray("Values").Select(D).ToList();
            Console.WriteLine($"handle {handle} ({name}) track {track.Type} interp {track["InterpolationType"]}");
            for (int i = 0; i < times.Count; i++)
                Console.WriteLine($"   {times[i]} ms: {values[i]["x"]}, {values[i]["y"]}, {values[i]["z"]}, {values[i]["w"]}");
        }
    }
}
