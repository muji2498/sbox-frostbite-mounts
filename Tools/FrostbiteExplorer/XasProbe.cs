using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>xasprobe {wave} - the block layout of a wave's first segment, to check codec 4's frame sizes.</summary>
    static void RunXasProbe(AssetDatabase db, string wave)
    {
        var root = db.GetPartition(wave).Root;
        var chunks = root.GetArray("Chunks").OfType<Frostbite.Ebx.EbxObject>().Select(c => (Guid)c["ChunkId"]).ToList();
        var segs = root.GetArray("Segments").OfType<Frostbite.Ebx.EbxObject>().Select(s => Convert.ToInt32(s["SamplesOffset"])).ToList();
        var data = db.GetChunkData(chunks[0]);
        Console.WriteLine($"chunk {data.Length} bytes, {segs.Count} segments, first offsets {string.Join(",", segs.Take(4))}");
        int o = segs[0];
        int hs = data[o + 1] << 16 | data[o + 2] << 8 | data[o + 3];
        uint info = (uint)(data[o + 4] << 24 | data[o + 5] << 16 | data[o + 6] << 8 | data[o + 7]);
        int ch = (int)((info >> 18) & 0x3F) + 1;
        Console.WriteLine($"header size {hs} codec {(info >> 24) & 15} ch {ch} rate {info & 0x3FFFF} total {(data[o+8]<<24|data[o+9]<<16|data[o+10]<<8|data[o+11]) & 0x3FFFFFFF}");
        int pos = o + Math.Max(hs, 12);
        for (int b = 0; b < 6 && pos + 8 <= data.Length; b++)
        {
            int type = data[pos], size = data[pos + 1] << 16 | data[pos + 2] << 8 | data[pos + 3];
            uint n = (uint)(data[pos + 4] << 24 | data[pos + 5] << 16 | data[pos + 6] << 8 | data[pos + 7]);
            Console.WriteLine($"block '{(char)type}' size {size} samples {n}: payload {size - 8}, xas frames {(n + 127) / 128} x 76 x {ch} = {(n + 127) / 128 * 76 * ch}");
            Console.WriteLine("   " + string.Join(" ", data.Skip(pos + 8).Take(32).Select(x => x.ToString("X2"))));
            if (type == 0x45) break;
            pos += size;
        }
    }
}
