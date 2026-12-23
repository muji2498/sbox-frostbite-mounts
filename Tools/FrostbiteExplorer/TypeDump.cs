using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    // dump every object of one type in a partition, fully
    static void RunTypeDump(AssetDatabase db, string name, string type, int max)
    {
        var part = new EbxReader(db.GetEbxData(name)).ReadPartition();
        foreach (var o in part.Objects.Where(o => o.Type == type).Take(max))
            Dump(o, "", 0, new HashSet<object>());
    }
}
