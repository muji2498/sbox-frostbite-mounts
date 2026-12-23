using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>ebxfind {text...} - ebx names containing every given text.</summary>
    static void RunEbxFind(AssetDatabase db, string[] texts)
    {
        foreach (var k in db.Ebx.Keys.Where(k => texts.All(t => k.Contains(t, StringComparison.OrdinalIgnoreCase))).OrderBy(k => k))
            Console.WriteLine(k);
    }
}
