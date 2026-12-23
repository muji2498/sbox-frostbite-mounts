using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ui;
static partial class Program
{
    static IEnumerable<UiElement> AllElements(UiWidget w) => w.Layers.SelectMany(l => l.Elements).SelectMany(Flatten);
    // A widget's layers and elements, following widget references into the widgets they place.
    static void PrintWidget(UiLibrary ui, UiWidget widget, string indent, int depth)
    {
        Console.WriteLine($"{indent}widget {widget.Name} [{widget.Kind}] {widget.Size}");
        foreach (var l in widget.Layers)
        {
            Console.WriteLine($"{indent}  layer {l.Name}{(l.Visible ? "" : " (hidden)")}");
            foreach (var (e, d) in l.Elements.SelectMany(x => Indented(x, 0)))
            {
                var pad = indent + "    " + new string(' ', d * 2);
                var tex = e.TextureId is { Length: > 0 } id ? ui.Texture(id) : null;
                Console.WriteLine($"{pad}{e.Kind} {e.InstanceName} [{e.Type}] pos {e.Position} size {e.Size} anchor {e.Anchor} offset {e.Offset} mode {e.LayoutMode}{(e.Visible ? "" : " hidden")} color {e.Color}"
                    + (e.Text != null ? $" text sid='{e.Text.Sid}' entries=[{string.Join("|", e.Text.Entries.Select(x => x.Text))}] align {e.Text.HorizontalAlignment},{e.Text.VerticalAlignment}" : "")
                    + (e.FontStyle != null ? $" font {e.FontStyle.Name} {e.FontStyle.Font} {e.FontStyle.Size} {e.FontStyle.Color}" : "")
                    + (e.TextureId is { Length: > 0 } ? $" tex {e.TextureId} -> {tex?.Texture ?? "?"} {tex?.Min}-{tex?.Max}" : "")
                    + (e.UvRect != new Vector4(0, 0, 1, 1) ? $" uv {e.UvRect}" : "")
                    + (e.Texture != null ? $" texture {e.Texture}" : "") + (e.Text?.SidHash > 0 ? $" sidhash {e.Text.SidHash:X8}" : "") + (e.Rotation != default ? $" rot {e.Rotation} pivot {e.RotationPivot}" : "")
                    + (e.Expansion != default ? $" expand {e.Expansion}" : "")
                    + (e.Fill != null ? $" fill {e.Fill.Name} bg {(e.Fill.DrawBackground ? e.Fill.Background.ToString() : "-")} outline {(e.Fill.DrawOutline ? e.Fill.Outline.ToString() : "-")} slice9 {e.Fill.Slice9?.TextureId}" : "")
                    + (e.WidgetName != null ? $" widget {e.WidgetName}" : ""));
                if (e.WidgetName != null && depth < 8 && ui.Widget(e.WidgetName) is { } inner) PrintWidget(ui, inner, pad + "  ", depth + 1);
            }
        }
    }

    static IEnumerable<(UiElement, int)> Indented(UiElement e, int depth) => new[] { (e, depth) }.Concat(e.Children.SelectMany(c => Indented(c, depth + 1)));
    static IEnumerable<UiElement> Flatten(UiElement e) => new[] { e }.Concat(e.Children.SelectMany(Flatten));

    // What the UI library reads from a widget, screen, graph or movie asset, or a summary of them all with "all".
    static void RunUiDump(AssetDatabase db, string name)
    {
        var ui = UiLibrary.Of(db);
        if (name == "all")
        {
            int elements = 0, unknown = 0, widgets = 0, graphs = 0, nodes = 0, links = 0, missingTex = 0;
            foreach (var n in ui.WidgetNames) { var w = ui.Widget(n); if (w == null) continue; widgets++;
                foreach (var e in AllElements(w)) { elements++; if (e.Kind == UiElementKind.Other) unknown++;
                    if (!string.IsNullOrEmpty(e.TextureId) && ui.Texture(e.TextureId) == null) missingTex++; } }
            foreach (var n in ui.ScreenNames.Concat(ui.GraphNames)) { var g = ui.Graph(n); if (g == null) continue; graphs++; nodes += g.Nodes.Count; links += g.Connections.Count; }
            Console.WriteLine($"{widgets} widgets, {elements} elements ({unknown} other, {missingTex} with an unmapped texture id); {graphs} graphs, {nodes} nodes, {links} connections; {ui.TextureRegions.Count} texture ids");
            var kinds = ui.WidgetNames.Select(ui.Widget).Where(w => w != null).SelectMany(AllElements).GroupBy(e => e.Kind);
            Console.WriteLine(string.Join(", ", kinds.OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")));
            var others = ui.WidgetNames.Select(ui.Widget).Where(w => w != null).SelectMany(AllElements).Where(e => e.Kind == UiElementKind.Other).GroupBy(e => e.Type);
            Console.WriteLine("other: " + string.Join(", ", others.OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")));
            var texts = ui.WidgetNames.Select(ui.Widget).Where(w => w != null).SelectMany(AllElements).Where(e => e.Kind == UiElementKind.Text).ToList();
            Console.WriteLine($"text: {texts.Count(t => t.FontStyle != null)} of {texts.Count} with a font; {texts.Count(t => t.Text?.Entries.Count > 0 || t.Text?.Sid is { Length: > 0 } || t.Text?.SidHash > 0)} with text");
            var bitmaps = ui.WidgetNames.Select(ui.Widget).Where(w => w != null).SelectMany(AllElements).Where(e => e.Kind == UiElementKind.Bitmap).ToList();
            Console.WriteLine($"bitmaps: {bitmaps.Count(b => b.Texture != null || ui.Texture(b.TextureId) != null)} of {bitmaps.Count} with a texture");
            return;
        }
        if (ui.Widget(name) is { } widget)
        {
            PrintWidget(ui, widget, "", 0);
            return;
        }
        if (ui.Graph(name) is { } graph)
        {
            Console.WriteLine($"{(graph.IsScreen ? "screen" : "graph")} {graph.Name} movie {graph.Movie}");
            foreach (var n in graph.Nodes)
                Console.WriteLine($"  {n.Type} {n.Name} {n.Asset} in [{string.Join(",", n.Inputs)}] out [{string.Join(",", n.Outputs)}] {string.Join(" ", n.Properties.Select(p => $"{p.Key}={p.Value}"))}");
            foreach (var c in graph.Connections) Console.WriteLine($"  {c.From.Name}.{c.FromPort} -> {c.To.Name}.{c.ToPort}");
            return;
        }
        if (ui.Movie(name) is { } movie)
        {
            Console.WriteLine($"movie {movie.Name} v{movie.Version} {(movie.Compressed ? "compressed" : "")} {movie.Length} bytes, {movie.Events.Count} events");
            var body = movie.Data;
            if (movie.Compressed)
            {
                using var z = new ZLibStream(new MemoryStream(movie.Data, 8, movie.Data.Length - 8), CompressionMode.Decompress);
                var ms = new MemoryStream(); z.CopyTo(ms); body = ms.ToArray();
                Console.WriteLine($"inflated {body.Length} + 8 header = {body.Length + 8}");
            }
            foreach (var e in movie.Events.Take(20)) Console.WriteLine($"  event {e.Name} q{e.Query} {(e.IsOutput ? "out" : "in")}");
            return;
        }
        Console.WriteLine("not a UI asset");
    }
}
