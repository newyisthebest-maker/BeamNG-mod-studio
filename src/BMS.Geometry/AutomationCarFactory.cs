// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

public sealed class AutomationPart
{
    public string Name { get; set; } = "";
    public string Category { get; set; } = "Unclassified";
    public string Material { get; set; } = "MildSteel";
    public string Color { get; set; } = "#C5CDD6";
    public string Side { get; set; } = "Center";
    public EditableMesh Mesh { get; set; } = new();
    public Vector3 Translation { get; set; }
}

/// <summary>
/// Builds an editable starter car from lofted cross-sections and simple classified parts.
/// Nothing is loaded from a premade vehicle mesh.
/// </summary>
public static class AutomationCarFactory
{
    public static List<AutomationPart> Build(string style)
    {
        var key = (style ?? "Sedan").Replace(" ", "");
        var length = key switch
        {
            "Supercar" => 4.5f,
            "Coupe" => 4.4f,
            "Hatchback" => 4.2f,
            "SUV" or "Suv" => 4.8f,
            "PickupTruck" or "Pickup" => 5.2f,
            "Van" => 5.0f,
            _ => 4.6f
        };
        var shell = key switch
        {
            "Coupe" => ParametricShells.Coupe(length),
            "Hatchback" => ParametricShells.Hatchback(length),
            "SUV" or "Suv" => ParametricShells.Suv(length),
            "PickupTruck" or "Pickup" => ParametricShells.Truck(length),
            "Supercar" => ParametricShells.Supercar(length),
            "Van" => ParametricShells.Van(length),
            _ => ParametricShells.Sedan(length)
        };
        shell.RecalculateBounds();
        var b = shell.Bounds;
        var parts = new List<AutomationPart>
        {
            new() { Name = "Body Shell", Category = "BodyShell", Material = "MildSteel", Color = "#C5CDD6", Mesh = shell }
        };

        var radius = key is "SUV" or "Suv" or "PickupTruck" or "Pickup" or "Van" ? 0.36f : 0.32f;
        var tireW = 0.22f;
        var track = b.Size.X * 0.86f;
        var frontY = b.Min.Y + length * 0.18f;
        var rearY = b.Max.Y - length * 0.18f;
        parts.Add(Wheel("Wheel FL", radius, tireW, track * 0.5f, frontY, "Left"));
        parts.Add(Wheel("Wheel FR", radius, tireW, -track * 0.5f, frontY, "Right"));
        parts.Add(Wheel("Wheel RL", radius, tireW, track * 0.5f, rearY, "Left"));
        parts.Add(Wheel("Wheel RR", radius, tireW, -track * 0.5f, rearY, "Right"));

        parts.Add(BoxPart("Bumper Front", "Bumper", "FiberglassPlastic", "#2A2D32", b.Size.X * 0.92f, 0.16f, 0.18f, new Vector3(0, b.Min.Y + 0.02f, b.Min.Z + 0.04f)));
        parts.Add(BoxPart("Bumper Rear", "Bumper", "FiberglassPlastic", "#2A2D32", b.Size.X * 0.92f, 0.16f, 0.18f, new Vector3(0, b.Max.Y - 0.18f, b.Min.Z + 0.04f)));
        parts.Add(BoxPart("Headlight Left", "Headlight", "FiberglassPlastic", "#FFF4D6", 0.18f, 0.10f, 0.10f, new Vector3(b.Max.X - 0.28f, b.Min.Y + 0.04f, b.Min.Z + b.Size.Z * 0.38f), "Left"));
        parts.Add(BoxPart("Headlight Right", "Headlight", "FiberglassPlastic", "#FFF4D6", 0.18f, 0.10f, 0.10f, new Vector3(b.Min.X + 0.10f, b.Min.Y + 0.04f, b.Min.Z + b.Size.Z * 0.38f), "Right"));
        parts.Add(BoxPart("Taillight Left", "Taillight", "FiberglassPlastic", "#FF2A2A", 0.16f, 0.08f, 0.10f, new Vector3(b.Max.X - 0.26f, b.Max.Y - 0.12f, b.Min.Z + b.Size.Z * 0.42f), "Left"));
        parts.Add(BoxPart("Taillight Right", "Taillight", "FiberglassPlastic", "#FF2A2A", 0.16f, 0.08f, 0.10f, new Vector3(b.Min.X + 0.10f, b.Max.Y - 0.12f, b.Min.Z + b.Size.Z * 0.42f), "Right"));

        var z0 = b.Min.Z + b.Size.Z * 0.55f;
        var z1 = b.Min.Z + b.Size.Z * 0.88f;
        var cabin0 = b.Min.Y + b.Size.Y * 0.28f;
        var cabin1 = b.Min.Y + b.Size.Y * 0.72f;
        parts.Add(Glass("Windshield",
            new Vector3(b.Max.X - 0.12f, cabin0, z0), new Vector3(b.Min.X + 0.12f, cabin0, z0),
            new Vector3(b.Min.X + 0.18f, cabin0 + 0.18f, z1), new Vector3(b.Max.X - 0.18f, cabin0 + 0.18f, z1)));
        parts.Add(Glass("Rear Glass",
            new Vector3(b.Min.X + 0.12f, cabin1, z0), new Vector3(b.Max.X - 0.12f, cabin1, z0),
            new Vector3(b.Max.X - 0.18f, cabin1 - 0.16f, z1), new Vector3(b.Min.X + 0.18f, cabin1 - 0.16f, z1)));
        parts.Add(Glass("Side Glass Left",
            new Vector3(b.Max.X - 0.04f, cabin0 + 0.1f, z0), new Vector3(b.Max.X - 0.04f, cabin1 - 0.1f, z0),
            new Vector3(b.Max.X - 0.08f, cabin1 - 0.16f, z1), new Vector3(b.Max.X - 0.08f, cabin0 + 0.16f, z1), "Left"));
        parts.Add(Glass("Side Glass Right",
            new Vector3(b.Min.X + 0.04f, cabin1 - 0.1f, z0), new Vector3(b.Min.X + 0.04f, cabin0 + 0.1f, z0),
            new Vector3(b.Min.X + 0.08f, cabin0 + 0.16f, z1), new Vector3(b.Min.X + 0.08f, cabin1 - 0.16f, z1), "Right"));
        return parts;
    }

    public static EditableMesh Spoiler(Aabb bounds)
    {
        var mesh = PrimitiveFactory.Box(bounds.Size.X * 0.72f, 0.18f, 0.04f);
        foreach (var v in mesh.Vertices)
            v.Position += new Vector3(0, bounds.Max.Y - 0.22f, bounds.Max.Z - 0.02f);
        mesh.RecalculateAll();
        return mesh;
    }

    private static AutomationPart Wheel(string name, float radius, float width, float x, float y, string side)
    {
        return new AutomationPart
        {
            Name = name,
            Category = "Wheel",
            Material = "Rubber",
            Color = "#1A1C1F",
            Side = side,
            Mesh = BlueprintReconstructor.BuildWheel(radius, width),
            Translation = new Vector3(x, y, 0)
        };
    }

    private static AutomationPart BoxPart(string name, string category, string material, string color, float w, float l, float h, Vector3 translation, string side = "Center")
    {
        var mesh = PrimitiveFactory.Box(w, l, h);
        return new AutomationPart { Name = name, Category = category, Material = material, Color = color, Side = side, Mesh = mesh, Translation = translation };
    }

    private static AutomationPart Glass(string name, Vector3 a, Vector3 b, Vector3 c, Vector3 d, string side = "Center") =>
        new()
        {
            Name = name,
            Category = "Window",
            Material = "TemperedGlass",
            Color = "#73B7D1",
            Side = side,
            Mesh = BlueprintReconstructor.Panel(a, b, c, d)
        };
}
