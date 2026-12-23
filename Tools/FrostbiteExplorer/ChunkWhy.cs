using System;
using System.Linq;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    static void RunChunkWhy(AssetDatabase db, string mesh)
    {
        var res = db.Res[mesh];
        var ms = db.ReadMeshSet(res);
        foreach (var lod in ms.Lods)
        {
            bool indexed = db.Chunks.TryGetValue(lod.ChunkId, out var ci);
            var data = indexed ? db.FileSystem.GetData(ci.Data) : null;
            Console.WriteLine($"lod chunk {lod.ChunkId} inline {lod.InlineData?.Length} indexed {indexed} raw {ci?.Data.IsRaw} patched {ci?.Data.IsPatched} sha1 {ci?.Data.Sha1} data {data?.Length} vb {lod.VertexBufferSize} ib {lod.IndexBufferSize}");
        }
    }
}
