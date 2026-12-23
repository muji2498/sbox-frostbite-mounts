using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>audiograph {patch} [ports] - trace what drives each sampler's wave and variation in a SoundPatchAsset.</summary>
    static void RunAudioGraph(AssetDatabase db, string patch, bool ports)
    {
        var part = db.GetPartition(patch);
        string N(object p) => p is EbxPointer { External: { } e } ? (db.ResolveFileGuid(e.FileGuid, "sound/") ?? e.FileGuid.ToString()).Split('/').Last() : p is EbxPointer { Internal: { } i } ? $"<{i.Type}>" : "-";

        // every port of every node: (node, port name, slot)
        var all = new List<(EbxObject Node, string Port, int Slot, bool Connected)>();
        foreach (var o in part.Objects)
            foreach (var kv in o.Fields)
                if (kv.Value is EbxObject { Type: "AudioGraphNodePort" } port)
                    all.Add((o, kv.Key, Convert.ToInt32(port["ValueIndex"]), Convert.ToBoolean(port["IsConnected"])));

        if (ports)
        {
            foreach (var g in all.GroupBy(p => p.Node.Type))
                Console.WriteLine($"{g.Key}: {string.Join(" ", g.Select(p => p.Port).Distinct())}");
            return;
        }

        // a slot's writer: parameters write their ValueIndex, nodes write their output ports
        var writer = new Dictionary<int, (EbxObject Node, string Port)>();
        foreach (var o in part.Objects.Where(o => o.Type is "AudioGraphParameter" or "AudioGraphAssetParameter"))
            writer.TryAdd(Convert.ToInt32(o["ValueIndex"]), (o, "param"));
        foreach (var p in all.Where(p => p.Connected && OutputPort(p.Node.Type, p.Port)))
            writer.TryAdd(p.Slot, (p.Node, p.Port));

        void Trace(int slot, string indent, int depth)
        {
            if (!writer.TryGetValue(slot, out var w)) { Console.WriteLine($"{indent}slot {slot}: ?"); return; }
            var n = w.Node;
            string desc = n.Type switch
            {
                "ReceiveEntry" when n["Source"] is EbxPointer { Internal: { } src } => src.Type == "AudioGraphAssetParameter" ? $"asset param {Convert.ToUInt32(src["NameHash"]):x8} {src.Fields.Keys.Aggregate((a, b) => a + "," + b)}" : $"param {Convert.ToUInt32(src["NameHash"]):x8} default {src["DefaultValue"]}",
                "AudioGraphParameter" => $"param {Convert.ToUInt32(n["NameHash"]):x8} default {n["DefaultValue"]}",
                "AudioGraphAssetParameter" => $"asset param {Convert.ToUInt32(n["NameHash"]):x8} default {N(n["DefaultValue"])}",
                "WaveSwitcherNodeData" => $"wave switcher [{string.Join(", ", n.GetArray("Waves").Select(N))}] default {n["DefaultIndex"]} random {n["IsRandom"]}",
                _ => $"{n.Type}.{w.Port} {string.Join(" ", n.Fields.Where(kv => kv.Value is not EbxObject && kv.Value is not List<object> && !kv.Key.StartsWith("__")).Select(kv => $"{kv.Key}={kv.Value}").Take(8))}",
            };
            Console.WriteLine($"{indent}slot {slot}: {desc}");
            if (depth <= 0 || n.Type.StartsWith("AudioGraph")) return;
            foreach (var p in all.Where(p => p.Node == n && p.Connected && !OutputPort(n.Type, p.Port)))
            {
                Console.WriteLine($"{indent}  {p.Port}:");
                Trace(p.Slot, indent + "    ", depth - 1);
            }
        }

        foreach (var s in part.Objects.Where(o => o.Type == "SamplerNodeData"))
        {
            var ext = all.First(p => p.Node == s && p.Port == "ExternalWave");
            var vari = all.First(p => p.Node == s && p.Port == "Variation");
            var amp = all.First(p => p.Node == s && p.Port == "Amplitude");
            Console.WriteLine($"== sampler loop {s["Loop"]} wave {N(s["Wave"])}");
            if (ext.Connected) { Console.WriteLine("  ExternalWave:"); Trace(ext.Slot, "    ", 2); }
            if (!vari.Connected) foreach (var pn in new[] { "Trigger", "Amplitude" }) { var pp = all.First(p => p.Node == s && p.Port == pn); if (pp.Connected) { Console.WriteLine($"  {pn}:"); Trace(pp.Slot, "    ", 3); } }
            if (vari.Connected) { Console.WriteLine("  Variation:"); Trace(vari.Slot, "    ", 4); }
            if (vari.Connected) foreach (var pn in new[] { "Amplitude", "Pitch", "Trigger", "Step", "Release", "EnableStep" }) { var pp = all.First(p => p.Node == s && p.Port == pn); if (pp.Connected) { Console.WriteLine($"  {pn}:"); Trace(pp.Slot, "    ", 3); } }
        }
    }

    static bool OutputPort(string type, string port) => (type, port) switch
    {
        (_, "Out" or "Output" or "Finished" or "Buffered" or "Position") => true,
        ("WaveSwitcherNodeData", "Wave" or "IndexChanged") => true,
        ("NumberGeneratorNodeData", "Y") => true,
        ("SimpleTransformNodeData", "Z") => true,
        ("MultiCrossfaderGroup", "Amplitude") => true,
        ("TimerNodeData", "Tick" or "Progress") => true,
        ("AdsrNodeData", "Value" or "Finished") => true,
        ("DeMuxNodeData" or "SwitcherNodeData", "Value") => false,
        ("PhysicsNodeData" or "OrientationNodeData", _) => true,
        _ => false,
    };
}