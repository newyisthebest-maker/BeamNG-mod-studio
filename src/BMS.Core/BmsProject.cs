// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.Blueprint;
using BMS.Geometry;
using BMS.JBeam;
using BMS.Map;

namespace BMS.Core;

/// <summary>The editable document. Saved as structured JSON with the .bmsproj extension.</summary>
public sealed class BmsProject
{
    public int FormatVersion { get; set; } = 1;
    public string Name { get; set; } = "Untitled";
    public List<SceneObject> Objects { get; set; } = new();
    public BlueprintSheet? Blueprint { get; set; }
    public bool SymmetryX { get; set; }
    public string SafetyEra { get; set; } = "Modern";
    /// <summary>Cutaway amount from 0 (off) to 1 (fully clipped from the +X side).</summary>
    public double Cutaway { get; set; }
    public bool ShowBlueprint { get; set; }
    public List<ProfileCurve> Profiles { get; set; } = new();
    public bool SnapToGrid { get; set; }
    public float GridSnapMeters { get; set; } = 0.05f;
    public bool ShowPokeHighlights { get; set; }
    public bool ShowErgonomicGuides { get; set; }
    public float GuideScale { get; set; } = 1f;
    public bool HideRoof { get; set; }
    public bool HalfCarCutaway { get; set; }
    public VehicleSpecs Specs { get; set; } = new();
    public bool ShowInteriorReference { get; set; }
    public ExportRealism Realism { get; set; } = new();
    public MechanicalSetup Mechanical { get; set; } = new();
    public JBeamVehicle? JBeam { get; set; }
    public bool ShowJBeam { get; set; }
    public string SelectedJBeamNode { get; set; } = "";
    /// <summary>Factory wheel-hub centers from the source BeamNG DAE, used to seat showroom wheels.</summary>
    public List<WheelHubMark> WheelHubs { get; set; } = new();
    public string BodyClass { get; set; } = "";
    /// <summary>Headless Blender artist-car outputs. Empty when the car was not converted from an artist model.</summary>
    public string ArtistBlendPath { get; set; } = "";
    public string ArtistDaePath { get; set; } = "";
    public string ArtistMaterialsPath { get; set; } = "";
    public string ArtistRigPath { get; set; } = "";
    public float LatticeLength { get; set; } = 1f;
    public float LatticeWidth { get; set; } = 1f;
    public float LatticeRoof { get; set; } = 1f;
    public float LatticeHood { get; set; }
    public float LatticeOverhang { get; set; }
    public string SelectedJBeamBeam { get; set; } = "";
    public MapDocument Map { get; set; } = new();
    public bool ShowTerrain { get; set; }
    public string BeamNGModsFolder { get; set; } = "";
    public string BeamNGExecutable { get; set; } = "";
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;

    public SceneObject? Find(Guid id) => Objects.FirstOrDefault(o => o.Id == id);

    public SceneObject? SelectedObject => Objects.FirstOrDefault(o => o.Selected);

    public void SelectOnly(Guid? id)
    {
        foreach (var obj in Objects)
            obj.Selected = id.HasValue && obj.Id == id.Value;
    }
}
