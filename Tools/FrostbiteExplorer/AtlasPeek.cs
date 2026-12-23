using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>atlaspeek {res...} - an atlas texture's header and its chunk's size and first bytes.</summary>
    static void RunAtlasPeek(AssetDatabase db, string[] names)
    {
        foreach (var name in names)
        {
            var data = db.GetResData(db.Res[name]);
            int w = BitConverter.ToUInt16(data, 2), h = BitConverter.ToUInt16(data, 4);
            var guid = new Guid(data.AsSpan(16, 16));
            byte[] chunk = null; try { chunk = db.GetChunkData(guid); } catch (Exception e) { Console.WriteLine("chunk fail " + e.Message); }
            long px = (long)w * h;
            Console.WriteLine($"{name}: {w}x{h} u16[0]={BitConverter.ToUInt16(data, 0)} bytes6-15 {Convert.ToHexString(data, 6, 10)} chunk {guid} size {chunk?.Length} (rgba8 {px * 4}, bc3 {px}, bc1 {px / 2}; with mips x1.333)");
            if (chunk != null) Console.WriteLine("   " + Convert.ToHexString(chunk, 0, 64));
        }
    }
}
