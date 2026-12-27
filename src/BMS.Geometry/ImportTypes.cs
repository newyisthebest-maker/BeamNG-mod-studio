// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;

namespace BMS.Geometry;

public enum UpAxisPreference
{
    Auto,
    YUp,
    ZUp,
    XUp
}

public enum ScalePreference
{
    Auto,
    Meters,
    Centimeters,
    Millimeters,
    Inches,
    Feet
}

/// <summary>User-controlled import alignment. Defaults match BeamNG: -Y forward, +Z up, +X left.</summary>
public sealed class ImportOptions
{
    public UpAxisPreference UpAxis { get; set; } = UpAxisPreference.Auto;
    public ScalePreference Scale { get; set; } = ScalePreference.Auto;
    /// <summary>Flip X so the source's right side becomes BeamNG's right side (-X), because BeamNG +X is left.</summary>
    public bool FlipX { get; set; } = true;
    public bool GroundOnZ0 { get; set; } = true;
    public bool AlignLengthToY { get; set; } = true;
    public bool AimNarrowEndToNegativeY { get; set; } = true;
    /// <summary>When false, the importer keeps the source orientation so a wizard can show the raw bounds.</summary>
    public bool AlignToBeamNG { get; set; } = true;

    public static ImportOptions ForExtension(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var gltf = ext is ".glb" or ".gltf";
        return new ImportOptions
        {
            // glTF is Y-up by specification. OBJ from Blender is usually Z-up, detected automatically.
            UpAxis = gltf || ext == ".dae" ? UpAxisPreference.YUp : UpAxisPreference.Auto,
            Scale = ScalePreference.Auto,
            FlipX = true,
            GroundOnZ0 = true,
            AlignLengthToY = true,
            AimNarrowEndToNegativeY = true
        };
    }
}

public sealed class ImportedObject
{
    public string Name { get; set; } = "Object";
    public string Material { get; set; } = "";
    public string Surface { get; set; } = "";
    public string BaseColor { get; set; } = "";
    public float Opacity { get; set; } = 1f;
    public float Metallic { get; set; }
    public float Roughness { get; set; }
    public int ParentIndex { get; set; } = -1;
    public EditableMesh Mesh { get; set; } = new();
    public ObjectTransform Transform { get; set; } = new();
}

public sealed class ImportedModel
{
    public List<ImportedObject> Objects { get; set; } = new();
    public string Log { get; set; } = "";
    /// <summary>Factory hub centers measured from the vehicle DAE before mechanical nodes are hidden.</summary>
    public List<WheelHubMark> WheelHubs { get; set; } = new();
    public string BodyClass { get; set; } = "";
}

public sealed class WheelHubMark
{
    public string Corner { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
}

public sealed class ImportException : Exception
{
    public ImportException(string message) : base(message) { }
    public ImportException(string message, Exception inner) : base(message, inner) { }
}
