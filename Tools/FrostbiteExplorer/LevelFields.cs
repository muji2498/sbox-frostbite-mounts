using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>fields {partition} {type} - field names and value kinds of the first object of a type.</summary>
    static void RunFields(AssetDatabase db, string name, string type)
    {
        var o = db.GetPartition(name).Objects.First(x => x.Type == type);
        foreach (var f in o.Fields) Console.WriteLine($"  {f.Key} = {(f.Value is System.Collections.Generic.List<object> l ? $"list[{l.Count}] first {l.FirstOrDefault()}" : f.Value)}");
    }
}
