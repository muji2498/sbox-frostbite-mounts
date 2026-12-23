using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite;
using Frostbite.Ui;
static partial class Program
{
    // Each vector shape's paths: draw style, widths, caps, corners and rounding, holes and the engine's triangles.
    static void RunUiShapes(AssetDatabase db, string[] names)
    {
        foreach (var name in names)
        {
            var shape = UiShapes.Read(db.GetPartition(name)?.Root);
            if (shape is null) { Console.WriteLine($"{name}: not a shape"); continue; }
            Console.WriteLine($"{name} rect {shape.LayoutRect}");
            foreach (var p in shape.Paths)
                Console.WriteLine($"  style {p.DrawStyle} line {p.LineWidth} in/out {p.InnerWidth}/{p.OuterWidth} sep {p.SeparateWidths} caps {p.StartCap}/{p.EndCap} color {p.Color} corners [{string.Join(" ", p.Corners.Select(c => $"{c.Position.x},{c.Position.y}r{c.Radius}t{c.Type}"))}] holes {p.Holes.Count} tris {p.Triangles.Count}/{p.TriangleIndices.Count / 3}");
        }
    }

    // How often each draw style, corner type and cap is used across every shape asset.
    static void RunUiShapeStats(AssetDatabase db)
    {
        var styles = new System.Collections.Generic.Dictionary<string, int>();
        foreach (var name in db.FindByRootType("ui/", "DiceUIVectorShapeAsset"))
        {
            var shape = UiShapes.Read(db.GetPartition(name)?.Root);
            if (shape is null) continue;
            foreach (var p in shape.Paths)
            {
                var key = $"style {p.DrawStyle} line>0 {p.LineWidth > 0} sep {p.SeparateWidths} tris>0 {p.Triangles.Count > 0} holes>0 {p.Holes.Count > 0}";
                styles[key] = styles.GetValueOrDefault(key) + 1;
            }
        }
        foreach (var (k, v) in styles.OrderByDescending(p => p.Value)) Console.WriteLine($"{v,6} {k}");
    }
}
