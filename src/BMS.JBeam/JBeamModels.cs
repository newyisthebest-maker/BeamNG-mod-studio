// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

namespace BMS.JBeam;

/// <summary>Structural metals that receive beam physics presets. Glass and rubber are handled as named extras.</summary>
public enum JBeamMaterial
{
    MildSteel,
    HighStrengthSteel,
    Aluminum,
    CarbonFiber,
    FiberglassPlastic,
    HeavyTubeSteel,
    TemperedGlass,
    Rubber
}

/// <summary>Safety-era profile applied on top of the material baseline.</summary>
public enum SafetyEra
{
    Classic,
    Nineties,
    Modern,
    RaceRollCage
}

public enum DiagnosticLevel
{
    Pass,
    Warning,
    Error
}

public sealed class JBeamNode
{
    public string Id { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public double NodeWeight { get; set; }
    public string Section { get; set; } = "Body";
    public string Role { get; set; } = "Structure";
    public string Group { get; set; } = "body";
    public bool Collision { get; set; } = true;
    public bool CustomEdited { get; set; }
    public bool Fixed { get; set; }
}

public sealed class JBeamBeam
{
    public string IdA { get; set; } = "";
    public string IdB { get; set; } = "";
    public double BeamSpring { get; set; }
    public double BeamDamp { get; set; }
    public double BeamDeform { get; set; }
    public double BeamStrength { get; set; }
    public string Section { get; set; } = "Body";
    public string Role { get; set; } = "Structure";
    public string BreakGroup { get; set; } = "";
    public bool CustomEdited { get; set; }
}

public sealed class JBeamTriangle
{
    public string A { get; set; } = "";
    public string B { get; set; } = "";
    public string C { get; set; } = "";
    public string Role { get; set; } = "Collision";
    public double LiftCoef { get; set; }
    public double DragCoef { get; set; }
    public double StallAngle { get; set; }
}

public sealed class JBeamFlexbody
{
    public string Mesh { get; set; } = "";
    public string Group { get; set; } = "body";
}

public sealed class JBeamDiagnostic
{
    public DiagnosticLevel Level { get; set; }
    public string Code { get; set; } = "";
    public string Message { get; set; } = "";
    public bool CanAutoFix { get; set; }
}

/// <summary>Editable vehicle physics document generated from the studio scene.</summary>
public sealed class JBeamVehicle
{
    public string ModId { get; set; } = "bms_vehicle";
    public string DisplayName { get; set; } = "BeamNG Mod Studio Vehicle";
    public JBeamMaterial Material { get; set; } = JBeamMaterial.MildSteel;
    public SafetyEra Era { get; set; } = SafetyEra.Modern;
    public string Chassis { get; set; } = "Unibody";
    public double CurbWeightKg { get; set; } = 1400;
    public double FrontWeightFraction { get; set; } = 0.55;
    public double CogX { get; set; }
    public double CogY { get; set; }
    public double CogZ { get; set; }
    public List<JBeamNode> Nodes { get; set; } = new();
    public List<JBeamBeam> Beams { get; set; } = new();
    public List<JBeamTriangle> Triangles { get; set; } = new();
    public List<JBeamFlexbody> Flexbodies { get; set; } = new();
    public string MainJBeam { get; set; } = "";
    public string BodyJBeam { get; set; } = "";
    public string EngineJBeam { get; set; } = "";
    public string SuspensionJBeam { get; set; } = "";
    public string PanelsJBeam { get; set; } = "";
    public List<JBeamDiagnostic> Diagnostics { get; set; } = new();
    public List<WheelCorner> Wheels { get; set; } = new();
    public MechanicalSetup Mechanical { get; set; } = new();
    public ExportRealism Realism { get; set; } = new();
    public string Drivetrain { get; set; } = "AWD";
    public bool ExpertTextEdited { get; set; }

    public JBeamNode? FindNode(string id) =>
        Nodes.FirstOrDefault(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
}

public sealed class WheelCorner
{
    public string Name { get; set; } = "FL";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public double Radius { get; set; } = 0.32;
    public double Width { get; set; } = 0.22;
    public bool Front { get; set; }
    public bool Left { get; set; }
    public bool Propulsed { get; set; }
}

/// <summary>In-memory JBeam document. Kept for the inspector foundation preview.</summary>
public sealed class JBeamDocument
{
    public string Name { get; set; } = "vehicle";
    public JBeamMaterial Material { get; set; } = JBeamMaterial.MildSteel;
    public SafetyEra Era { get; set; } = SafetyEra.Modern;
    public List<JBeamNode> Nodes { get; set; } = new();
    public List<JBeamBeam> Beams { get; set; } = new();
    public List<JBeamTriangle> Triangles { get; set; } = new();
}

/// <summary>Computed baseline for one node and one beam.</summary>
public readonly record struct BeamBaseline(
    double NodeWeight,
    double BeamSpring,
    double BeamDamp,
    double BeamDeform,
    double BeamStrength);

/// <summary>Physical constants for one structural material.</summary>
public readonly record struct MaterialConstants(
    string Name,
    double DensityKgPerM3,
    double YoungModulusPa,
    double YieldPa,
    double UltimatePa,
    double DampingRatio,
    double ReferenceAreaM2);

public sealed class ExportRealism
{
    public string ChassisMaterial { get; set; } = "MildSteel";
    public string SafetyEra { get; set; } = "Modern";
    public string DetachProfile { get; set; } = "Street";
    public bool ShatterGlass { get; set; } = true;
    public bool BreakLightLenses { get; set; } = true;
    public double CurbWeightKg { get; set; } = 1400;
    public double FrontWeightPercent { get; set; } = 55;
    public Dictionary<string, string> PanelMaterials { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class MeshSample
{
    public string Name { get; set; } = "";
    public string Category { get; set; } = "Unclassified";
    public string Material { get; set; } = "MildSteel";
    public string Side { get; set; } = "Center";
    public List<(float X, float Y, float Z)> Vertices { get; set; } = new();
    public List<(int A, int B, int C)> Triangles { get; set; } = new();
    public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
}

public sealed class JBeamBuildRequest
{
    public string ModId { get; set; } = "bms_vehicle";
    public string DisplayName { get; set; } = "BeamNG Mod Studio Vehicle";
    public string Chassis { get; set; } = "Unibody";
    public string Drivetrain { get; set; } = "AWD";
    public string EngineLayout { get; set; } = "Inline-4";
    public string Transmission { get; set; } = "Manual";
    public double Horsepower { get; set; } = 200;
    public double WheelbaseM { get; set; }
    public double TrackM { get; set; }
    public ExportRealism Realism { get; set; } = new();
    public MechanicalSetup Mechanical { get; set; } = new();
    public List<MeshSample> Meshes { get; set; } = new();
    public JBeamVehicle? Previous { get; set; }
    public string? RegenerateSection { get; set; }
}

public sealed class MechanicalSetup
{
    public string EngineLayout { get; set; } = "Inline";
    public int Cylinders { get; set; } = 4;
    public double DisplacementL { get; set; } = 2.0;
    public double BoreMm { get; set; } = 86;
    public double StrokeMm { get; set; } = 86;
    public double Compression { get; set; } = 10.5;
    public string Aspiration { get; set; } = "NA";
    public double BoostPsi { get; set; }
    public double RedlineRpm { get; set; } = 6500;
    public double TargetHorsepower { get; set; } = 200;
    public string TransmissionKind { get; set; } = "Manual";
    public int GearCount { get; set; } = 6;
    public List<double> GearRatios { get; set; } = new() { 3.45, 2.06, 1.45, 1.12, 0.91, 0.74 };
    public double FinalDrive { get; set; } = 3.90;
    public double ShiftTime { get; set; } = 0.25;
    public string SuspensionKind { get; set; } = "MacPherson";
    public double SpringRate { get; set; } = 45000;
    public double Damping { get; set; } = 3500;
    public double RideHeight { get; set; } = 0.14;
    public double Travel { get; set; } = 0.18;
}
