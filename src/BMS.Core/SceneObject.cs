// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.Components;
using BMS.Geometry;

namespace BMS.Core;

public enum EditMode
{
    Object,
    Vertex,
    Mold
}

public enum StudioMode
{
    Beginner,
    Advanced,
    Expert
}

/// <summary>One node in the scene graph. Meshes are user-created or imported; categories never supply geometry.</summary>
public sealed class SceneObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "Object";
    public bool Visible { get; set; } = true;
    public bool Selected { get; set; }
    public ObjectTransform Transform { get; set; } = new();
    public EditableMesh Mesh { get; set; } = new();
    public ComponentCategory Category { get; set; } = ComponentCategory.Unclassified;
    public StructuralMaterial Material { get; set; } = StructuralMaterial.MildSteel;
    public bool CategoryManuallySet { get; set; }
    public string? ClassificationReason { get; set; }
    public ComponentProperties Properties { get; set; } = new UnclassifiedProperties();
    /// <summary>Viewport paint color as #RRGGBB. Empty means the category default.</summary>
    public string BaseColor { get; set; } = "";
    public float Gloss { get; set; } = 0.35f;
    public float Metallic { get; set; } = 0.05f;
    public float Roughness { get; set; } = 0.45f;
    public float Clearcoat { get; set; }
    public float ClearcoatRoughness { get; set; } = 0.08f;
    public float Ior { get; set; } = 1.5f;
    public float Opacity { get; set; } = 1f;
    /// <summary>Optional PNG/JPEG albedo kept for the current session. Not written into the project file.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public byte[]? AlbedoPng { get; set; }
    /// <summary>Viewport finish: Paint, Glass, Chrome, Rubber, Trim, Emissive, or empty for the category default.</summary>
    public string Surface { get; set; } = "";
    /// <summary>Fixture catalog id when this object was placed from the fixture menu.</summary>
    public string FixtureId { get; set; } = "";
    /// <summary>Groups the material parts of one placed fixture so they move together.</summary>
    public string FixtureGroup { get; set; } = "";
    /// <summary>Unmolded mount-space mesh used to reconform a fixture while it slides on the body.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public EditableMesh? MountMesh { get; set; }
    /// <summary>BeamNG mirrored panels need two-sided drawing because negative-scale nodes flip winding.</summary>
    public bool TwoSided { get; set; }
}
