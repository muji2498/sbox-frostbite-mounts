using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    static void RunSockets(AssetDatabase db, string name)
    {
        var part = new EbxReader(db.GetEbxData(name)).ReadPartition();
        string R(object p) => p is EbxPointer { External: { } e } ? (db.ResolveFileGuid(e.FileGuid, "") ?? e.FileGuid.ToString()).Split('/').Last() : "-";
        foreach (var s in part.Objects.Where(o => o.Type == "SocketData"))
        {
            var t = BoneTransform.From(s.GetObject("Transform"));
            Console.WriteLine($"socket bone {s["BoneName"]} unlock {s["UnlockAssetGuid"]} belongs {s["BelongsToUnlockAssetGuid"]} at {V(t.Translation)}");
            foreach (var a in s.GetArray("AvailableObjects"))
            {
                var o = a is EbxPointer { Internal: { } i } ? i : a as EbxObject;
                if (o == null) continue;
                var tt = BoneTransform.From(o.GetObject("Transform"));
                Console.WriteLine($"     {o.Type,-30} 1p {R(o["Used1p"]),-28} 3p {R(o["Used3p"]),-28} zoom {R(o["Used1pZoom"]),-20} at {V(tt.Translation)}");
            }
        }
    }
}
