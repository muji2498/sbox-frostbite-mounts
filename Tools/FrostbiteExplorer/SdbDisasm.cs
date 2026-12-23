using System;
using System.Linq;
using System.Runtime.InteropServices;
using Frostbite;
using Frostbite.Fb2013;

static partial class Program
{
    [DllImport("d3dcompiler_47.dll")]
    static extern int D3DDisassemble(IntPtr src, UIntPtr size, uint flags, IntPtr comments, out IntPtr blob);

    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3DBlob { [PreserveSig] IntPtr GetBufferPointer(); [PreserveSig] UIntPtr GetBufferSize(); }

    /// <summary>The text disassembly of a DXBC blob at an offset (its size from its header).</summary>
    static string Disassemble(byte[] data, int at)
    {
        int size = BitConverter.ToInt32(data, at + 24);
        var h = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            if (D3DDisassemble(h.AddrOfPinnedObject() + at, (UIntPtr)size, 0, IntPtr.Zero, out var p) < 0) return null;
            var blob = (ID3DBlob)Marshal.GetObjectForIUnknown(p);
            var text = Marshal.PtrToStringAnsi(blob.GetBufferPointer(), (int)blob.GetBufferSize());
            Marshal.Release(p);
            return text;
        }
        finally { h.Free(); }
    }

    /// <summary>sdbdis {shaderdb res} {blob index | @graph name} - disassemble the n-th DXBC blob, or each of a graph's first solution's stages.</summary>
    static void RunSdbDis(AssetDatabase db, string res, string what)
    {
        var data = db.GetResData(db.Res[res]);
        var dxbc = new System.Collections.Generic.List<int>();
        for (int at = 0; ; at++) { int h = data.AsSpan(at).IndexOf("DXBC"u8); if (h < 0) break; at += h; dxbc.Add(at); }
        if (!what.StartsWith("@")) { Console.WriteLine(Disassemble(data, dxbc[int.Parse(what)])); return; }
        var (d, s) = ShaderDatabase.SolutionsOf(data, ShaderDatabase.Hash(what[1..])).First();
        foreach (int field in new[] { 24, 32 })
        {
            long index = BitConverter.ToInt64(data, s + field);
            Console.WriteLine($"==== solution +{field}: {index} -> blob {(index < dxbc.Count ? dxbc[(int)index].ToString("X") : "out of range")}");
            if (index < dxbc.Count) Console.WriteLine(string.Join("\n", Disassemble(data, dxbc[(int)index])?.Split('\n').Take(60) ?? new[] { "(failed)" }));
        }
    }
}
