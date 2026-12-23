using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Frostbite;
using Frostbite.Ui;
static partial class Program
{
    // The tags of a UI asset's Scaleform movie, and the names of the fonts it defines.
    static void RunSwfTags(AssetDatabase db, string name)
    {
        var movie = UiLibrary.Of(db).Movie(name);
        if (movie == null) { Console.WriteLine("no movie"); return; }
        var data = movie.Data;
        byte[] body;
        if (movie.Compressed) { using var z = new ZLibStream(new MemoryStream(data, 8, data.Length - 8), CompressionMode.Decompress); var ms = new MemoryStream(); z.CopyTo(ms); body = ms.ToArray(); }
        else body = data[8..];
        // RECT: 5 bits of field size, then four fields; then frame rate and count.
        int nbits = body[0] >> 3, rectBytes = (5 + nbits * 4 + 7) / 8, p = rectBytes + 4;
        var counts = new Dictionary<int, int>();
        while (p + 2 <= body.Length)
        {
            int code = BitConverter.ToUInt16(body, p); p += 2;
            int type = code >> 6, len = code & 0x3F;
            if (len == 0x3F) { len = BitConverter.ToInt32(body, p); p += 4; }
            counts[type] = counts.GetValueOrDefault(type) + 1;
            if (type is 48 or 75 or 1005 or 1006 or 1009)
            {
                int id = BitConverter.ToUInt16(body, p);
                int nameLen = type is 48 or 75 ? body[p + 4] : -1;
                string fontName = nameLen > 0 ? System.Text.Encoding.UTF8.GetString(body, p + 5, nameLen).TrimEnd('\0') : "";
                Console.WriteLine($"tag {type} len {len} id {id} flags {body[p + 2]:X2} name '{fontName}' head {Convert.ToHexString(body, p, Math.Min(48, len))}");
            }
            // The names the movie exports its characters by.
            if (type == 56)
            {
                int q = p, n = BitConverter.ToUInt16(body, q); q += 2;
                for (int i = 0; i < n; i++)
                {
                    int character = BitConverter.ToUInt16(body, q); q += 2;
                    int end = Array.IndexOf(body, (byte)0, q);
                    Console.WriteLine($"export {character} '{System.Text.Encoding.UTF8.GetString(body, q, end - q)}'");
                    q = end + 1;
                }
            }
            if (type == 0) break;
            p += len;
        }
        Console.WriteLine("tags: " + string.Join(", ", counts.OrderBy(k => k.Key).Select(k => $"{k.Key}x{k.Value}")));
    }
}
